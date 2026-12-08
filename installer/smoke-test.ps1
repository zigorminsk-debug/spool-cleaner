# CI smoke test: silent install -> service must be RUNNING -> silent uninstall -> service must be gone.
# Any failure is reported as a GitHub annotation (runner raw logs are not always retrievable).
$ErrorActionPreference = 'Stop'

function Fail([string]$title, [string]$message) {
    $clean = ($message -replace '%', '%25' -replace "`r", '' -replace "`n", ' ')
    if ($clean.Length -gt 900) { $clean = $clean.Substring(0, 900) }
    Write-Host "::error title=$title::$clean"
    exit 1
}

function Tail([string]$path, [int]$lines = 25) {
    if (-not (Test-Path $path)) { return "(no file: $path)" }
    return (Get-Content $path -Tail $lines) -join "`n"
}

try {

$setup = Get-ChildItem dist -Filter '*Setup*.exe' | Select-Object -First 1
if (-not $setup) { Fail 'Smoke' 'setup.exe not found' }
Write-Host "Installer: $($setup.Name) ($([math]::Round($setup.Length/1MB,1)) MB)"

# --- install -----------------------------------------------------------------
$proc = Start-Process -FilePath $setup.FullName `
    -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/LOG=C:\setup-install.log' -Wait -PassThru
if ($proc.ExitCode -ne 0) {
    Fail 'Setup exit code' "exit=$($proc.ExitCode)`n$(Tail 'C:\setup-install.log' 40)"
}

$state = ''
for ($i = 0; $i -lt 20; $i++) {
    Start-Sleep -Seconds 3
    $state = (sc.exe query SpoolCleaner 2>&1 | Out-String)
    if ($state -match 'RUNNING') { break }
}
Write-Host $state
if ($state -notmatch 'RUNNING') {
    $logDir = "$env:ProgramData\SpoolCleaner\logs"
    $serviceLog = if (Test-Path $logDir) { (Get-ChildItem $logDir | Select-Object -Last 1).FullName } else { '' }
    Fail 'Service not running' "$state`n--- setup log ---`n$(Tail 'C:\setup-install.log' 30)`n--- service log ---`n$(Tail $serviceLog 30)"
}

$startType = (sc.exe qc SpoolCleaner | Out-String)
Write-Host $startType
if ($startType -notmatch 'AUTO_START') { Fail 'Start type' $startType }

Write-Host '--- service log ---'
$logDir = "$env:ProgramData\SpoolCleaner\logs"
if (Test-Path $logDir) {
    Get-Content (Get-ChildItem $logDir | Select-Object -Last 1).FullName -Tail 25 | Write-Host
}

Write-Host '--- spool folder ACL ---'
(icacls C:\Windows\System32\spool\PRINTERS | Out-String) | Write-Host

# --- uninstall ---------------------------------------------------------------
$appDir = $null
foreach ($candidate in @("$env:ProgramFiles\Spool Cleaner", "${env:ProgramFiles(x86)}\Spool Cleaner")) {
    if ($candidate -and (Test-Path $candidate)) { $appDir = $candidate; break }
}
if (-not $appDir) { Fail 'Uninstall' 'Install directory not found' }

$uninstaller = Get-ChildItem $appDir -Filter 'unins*.exe' | Select-Object -First 1
if (-not $uninstaller) { Fail 'Uninstall' "No uninstaller in $appDir" }

$proc = Start-Process -FilePath $uninstaller.FullName `
    -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/LOG=C:\setup-uninstall.log' -Wait -PassThru
if ($proc.ExitCode -ne 0) {
    Fail 'Uninstall exit code' "exit=$($proc.ExitCode)`n$(Tail 'C:\setup-uninstall.log' 40)"
}

$after = ''
for ($i = 0; $i -lt 10; $i++) {
    Start-Sleep -Seconds 2
    $after = (sc.exe query SpoolCleaner 2>&1 | Out-String)
    if ($after -match '1060') { break }
}
Write-Host $after
if ($after -notmatch '1060') {
    Fail 'Service still registered' "$after`n--- uninstall log ---`n$(Tail 'C:\setup-uninstall.log' 30)"
}

Write-Host 'Smoke test passed: install -> RUNNING -> uninstall -> removed.'

}
catch {
    Fail 'Smoke test exception' "$($_.Exception.Message)`n$($_.ScriptStackTrace)`n--- setup log ---`n$(Tail 'C:\setup-install.log' 40)"
}
