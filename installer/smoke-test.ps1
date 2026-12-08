# CI smoke test: silent install -> service must be RUNNING -> silent uninstall -> service must be gone.
# Every failure is reported as a ::error annotation AND uploaded as a step summary,
# because raw runner logs are not always retrievable.

$ErrorActionPreference = 'Stop'
if (-not $env:SMOKE_TRANSCRIPT) { $env:SMOKE_TRANSCRIPT = 'C:\smoke-transcript.log' }
Set-Content -Path $env:SMOKE_TRANSCRIPT -Value "# smoke transcript" -ErrorAction SilentlyContinue
$script:Transcript = New-Object System.Collections.Generic.List[string]
$script:LastStep = 'start'

function Note([string]$message) {
    $script:Transcript.Add($message)
    Add-Content -Path $env:SMOKE_TRANSCRIPT -Value $message -ErrorAction SilentlyContinue
    Write-Host $message
}

function Tail([string]$path, [int]$lines = 30) {
    if (-not $path -or -not (Test-Path $path)) { return "(no file: $path)" }
    return ((Get-Content $path -Tail $lines) -join "`n")
}

function Fail([string]$title, [string]$message) {
    $clean = ($message -replace '%', '%25' -replace "`r", '' -replace "`n", ' ')
    if ($clean.Length -gt 800) { $clean = $clean.Substring(0, 800) }
    Write-Host "::error title=$title::$clean"
    if ($env:GITHUB_STEP_SUMMARY) {
        $body = @(
            "## Smoke test failed: $title",
            '',
            '**Step:** ' + $script:LastStep,
            '',
            '**Detail**',
            '',
            '```',
            $message,
            '```',
            '',
            '**Full transcript**',
            '',
            '```',
            ($script:Transcript -join "`n"),
            '```'
        ) -join "`n"
        Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value $body
    }
    exit 1
}

function Step([string]$name) {
    $script:LastStep = $name
    Note "=== $name ==="
}

try {
    Step 'locate setup'
    $setup = Get-ChildItem dist -Filter '*Setup*.exe' | Select-Object -First 1
    if (-not $setup) { Fail 'Smoke' 'setup.exe not found' }
    Note "Installer: $($setup.Name) ($([math]::Round($setup.Length/1MB,1)) MB)"

    Step 'silent install'
    $proc = Start-Process -FilePath $setup.FullName `
        -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/LOG=C:\setup-install.log' -Wait -PassThru
    Note "setup exit code: $($proc.ExitCode)"
    if ($proc.ExitCode -ne 0) {
        Fail 'Setup exit code' "exit=$($proc.ExitCode)`n$(Tail 'C:\setup-install.log' 50)"
    }

    Step 'wait for service'
    $state = ''
    for ($i = 0; $i -lt 20; $i++) {
        Start-Sleep -Seconds 3
        $state = (sc.exe query SpoolCleaner 2>&1 | Out-String)
        if ($state -match 'RUNNING') { break }
    }
    Note $state
    if ($state -notmatch 'RUNNING') {
        $logDir = "$env:ProgramData\SpoolCleaner\logs"
        $serviceLog = if (Test-Path $logDir) { (Get-ChildItem $logDir | Select-Object -Last 1).FullName } else { '' }
        Fail 'Service not running' "state:`n$state`n-- setup log --`n$(Tail 'C:\setup-install.log' 40)`n-- service log --`n$(Tail $serviceLog 40)"
    }

    Step 'check start type'
    $startType = (sc.exe qc SpoolCleaner | Out-String)
    Note $startType
    if ($startType -notmatch 'AUTO_START') { Fail 'Start type' $startType }

    Step 'service log'
    $logDir = "$env:ProgramData\SpoolCleaner\logs"
    if (Test-Path $logDir) {
        $latest = (Get-ChildItem $logDir | Select-Object -Last 1).FullName
        Note (Tail $latest 25)
    }

    Step 'spool ACL'
    Note ((icacls C:\Windows\System32\spool\PRINTERS | Out-String))

    Step 'locate uninstaller'
    $appDir = $null
    foreach ($candidate in @("$env:ProgramFiles\Spool Cleaner", "${env:ProgramFiles(x86)}\Spool Cleaner")) {
        if ($candidate -and (Test-Path $candidate)) { $appDir = $candidate; break }
    }
    if (-not $appDir) { Fail 'Uninstall' 'Install directory not found' }
    $uninstaller = Get-ChildItem $appDir -Filter 'unins*.exe' | Select-Object -First 1
    if (-not $uninstaller) { Fail 'Uninstall' "No uninstaller in $appDir" }
    Note "Uninstaller: $($uninstaller.FullName)"

    Step 'silent uninstall'
    $proc = Start-Process -FilePath $uninstaller.FullName `
        -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/LOG=C:\setup-uninstall.log' -Wait -PassThru
    Note "uninstall exit code: $($proc.ExitCode)"
    if ($proc.ExitCode -ne 0) {
        Fail 'Uninstall exit code' "exit=$($proc.ExitCode)`n$(Tail 'C:\setup-uninstall.log' 50)"
    }

    Step 'service must be gone'
    $code = 0
    $after = ''
    for ($i = 0; $i -lt 10; $i++) {
        Start-Sleep -Seconds 2
        $after = (sc.exe query SpoolCleaner 2>&1 | Out-String)
        $code = $LASTEXITCODE
        Note "sc query exit code: $code"
        if ($code -eq 1060) { break }
    }
    Note $after
    if ($code -ne 1060) {
        Fail 'Service still registered' "sc query exit code: $code`n$after`n-- uninstall log --`n$(Tail 'C:\setup-uninstall.log' 40)"
    }

    Step 'done'
    Note 'Smoke test passed: install -> RUNNING -> uninstall -> removed.'
    exit 0
}
catch {
    Fail 'Smoke test exception' "$($_.Exception.GetType().Name): $($_.Exception.Message)`n$($_.ScriptStackTrace)`n-- setup log --`n$(Tail 'C:\setup-install.log' 40)"
}
