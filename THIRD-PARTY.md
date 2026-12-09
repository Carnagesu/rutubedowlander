# Сторонние компоненты

- yt-dlp: https://github.com/yt-dlp/yt-dlp — исходники и лицензии; upstream Windows executable includes dependencies with separate licenses. https://github.com/yt-dlp/yt-dlp/blob/master/LICENSE
- FFmpeg: https://ffmpeg.org/ — Windows essentials build from https://github.com/GyanD/codexffmpeg/releases/tag/9.1 (GPL-enabled). Исходники: https://ffmpeg.org/download.html; параметры сборки: `ffmpeg -version`. При распространении бинарников необходимо выполнить условия применимых лицензий, включая предоставление соответствующего исходного кода для GPL-компонентов.
- .NET runtime: https://github.com/dotnet/runtime и https://github.com/dotnet/wpf — MIT и отдельные third-party notices.
- Inno Setup: https://jrsoftware.org/isinfo.php — лицензия сборщика; проверить условия применимого использования.

`tools/THIRD-PARTY.txt` содержит фактические версии и источник сборки инструментов; лицензии копируются при подготовке сборки. Исходники приложения не включают сторонние бинарники. Перед публичной публикацией артефактов необходимо проверить лицензионные обязательства, включая точное соответствие исходников бинарникам; для личной сборки этого шага публикации не требуется.
