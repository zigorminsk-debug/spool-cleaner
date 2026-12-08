# Устанавливает/обновляет службу SpoolCleaner. Запускать от имени администратора.
[CmdletBinding()]
param(
    [string]$BinaryPath = (Join-Path $PSScriptRoot 'SpoolCleaner.exe'),
    [string]$ServiceName = 'SpoolCleaner',
    [switch]$NoStart
)

$ErrorActionPreference = 'Stop'

function Assert-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Требуются права администратора. Запустите PowerShell "от имени администратора".'
    }
}

Assert-Administrator

if (-not (Test-Path $BinaryPath)) {
    throw "Не найден файл: $BinaryPath"
}

$BinaryPath = (Resolve-Path $BinaryPath).Path
Write-Host "Установка службы $ServiceName -> $BinaryPath" -ForegroundColor Cyan

& sc.exe stop $ServiceName | Out-Null
Start-Sleep -Seconds 2
& sc.exe delete $ServiceName | Out-Null

# own + auto start + LocalSystem: служба стартует вместе с системой
& sc.exe create $ServiceName binPath= "`"$BinaryPath`"" start= auto obj= LocalSystem type= own
if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 1073) {
    throw "sc create завершился с кодом $LASTEXITCODE"
}

& sc.exe description $ServiceName "Очищает папку очереди печати (spool\PRINTERS) и восстанавливает права доступа (Все = полный доступ)."
& sc.exe failure $ServiceName reset= 3600 actions= restart/60000/restart/60000
& sc.exe config $ServiceName delayedautostart= no

if (-not $NoStart) {
    & sc.exe start $ServiceName
}

& sc.exe query $ServiceName
Write-Host "Готово. Логи: $env:ProgramData\SpoolCleaner\logs" -ForegroundColor Green
