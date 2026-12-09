param([Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference = 'Stop'
$Destination = [System.IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Force -Path $Destination | Out-Null
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('carnage-' + [Guid]::NewGuid())
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    $release = 'https://github.com/yt-dlp/yt-dlp/releases/latest/download'
    Invoke-WebRequest "$release/yt-dlp.exe" -OutFile "$tmp/yt-dlp.exe"
    Invoke-WebRequest "$release/SHA2-256SUMS" -OutFile "$tmp/SHA2-256SUMS"
    $line = Get-Content "$tmp/SHA2-256SUMS" | Where-Object { $_ -match '^([0-9a-fA-F]{64})\s+\*?yt-dlp\.exe$' } | Select-Object -First 1
    if (-not $line) { throw 'yt-dlp checksum missing' }
    $expected = ($line -split '\s+')[0]
    if ((Get-FileHash "$tmp/yt-dlp.exe" -Algorithm SHA256).Hash -ne $expected) { throw 'yt-dlp checksum mismatch' }
    Copy-Item "$tmp/yt-dlp.exe" $Destination -Force
    $ff = 'https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip'
    Invoke-WebRequest $ff -OutFile "$tmp/ffmpeg.zip" -MaximumRetryCount 3 -RetryIntervalSec 5
    if ((Get-FileHash "$tmp/ffmpeg.zip" -Algorithm SHA256).Hash -ne 'b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd') { throw 'FFmpeg checksum mismatch' }
    Expand-Archive "$tmp/ffmpeg.zip" -DestinationPath "$tmp/ffmpeg"
    $exe = Get-ChildItem "$tmp/ffmpeg" -Recurse -Filter ffmpeg.exe | Select-Object -First 1
    if (-not $exe) { throw 'ffmpeg.exe not found in archive' }
    Copy-Item $exe.FullName $Destination -Force
    Copy-Item (Join-Path $exe.DirectoryName 'ffprobe.exe') $Destination -Force
    $license = Get-ChildItem "$tmp/ffmpeg" -Recurse -File | Where-Object { $_.Name -match '^LICENSE' } | Select-Object -First 1
    if ($license) { Copy-Item $license.FullName (Join-Path $Destination 'FFmpeg-LICENSE.txt') -Force }
    Invoke-WebRequest 'https://raw.githubusercontent.com/yt-dlp/yt-dlp/master/LICENSE' -OutFile (Join-Path $Destination 'yt-dlp-LICENSE.txt')
    $ytVersion = & (Join-Path $Destination 'yt-dlp.exe') --version
    if ($LASTEXITCODE -ne 0) { throw 'yt-dlp smoke test failed' }
    $ffVersion = & (Join-Path $Destination 'ffmpeg.exe') -version | Select-Object -First 1
    if ($LASTEXITCODE -ne 0) { throw 'ffmpeg smoke test failed' }
    @("yt-dlp: $ytVersion", "FFmpeg: $ffVersion", "yt-dlp source: https://github.com/yt-dlp/yt-dlp", "FFmpeg build: $ff", "FFmpeg source: https://ffmpeg.org/download.html", "FFmpeg archive SHA256: $((Get-FileHash "$tmp/ffmpeg.zip" -Algorithm SHA256).Hash)") | Set-Content (Join-Path $Destination 'THIRD-PARTY.txt') -Encoding UTF8
} finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
