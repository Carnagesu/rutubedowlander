#define MyAppName "Carnage Video Downloader"
#define MyAppVersion "0.2.1"
[Setup]
AppId={{F32072B9-FEEB-48D7-A8A1-260D643D402C}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
DefaultDirName={localappdata}\Programs\CarnageVideoDownloader
DefaultGroupName={#MyAppName}
OutputDir=..\dist
OutputBaseFilename=CarnageVideoDownloader_Setup_win-x64
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
WizardStyle=modern
UninstallDisplayIcon={app}\CarnageVideoDownloader.exe
[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; Flags: checkedonce
[Files]
Source: "..\dist\portable\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\Carnage Video Downloader"; Filename: "{app}\CarnageVideoDownloader.exe"
Name: "{userdesktop}\Carnage Video Downloader"; Filename: "{app}\CarnageVideoDownloader.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\CarnageVideoDownloader.exe"; Description: "Запустить Carnage Video Downloader"; Flags: nowait postinstall skipifsilent
