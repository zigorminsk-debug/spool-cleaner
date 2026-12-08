# Удаляет службу SpoolCleaner. Запускать от имени администратора.
[CmdletBinding()]
param([string]$ServiceName = 'SpoolCleaner')

$ErrorActionPreference = 'Continue'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Требуются права администратора. Запустите PowerShell "от имени администратора".'
}

& sc.exe stop $ServiceName | Out-Null
Start-Sleep -Seconds 2
& sc.exe delete $ServiceName | Out-Null

Write-Host "Служба $ServiceName удалена. Логи остались в $env:ProgramData\SpoolCleaner\logs" -ForegroundColor Green
