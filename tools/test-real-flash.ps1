# Проба на MaxaVault върху ИСТИНСКА флашка (FlashRealTests). ТРИЕ ЦЯЛАТА ФЛАШКА.
# Пуска се от PowerShell като администратор. Флашката се посочва точно: номер|модел|размер в байтове. В текстовете - без български кавички (PowerShell 5.1 ги чете като край на текста).
# Пример: .\tools\test-real-flash.ps1 -Disk 1 -Model "Generic Flash Disk" -Size 8053063680
param(
  [Parameter(Mandatory)][int]$Disk,
  [Parameter(Mandatory)][string]$Model,
  [Parameter(Mandatory)][long]$Size,
  [ValidateSet('all','check')][string]$Phase = 'all',  # check = само отваряне на вече криптираната флашка
  [switch]$Fill                                         # пълнене със случайни данни (на бавна флашка - 30+ мин)
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
# Целият изход (и грешките преди теста) – в test-sandbox\real-flash-run.log, за да се види и след затваряне.
New-Item -ItemType Directory -Force (Join-Path $root "test-sandbox") | Out-Null
Start-Transcript -Path (Join-Path $root "test-sandbox\real-flash-run.log") -Append | Out-Null
trap { Write-Host "ГРЕШКА: $_" -ForegroundColor Red; Stop-Transcript | Out-Null; break }
Write-Host "Потребител: $([Security.Principal.WindowsIdentity]::GetCurrent().Name), PowerShell $($PSVersionTable.PSVersion)"
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { throw "Пусни PowerShell като администратор." }

$d = Get-Disk -Number $Disk
Write-Host "Диск $Disk : $($d.FriendlyName), $($d.Size) байта, $($d.BusType)"
if ($d.FriendlyName -notlike "*$Model*" -or $d.Size -ne $Size -or $d.BusType -ne 'USB' -or $d.IsSystem -or $d.IsBoot) {
  throw "Дискът не съвпада с посочената флашка - нищо не е пипнато."
}

$log = Join-Path $root "test-sandbox\real-flash.log"
New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
$env:MAXAVAULT_REAL_FLASH = "$Disk|$Model|$Size"
$env:MAXAVAULT_REAL_FLASH_PHASE = $Phase
$env:MAXAVAULT_REAL_FLASH_FILL = $(if ($Fill) { '1' } else { '0' })
$env:MAXAVAULT_REAL_FLASH_PROGRESS = Join-Path $root "test-sandbox\real-flash-progress.txt"
# Паролите на пробната флашка се въвеждат тук и не се пазят никъде.
foreach ($n in 'OUTER','HIDDEN') {
  $s = Read-Host -AsSecureString "Парола на пробната флашка ($n)"
  Set-Item "env:MAXAVAULT_REAL_FLASH_${n}_PW" ([Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($s)))
}
Write-Host "Режим: $Phase. Ход на теста (на живо): $env:MAXAVAULT_REAL_FLASH_PROGRESS"
# dotnet пише [FAIL] в изхода за грешки; с 'Stop' PowerShell 5.1 прекъсва теста точно там - затова cmd /c и 'Continue'.
$ErrorActionPreference = 'Continue'
cmd /c "dotnet test `"$root\tests\MaxaVault.Tests`" --no-build --filter FullyQualifiedName~FlashRealTests --logger `"console;verbosity=detailed`" 2>&1" | Tee-Object -FilePath $log
Write-Host ""
Write-Host "Логът е в $log"
Stop-Transcript | Out-Null
