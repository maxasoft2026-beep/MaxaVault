# Прави готовите файлове на MaxaVault в папка release\:
#   MaxaVault_Setup_<версия>.exe    – инсталатор (Inno Setup)
#   MaxaVault_Portable_<версия>.zip – преносима папка за флашка (с portable.txt)
# Стъпки: publish (вграден .NET, win-x64) → инсталатор → zip. Старите папки publish\ и release\
# не се трият автоматично – ако ги има, скриптът спира.
# -Sign: подписва MaxaVault*.exe/.dll, деинсталатора и инсталатора със сертификата Certum Open Source
#        (tools\sign.ps1; трябва SimplySign Desktop с вход). Драйверът veracrypt.sys не се пипа (подписан е от Microsoft).
param([switch]$Sign)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$ver = ([xml](Get-Content "$root\Directory.Build.props")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$pub = "$root\publish\MaxaVault"
$rel = "$root\release"
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Няма Inno Setup 6 (ISCC.exe)." }
if (Test-Path $pub) { throw "Има стара папка $pub – изтрий я ръчно." }
if (Test-Path "$rel\MaxaVault_Setup_$ver.exe") { throw "Вече има инсталатор за $ver." }
if ($Sign -and -not (Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object { $_.Issuer -match 'Certum' -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) })) {
  throw "Няма сертификат Certum в CurrentUser\My – влез в SimplySign Desktop или пусни без -Sign."
}

# От v1.3.0 ffmpeg НЕ влиза в готовите файлове (тегли се при нужда), но контролните суми трябва да са закрепени.
if ((Get-Content "$root\src\MaxaVault.Media\Ffmpeg.cs" -Raw) -match 'Sha256 = "";') {
  throw "Контролните суми на ffmpeg не са закрепени – пусни tools\pin-ffmpeg.ps1."
}

Write-Host "Версия $ver – publish..."
dotnet publish "$root\src\MaxaVault.App" -c Release -r win-x64 --self-contained -o $pub -nologo -v q
if ($LASTEXITCODE) { throw "publish на програмата не мина" }
# Помощникът – след програмата, за да остане неговата self-contained настройка.
dotnet publish "$root\src\MaxaVault.OfficeHelper" -c Release -r win-x64 --self-contained -o $pub -nologo -v q
if ($LASTEXITCODE) { throw "publish на помощника не мина" }
if ((Test-Path "$pub\ffmpeg\ffmpeg.exe") -or (Test-Path "$pub\ffmpeg\ffprobe.exe")) { throw "ffmpeg не бива да е в готовите файлове (v1.3.0+)." }

$signArgs = @()
if ($Sign) {
  Write-Host "Подпис (Certum)..."
  & powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$root\tools\sign.ps1" (Get-ChildItem $pub -File | Where-Object { $_.Name -like 'MaxaVault*' -and $_.Extension -in '.exe', '.dll' } | ForEach-Object FullName)
  if ($LASTEXITCODE) { throw "Подписът не мина" }
  $signArgs = @('/DSign', "/Smvsign=powershell.exe -NoProfile -ExecutionPolicy Bypass -File `$q$root\tools\sign.ps1`$q `$f")
}

Write-Host "Инсталатор..."
New-Item -ItemType Directory -Force $rel | Out-Null
& $iscc /Q "/DAppVer=$ver" @signArgs "$root\installer\MaxaVault.iss"
if ($LASTEXITCODE) { throw "Inno Setup не мина" }

Write-Host "Преносим zip..."
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("mv_portable_" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory "$tmp\MaxaVault" | Out-Null
Copy-Item "$pub\*" "$tmp\MaxaVault" -Recurse
Set-Content "$tmp\MaxaVault\portable.txt" -Encoding UTF8 -Value @(
  'MaxaVault – преносим режим / portable mode.',
  'Настройките стоят в тази папка (settings.json). Ако на компютъра няма драйвер, MaxaVault го зарежда временно и го маха при изход.',
  'Settings are kept in this folder. If the computer has no driver, MaxaVault loads it temporarily and removes it on exit.')
# В PowerShell 5.1 и Compress-Archive, и ZipFile.CreateFromDirectory пишат пътищата с „\“ (7-Zip и др. ги
# показват плоско). Затова файл по файл, с „/“ – както иска форматът ZIP.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zipPath = "$rel\MaxaVault_Portable_$ver.zip"
$zip = [IO.Compression.ZipFile]::Open($zipPath, 'Create')
try {
  foreach ($f in Get-ChildItem "$tmp\MaxaVault" -Recurse -File) {
    $name = 'MaxaVault/' + $f.FullName.Substring("$tmp\MaxaVault\".Length).Replace('\', '/')
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $name, 'Optimal')
  }
} finally { $zip.Dispose() }
Remove-Item $tmp -Recurse -Force

Get-ChildItem $rel | ForEach-Object { "{0}  {1:N1} МБ" -f $_.Name, ($_.Length / 1MB) }
