using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace CarnageVideoDownloader;

public sealed class VideoRow : INotifyPropertyChanged
{
    public int Number { get; init; }
    public string Title { get; init; } = "";
    public string Url { get; init; } = "";
    public string Duration { get; init; } = "—";
    private bool selected = true;
    private string progress = "—", status = "Ожидание";
    public bool Selected { get => selected; set { selected = value; Changed(); } }
    public string Progress { get => progress; set { progress = value; Changed(); } }
    public string Status { get => status; set { status = value; Changed(); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

public partial class MainWindow : Window
{
    private readonly ObservableCollection<VideoRow> rows = new();
    private readonly string tools = Path.Combine(AppContext.BaseDirectory, "tools");
    private string Engine => Path.Combine(tools, "yt-dlp.exe");
    private string collection = "", collectionId = "", loadedSite = "";
    private CancellationTokenSource? operation;
    private bool closing;
    public MainWindow()
    {
        InitializeComponent();
        VideoGrid.ItemsSource = rows;
        FolderBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Carnage");
    }
    private static string? Site(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var u) || u.Scheme != "https" ||
            !string.IsNullOrEmpty(u.UserInfo) || !u.IsDefaultPort) return null;
        var host = u.IdnHost.ToLowerInvariant();
        foreach (var domain in new[] { "rutube.ru", "xvideos.com", "pornhub.com" })
            if (host == domain || host.EndsWith("." + domain, StringComparison.Ordinal)) return domain;
        return null;
    }
    private static string? VideoUrl(string? value, string source)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (source == "rutube.ru" && Regex.IsMatch(value, "^[a-fA-F0-9]{32}$"))
            return $"https://rutube.ru/video/{value}/";
        if (Site(value) != source || !Uri.TryCreate(value, UriKind.Absolute, out var u)) return null;
        var path = u.AbsolutePath;
        if (source == "rutube.ru")
            return Regex.IsMatch(path, "^/(video/(private/)?|shorts/)[a-fA-F0-9]{32}/?$") ? value : null;
        if (source == "pornhub.com")
            return path.Equals("/view_video.php", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(u.Query, @"(?:^\?|&)viewkey=[a-zA-Z0-9]+(?:&|$)") ? value : null;
        if (source == "xvideos.com")
            return Regex.IsMatch(path, @"^/video(?:[0-9]+|\.[a-zA-Z0-9]+)(?:/|$)", RegexOptions.IgnoreCase) ? value : null;
        return null;
    }
    private static string Field(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static string Safe(string s)
    {
        var invalid = Path.GetInvalidFileNameChars();
        s = new string(s.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim().TrimEnd('.',' ');
        if (s.Length > 90) s = s[..90].TrimEnd('.',' ');
        if (string.IsNullOrWhiteSpace(s) || s == "." || s == "..") return "Carnage";
        if (Regex.IsMatch(s, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase)) s = "_" + s;
        return s;
    }
    // Keep the collection title intact unless Windows cannot represent it.
    private static string CollectionFolder(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(title.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(name) || name == "." || name == "..") return "Carnage";
        if (Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])\s*(\.|$)", RegexOptions.IgnoreCase)) name = "_" + name;
        if (name.Length > 240)
        {
            name = name[..240];
            if (char.IsHighSurrogate(name[^1])) name = name[..^1];
            name = name.TrimEnd('.', ' ');
        }
        return string.IsNullOrWhiteSpace(name) ? "Carnage" : name;
    }
    private string Browser => ((ComboBoxItem)BrowserBox.SelectedItem).Tag?.ToString() ?? "";
    private List<string> Common(string browser)
    {
        var args = new List<string>{"--ignore-config", "--encoding", "utf-8", "--no-colors", "--socket-timeout", "30"};
        if (browser.Length > 0) args.AddRange(new[]{"--cookies-from-browser",browser});
        return args;
    }
    private void RequireTools(bool ffmpeg = false)
    {
        if (!File.Exists(Engine)) throw new IOException("Не найден tools/yt-dlp.exe. Используйте готовый архив сборки GitHub Actions или scripts/fetch-tools.ps1.");
        if (ffmpeg && (!File.Exists(Path.Combine(tools,"ffmpeg.exe")) || !File.Exists(Path.Combine(tools,"ffprobe.exe")))) throw new IOException("Не найден FFmpeg/FFprobe в tools.");
    }
    private void Log(string line)
    {
        if (closing) return;
        // Do not expose query strings, which can contain private links or tokens.
        line = Regex.Replace(line, @"(https?://[^\s?'""<>]+)\?[^\s'""<>]+", "$1?[скрыто]");
        if (LogBox.Text.Length > 35000) LogBox.Text = LogBox.Text[^18000..];
        LogBox.AppendText(line + Environment.NewLine); LogBox.ScrollToEnd();
    }
    private void Ui(Action action) { if (!closing) Dispatcher.Invoke(() => { if (!closing) action(); }); }
    private async Task<(int Code,string Output)> RunAsync(IEnumerable<string> args, CancellationToken token, Action<string>? stdout = null)
    {
        token.ThrowIfCancellationRequested();
        var si = new ProcessStartInfo(Engine){UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true, StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8, WorkingDirectory=tools};
        foreach(var arg in args) si.ArgumentList.Add(arg);
        using var p = new Process{StartInfo=si};
        var output = new StringBuilder();
        p.Start();
        using var registration = token.Register(() => { try { if(!p.HasExited) p.Kill(true); } catch { } });
        async Task ReadOut() { string? line; while((line=await p.StandardOutput.ReadLineAsync().ConfigureAwait(false))!=null) { if(stdout is null) output.AppendLine(line); else stdout(line); } }
        async Task ReadErr() { string? line; while((line=await p.StandardError.ReadLineAsync().ConfigureAwait(false))!=null) { var text=line; Ui(()=>Log(text)); } }
        await Task.WhenAll(Task.Run(ReadOut),Task.Run(ReadErr),p.WaitForExitAsync()).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return (p.ExitCode,output.ToString());
    }
    private void Busy(bool busy)
    {
        LoadButton.IsEnabled=StartButton.IsEnabled=UpdateButton.IsEnabled=LoginButton.IsEnabled=FolderButton.IsEnabled=SelectButton.IsEnabled=!busy;
        UrlBox.IsEnabled=QualityBox.IsEnabled=FormatBox.IsEnabled=ThreadsBox.IsEnabled=BrowserBox.IsEnabled=FolderBox.IsEnabled=SkipBox.IsEnabled=VideoGrid.IsEnabled=!busy;
        StopButton.IsEnabled=busy;
    }
    private async Task Operate(Func<CancellationToken,Task> action)
    {
        if(operation is not null) return;
        using var cts=new CancellationTokenSource(); operation=cts; Busy(true);
        try { await action(cts.Token); }
        catch(OperationCanceledException) { if(!closing) { Summary.Text="Остановлено. Частичные файлы сохранены для повторного запуска."; Log("Операция остановлена."); } }
        catch(Exception ex) { if(!closing) { Summary.Text="Ошибка: " + ex.Message; Log(ex.Message); } }
        finally { operation=null; if(!closing) Busy(false); }
    }
    private async void LoadClick(object sender,RoutedEventArgs e) => await Operate(async token =>
    {
        RequireTools(); var url=UrlBox.Text.Trim();
        rows.Clear(); loadedSite="";
        var source=Site(url) ?? throw new ArgumentException("Вставьте HTTPS-ссылку с поддерживаемой платформы.");
        rows.Clear(); collection=""; collectionId=""; Overall.Value=0; Summary.Text="Получение списка…";
        var a=Common(Browser); a.AddRange(new[]{"--flat-playlist","--dump-single-json","--skip-download","--yes-playlist","--",url});
        var r=await RunAsync(a,token); if(r.Code!=0) throw new IOException("Не удалось получить список. Проверьте журнал и доступность ссылки.");
        using var doc=JsonDocument.Parse(r.Output); var root=doc.RootElement;
        if(root.TryGetProperty("entries",out var entries) && entries.ValueKind==JsonValueKind.Array)
        {
            collectionId=Field(root,"id"); if(collectionId.Length==0) collectionId=new Uri(url).AbsolutePath.Trim('/').Replace('/','_');
            collection=Field(root,"title");
            var playlistTitle=Field(root,"playlist_title");
            if(string.IsNullOrWhiteSpace(collection) || (collection==collectionId && !string.IsNullOrWhiteSpace(playlistTitle))) collection=playlistTitle;
            if(string.IsNullOrWhiteSpace(collection)) collection=source + " " + collectionId;
            int n=0; foreach(var entry in entries.EnumerateArray()) { n++; AddEntry(entry,n,source); }
        }
        else AddEntry(root,1,source,url);
        loadedSite=source;
        Summary.Text=$"Найдено: {rows.Count}. {collection}";
        if(rows.Count==0) Log("Нет доступных видео. Закрытые, удалённые и неподдерживаемые записи могут отсутствовать.");
    });
    private void AddEntry(JsonElement entry,int n,string source,string? fallback=null)
    {
        if(entry.ValueKind!=JsonValueKind.Object) return;
        var url=VideoUrl(Field(entry,"webpage_url"),source) ?? VideoUrl(Field(entry,"url"),source) ?? VideoUrl(fallback,source) ?? VideoUrl(Field(entry,"id"),source);
        if(url is null) { Log($"Запись {n}: неподдерживаемая ссылка, пропущена."); return; }
        var title=Field(entry,"title"); if(title.Length==0) title=$"Видео {n}";
        var duration="—"; if(entry.TryGetProperty("duration",out var d) && d.ValueKind==JsonValueKind.Number && d.TryGetDouble(out var seconds) && seconds>=0 && seconds<1e9) duration=TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss");
        rows.Add(new VideoRow{Number=n,Title=title,Url=url,Duration=duration});
    }
    private async void StartClick(object sender,RoutedEventArgs e) => await Operate(async token =>
    {
        RequireTools(true); var selected=rows.Where(x=>x.Selected).ToArray(); if(selected.Length==0) throw new InvalidOperationException("Сначала получите список и выберите видео.");
        var folder=Path.GetFullPath(FolderBox.Text.Trim()); var format=((ComboBoxItem)FormatBox.SelectedItem).Content.ToString()!; var quality=((ComboBoxItem)QualityBox.SelectedItem).Tag.ToString()!;
        var parallel=int.Parse(((ComboBoxItem)ThreadsBox.SelectedItem).Content.ToString()!,CultureInfo.InvariantCulture); var browser=Browser; var skip=SkipBox.IsChecked==true;
        if(loadedSite.Length==0) throw new InvalidOperationException("Сначала получите список видео.");
        // Collections go directly into their named folder; single videos retain site grouping.
        folder=Path.Combine(folder,collection.Length>0 ? CollectionFolder(collection) : Safe(loadedSite));
        Directory.CreateDirectory(folder);
        Log("Папка загрузки: " + folder);
        var archiveFolder=Path.Combine(folder,".carnage"); Directory.CreateDirectory(archiveFolder);
        var archive=Path.Combine(archiveFolder,Safe(format+"-"+(format=="MP3"?"audio":quality))+".txt");
        if(browser.Length>0) parallel=1; // Avoid simultaneous browser cookie database access.
        foreach(var row in selected){row.Status="В очереди";row.Progress="0%";}
        Overall.Value=0; int done=0, errors=0; using var gate=new SemaphoreSlim(parallel);
        var tasks=selected.Select(async row=>
        {
            var entered=false;
            try
            {
                await gate.WaitAsync(token); entered=true; row.Status="Загрузка";
                var a=Common(browser); a.AddRange(new[]{"--no-playlist","--continue","--no-overwrites","--newline","--progress","--progress-template","download:CARNAGE_PROGRESS:%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s","--ffmpeg-location",tools,"--windows-filenames","--trim-filenames","140","--retries","5","--fragment-retries","5","-P",folder,"-o",$"{row.Number:D3} - %(title)s [%(id)s].%(ext)s"});
                if(skip) a.AddRange(new[]{"--download-archive",archive});
                if(format=="MP3") a.AddRange(new[]{"-f","bestaudio/best","-x","--audio-format","mp3","--audio-quality","0"});
                else
                {
                    var h=quality=="best"?"":$"[height<={quality}]";
                    if(format=="MP4") a.AddRange(new[]{"-f",$"bv*{h}[vcodec^=avc1]+ba[acodec^=mp4a]/b{h}[ext=mp4]/bv*{h}+ba/b{h}","--merge-output-format","mp4","--remux-video","mp4"});
                    else { a.AddRange(new[]{"-f",$"bv*{h}+ba/b{h}"}); if(format=="MKV") a.AddRange(new[]{"--merge-output-format","mkv","--remux-video","mkv"}); }
                }
                a.AddRange(new[]{"--",row.Url}); bool already=false;
                var r=await RunAsync(a,token,line=>Ui(()=>{
                    if(line.StartsWith("CARNAGE_PROGRESS:")) { var parts=line[17..].Split('|'); row.Progress=parts[0].Trim(); row.Status=parts.Length>1?"Загрузка · "+parts[1].Trim():"Загрузка"; }
                    else { if(line.Contains("already been recorded in the archive",StringComparison.OrdinalIgnoreCase)||line.Contains("has already been downloaded",StringComparison.OrdinalIgnoreCase)) already=true; Log(line); }
                }));
                if(r.Code==0) {row.Progress="100%";row.Status=already?"Уже скачано":"Готово";}
                else {errors++;row.Status="Ошибка (см. журнал)";}
            }
            catch(OperationCanceledException){row.Status="Остановлено";}
            catch(Exception ex){errors++;row.Status="Ошибка";Log(ex.Message);}
            finally {if(entered) gate.Release(); done++; if(!closing){Overall.Value=100d*done/selected.Length;Summary.Text=$"Обработано {done}/{selected.Length}; ошибок: {errors}";} }
        }).ToArray();
        await Task.WhenAll(tasks); token.ThrowIfCancellationRequested(); Summary.Text=$"Завершено: {done-errors}/{done}; ошибок: {errors}.";
    });
    private void StopClick(object sender,RoutedEventArgs e)=>operation?.Cancel();
    private void SelectClick(object sender,RoutedEventArgs e){var value=rows.Any(x=>!x.Selected);foreach(var row in rows)row.Selected=value;}
    private void FolderClick(object sender,RoutedEventArgs e){var dialog=new Microsoft.Win32.OpenFolderDialog{Title="Выберите папку"}; if(Directory.Exists(FolderBox.Text))dialog.InitialDirectory=FolderBox.Text; if(dialog.ShowDialog()==true)FolderBox.Text=dialog.FolderName;}
    private void OpenFolderClick(object sender,RoutedEventArgs e){try{var path=Path.GetFullPath(FolderBox.Text.Trim());Directory.CreateDirectory(path);Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}catch(Exception ex){Log(ex.Message);}}
    private void LoginClick(object sender,RoutedEventArgs e)
    {
        var site = Site(UrlBox.Text.Trim());
        if (site is null) { Log("Сначала вставьте ссылку на поддерживаемую платформу."); return; }
        if(Browser.Length==0) BrowserBox.SelectedIndex=1;
        if(MessageBox.Show("Откроется сайт в браузере по умолчанию. Войдите в выбранном браузере и полностью закройте его. yt-dlp локально читает cookies; пароль не передаётся программе. Используйте отдельный профиль. Продолжить?", "Вход на сайт", MessageBoxButton.YesNo, MessageBoxImage.Information)==MessageBoxResult.Yes)
        {try{Process.Start(new ProcessStartInfo("https://"+site+"/"){UseShellExecute=true});}catch(Exception ex){Log(ex.Message);}}
    }
    private async void UpdateClick(object sender,RoutedEventArgs e)=>await Operate(async token=>{RequireTools();Summary.Text="Обновление ядра…";var r=await RunAsync(new[]{"--ignore-config","-U"},token,line=>Ui(()=>Log(line)));Summary.Text=r.Code==0?"Проверка обновлений завершена.":"Обновление не удалось; см. журнал. Для установщика может требоваться запуск от администратора.";});
    private void WindowClosing(object? sender,CancelEventArgs e){if(operation is not null && MessageBox.Show("Остановить операцию и выйти?","Carnage",MessageBoxButton.YesNo)!=MessageBoxResult.Yes){e.Cancel=true;return;} closing=true;operation?.Cancel();}
}
