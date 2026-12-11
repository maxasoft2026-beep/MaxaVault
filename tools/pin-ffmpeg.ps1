# Закрепва вградения ffmpeg: проверява, че сборката е LGPL (без --enable-gpl / --enable-nonfree),
# записва SHA-256 на ffmpeg.exe и ffprobe.exe в src\MaxaVault.Media\Ffmpeg.cs и описанието на сборката
# в src\MaxaVault.App\licenses\FFmpeg-build.txt. Пуска се след всяка смяна на ffmpeg.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dir  = "$root\src\MaxaVault.App\ffmpeg"
$cs   = "$root\src\MaxaVault.Media\Ffmpeg.cs"
foreach ($f in 'ffmpeg.exe', 'ffprobe.exe') { if (-not (Test-Path "$dir\$f")) { throw "Липсва $dir\$f" } }

$ver = & "$dir\ffmpeg.exe" -hide_banner -version 2>&1 | Out-String
if ($ver -match '--enable-gpl' -or $ver -match '--enable-nonfree') {
  throw "Тази сборка на ffmpeg е GPL/nonfree – трябва LGPL (BtbN ...-win64-lgpl...)."
}
$enc = & "$dir\ffmpeg.exe" -hide_banner -encoders 2>&1 | Out-String
if ($enc -notmatch ' h264_mf ' -and $enc -notmatch ' libx264 ') { throw "В сборката няма кодер за H.264 (h264_mf)." }

$h1 = (Get-FileHash "$dir\ffmpeg.exe"  -Algorithm SHA256).Hash
$h2 = (Get-FileHash "$dir\ffprobe.exe" -Algorithm SHA256).Hash
$text = [IO.File]::ReadAllText($cs)
$text = $text -replace 'FfmpegSha256 = "[0-9A-F]*";',  "FfmpegSha256 = `"$h1`";"
$text = $text -replace 'FfprobeSha256 = "[0-9A-F]*";', "FfprobeSha256 = `"$h2`";"
[IO.File]::WriteAllText($cs, $text, (New-Object Text.UTF8Encoding $true))

$first = ($ver -split "`n")[0].Trim()
Set-Content "$root\src\MaxaVault.App\licenses\FFmpeg-build.txt" -Encoding UTF8 -Value @(
  "MaxaVault includes FFmpeg (ffmpeg.exe, ffprobe.exe), unmodified, used as separate programs.",
  "FFmpeg is licensed under the GNU Lesser General Public License (LGPL) version 2.1 or later – see FFmpeg-LICENSE.txt.",
  "Build: BtbN FFmpeg-Builds (https://github.com/BtbN/FFmpeg-Builds), win64 LGPL.",
  "Source code: https://github.com/FFmpeg/FFmpeg (the exact version below) and the build scripts at https://github.com/BtbN/FFmpeg-Builds.",
  "",
  $ver.Trim())
Write-Host "$first"
Write-Host "ffmpeg.exe  $h1"
Write-Host "ffprobe.exe $h2"
Write-Host "Готово. Пусни: dotnet build MaxaVault.sln"
