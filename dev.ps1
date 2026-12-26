<#
.SYNOPSIS
dev.ps1 — Windows PowerShell runner for the Fixo / TradieHunter dev & QA stack.

.DESCRIPTION
Usage:
  .\dev.ps1 qa                  # copy qa-credentials\, start Docker, wait for API/MailHog, seed QA data
  .\dev.ps1 qa -Fresh           # wipe Docker volumes (fresh DB/Redis/Azurite), start, wait, and seed
  .\dev.ps1 qa -Build           # rebuild Docker images, start, wait, and seed
  .\dev.ps1 qa -Personas        # also provision fresh qa+<runid>-* accounts via e2e-personas.py
  .\dev.ps1 docker              # Docker services only (no Flutter)
  .\dev.ps1 stop                # stop all Docker services
  .\dev.ps1 android             # start Docker services + Flutter (Android emulator)
  .\dev.ps1 android2            # start Docker services + Flutter on TWO Android emulators (parallel)
  .\dev.ps1 android-attach      # attach Flutter to the 2nd Android emulator using last build
  .\dev.ps1 web                 # start Docker services + Flutter (Chrome)

Prerequisites: Docker Desktop, Flutter on host, Python 3 (for QA fixture scripts),
and qa-credentials.zip unzipped to .\qa-credentials\ (or mobile\.env.json filled in).
#>

[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$Command = "android",

    [Alias("reset")]
    [switch]$Fresh,

    [switch]$Build,

    [switch]$Personas,

    [Alias("h")]
    [switch]$Help,

    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = "Stop"

# Allow Unix-style flags (--fresh, --reset, --build, --personas, --help)
foreach ($arg in $ExtraArgs) {
    switch ($arg) {
        "--fresh"    { $Fresh = $true }
        "--reset"    { $Fresh = $true }
        "--build"    { $Build = $true }
        "--personas" { $Personas = $true }
        "--help"     { $Help = $true }
        "-h"         { $Help = $true }
        default {
            Write-Host "✖ Unknown flag: $arg" -ForegroundColor Red
            exit 1
        }
    }
}

$RepoRoot       = Split-Path -Parent $MyInvocation.MyCommand.Path
$ComposeFile    = Join-Path $RepoRoot "docker-compose.yml"
$MobileDir      = Join-Path $RepoRoot "mobile"
$EnvJson        = Join-Path $MobileDir ".env.json"
$EnvJsonExample = Join-Path $MobileDir ".env.json.example"

function Write-Info([string]$Message) { Write-Host "▶ $Message" -ForegroundColor Green }
function Write-Warn([string]$Message) { Write-Host "⚠ $Message" -ForegroundColor Yellow }
function Write-Err([string]$Message)  { Write-Host "✖ $Message" -ForegroundColor Red }

if ($Help -or $Command -in @("-h", "--help", "help")) {
    Write-Host "Usage: .\dev.ps1 [qa|docker|stop|android|android2|android-attach|web] [-Fresh] [-Build] [-Personas]"
    exit 0
}

function Ensure-JwtSecret {
    if (-not [string]::IsNullOrWhiteSpace($env:JWT_SECRET)) { return }
    $envFile = Join-Path $RepoRoot ".env"
    if (Test-Path $envFile) {
        $line = Get-Content $envFile | Where-Object { $_ -match '^JWT_SECRET=(.+)$' } | Select-Object -Last 1
        if ($line -and $line -match '^JWT_SECRET=(.+)$') {
            $val = $Matches[1].Trim()
            if ($val.Length -ge 32 -and -not $val.StartsWith("GOCSPX-")) { return }
        }
    }
    $bytes = New-Object byte[] 48
    [System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
    $env:JWT_SECRET = [Convert]::ToBase64String($bytes)
}

function Invoke-DockerStop {
    Ensure-JwtSecret
    Write-Info "Stopping Docker services..."
    docker compose -f $ComposeFile down
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

function Invoke-DockerStart([bool]$DoBuild) {
    Ensure-JwtSecret
    if ($DoBuild) {
        Write-Info "Building and starting Docker services..."
        docker compose -f $ComposeFile up -d --build
    } else {
        Write-Info "Starting Docker services (skipping rebuild — pass -Build to force)..."
        docker compose -f $ComposeFile up -d
    }
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Info "Services up. API -> http://localhost:5000  Admin -> http://localhost:3000"
}

function Install-QaCredentials {
    $srcDir = Join-Path $RepoRoot "qa-credentials"
    $nested = Join-Path $srcDir "qa-credentials"
    if ((Test-Path $nested) -and -not (Test-Path (Join-Path $srcDir ".env"))) {
        $srcDir = $nested
    }

    if (Test-Path $srcDir) {
        Write-Info "Copying QA credentials from $srcDir..."
        $count = 0
        $files = Get-ChildItem -Path $srcDir -File -Recurse -Force
        foreach ($f in $files) {
            if ($f.Name -eq ".DS_Store") { continue }
            $rel = $f.FullName.Substring($srcDir.Length).TrimStart('\', '/')
            $dest = Join-Path $RepoRoot $rel
            $destParent = Split-Path -Parent $dest
            if (-not (Test-Path $destParent)) {
                New-Item -ItemType Directory -Path $destParent -Force | Out-Null
            }
            Copy-Item -Path $f.FullName -Destination $dest -Force
            $count++
        }
        Write-Info "Copied $count credential file(s) into repo paths."
    } elseif ((Test-Path (Join-Path $RepoRoot ".env")) -and (Test-Path (Join-Path $RepoRoot "backend\firebase-service-account.json"))) {
        Write-Info "No qa-credentials\ folder found; using existing local credential files."
    } else {
        Write-Err "Missing qa-credentials\ folder and local credential files (.env, backend\firebase-service-account.json)."
        Write-Err "Unzip qa-credentials.zip into $RepoRoot\qa-credentials and re-run."
        exit 1
    }
}

function Wait-ForUrl([string]$Label, [string]$Url, [int]$MaxAttempts = 60) {
    Write-Info "Waiting for $Label ($Url)..."
    for ($i = 1; $i -le $MaxAttempts; $i++) {
        try {
            $resp = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 5 -ErrorAction Stop
            if ($resp.StatusCode -eq 200) {
                Write-Info "$Label is ready."
                return
            }
        } catch {
            # keep waiting
        }
        Start-Sleep -Seconds 2
    }
    Write-Err "$Label did not become ready at $Url after $($MaxAttempts * 2)s."
    Write-Err "Check logs with: docker compose logs -f api"
    exit 1
}

function Wait-ForAdminSeed([string]$ApiBase) {
    Write-Info "Waiting for AdminSeedService (superadmin login)..."
    $body = '{"email":"admin@tradiehunter.nz","password":"Admin1!TH"}'
    for ($i = 1; $i -le 30; $i++) {
        try {
            $resp = Invoke-WebRequest -Uri "$ApiBase/api/auth/login" -Method POST -ContentType "application/json" -Body $body -UseBasicParsing -TimeoutSec 5 -ErrorAction Stop
            if ($resp.StatusCode -eq 200) {
                Write-Info "Admin seed ready."
                return
            }
        } catch {
            # keep waiting
        }
        Start-Sleep -Seconds 1
    }
    Write-Err "Superadmin login did not succeed after 30s."
    exit 1
}

function Invoke-Psql([string]$Sql) {
    $out = $Sql | docker compose -f $ComposeFile exec -T db psql -U fixo -d fixo -tA 2>$null
    if ($null -eq $out) { return "" }
    return ($out | Out-String).Trim()
}

function Invoke-ApiJson([string]$Method, [string]$Url, [object]$Body = $null, [string]$Token = "") {
    $headers = @{}
    if ($Token) { $headers["Authorization"] = "Bearer $Token" }
    $json = if ($null -ne $Body) { $Body | ConvertTo-Json -Depth 10 -Compress } else { $null }
    try {
        if ($null -ne $json) {
            $resp = Invoke-WebRequest -Uri $Url -Method $Method -Headers $headers -ContentType "application/json" -Body $json -UseBasicParsing -TimeoutSec 15 -ErrorAction Stop
        } else {
            $resp = Invoke-WebRequest -Uri $Url -Method $Method -Headers $headers -UseBasicParsing -TimeoutSec 15 -ErrorAction Stop
        }
        $parsed = $null
        if ($resp.Content) {
            try { $parsed = $resp.Content | ConvertFrom-Json } catch { $parsed = $resp.Content }
        }
        return @{ Status = [int]$resp.StatusCode; Body = $parsed }
    } catch {
        $statusCode = 0
        $errBody = $_.Exception.Message
        if ($_.Exception.Response) {
            $statusCode = [int]$_.Exception.Response.StatusCode
            try {
                $reader = New-Object System.IO.StreamReader($_.Exception.Response.GetResponseStream())
                $errBody = $reader.ReadToEnd()
            } catch {}
        }
        return @{ Status = $statusCode; Body = $errBody }
    }
}

function Invoke-SeedTestAccounts([string]$ApiBase, [string]$MailhogBase) {
    $api = "$ApiBase/api"
    $pass = "Test1234!"

    Write-Host ""
    Write-Host "=== Fixo Test Account Seed ==="
    Write-Host "API: $api"
    Write-Host ""

    function Test-AccountExists([string]$Email) {
        $c = Invoke-Psql "SELECT count(*) FROM `"AspNetUsers`" WHERE `"Email`"='$Email';"
        return ([int]($c -replace '\D', '0')) -gt 0
    }

    function Set-EmailVerified([string]$Email) {
        [void](Invoke-Psql "UPDATE `"AspNetUsers`" SET `"EmailVerified`"=true, `"EmailVerifiedAtUtc`"=now() WHERE `"Email`"='$Email';")
    }

    function Get-AuthToken([string]$Email, [string]$Password) {
        $r = Invoke-ApiJson "POST" "$api/auth/login" @{ email = $Email; password = $Password }
        if ($r.Status -eq 200 -and $r.Body.token) { return [string]$r.Body.token }
        return ""
    }

    # 1. homeowner-a@fixo.test
    $email = "homeowner-a@fixo.test"
    if (Test-AccountExists $email) {
        Write-Host "SKIP  $email already exists" -ForegroundColor Yellow
    } else {
        $r = Invoke-ApiJson "POST" "$api/auth/register" @{ firstName = "Homeowner"; lastName = "Alpha"; email = $email; password = $pass; role = 0 }
        if ($r.Status -in @(200, 201)) {
            Set-EmailVerified $email
            Write-Host "PASS  Created $email (Homeowner, verified)" -ForegroundColor Green
        } else {
            Write-Err "Failed to create $email (HTTP $($r.Status)): $($r.Body)"
            exit 1
        }
    }

    [void](Invoke-Psql "UPDATE `"Jobs`" SET `"Status`"='Cancelled', `"CancelReasonCode`"='homeowner_changed_mind', `"UpdatedAtUtc`"=NOW() WHERE `"Title`" LIKE 'Shot %' AND `"Status`"='AwaitingPayment';")
    [void](Invoke-Psql "UPDATE `"AccountFlags`" SET `"Resolved`"=true, `"ResolvedAtUtc`"=NOW(), `"Note`"=COALESCE(`"Note`",'') || E'\nResolved: seed account reset' WHERE `"UserId`"=(SELECT `"Id`" FROM `"AspNetUsers`" WHERE `"Email`"='$email') AND `"Type`"='OverduePayment' AND `"Resolved`"=false;")

    # 2. tradie-verified@fixo.test
    $email = "tradie-verified@fixo.test"
    if (-not (Test-AccountExists $email)) {
        $r = Invoke-ApiJson "POST" "$api/auth/register" @{ firstName = "Tradie"; lastName = "Verified"; email = $email; password = $pass; role = 1 }
        if ($r.Status -notin @(200, 201)) {
            Write-Err "Failed to create $email (HTTP $($r.Status)): $($r.Body)"
            exit 1
        }
        Write-Host "PASS  Created $email" -ForegroundColor Green
    }
    Set-EmailVerified $email
    $trToken = Get-AuthToken $email $pass
    if ($trToken) {
        [void](Invoke-ApiJson "PUT" "$api/profile" @{
            firstName = "Tradie"; lastName = "Verified"
            phone = "+6421000001"
            address = "1 Test St, Auckland"
            latitude = -36.8485; longitude = 174.7633
            tradeCategory = "Plumbing"
            serviceRadiusKm = 25
        } $trToken)
    }
    $profileId = Invoke-Psql "SELECT `"Id`" FROM `"TradieProfiles`" WHERE `"UserId`"=(SELECT `"Id`" FROM `"AspNetUsers`" WHERE `"Email`"='$email');"
    if ($profileId) {
        [void](Invoke-Psql "UPDATE `"TradieProfiles`" SET `"IsVerified`"=true, `"IsAvailable`"=true WHERE `"Id`"=$profileId;")
        [void](Invoke-Psql "INSERT INTO `"TradieCredentials`" (`"TradieProfileId`",`"Type`",`"FileKey`",`"OriginalFileName`",`"Status`") SELECT $profileId,'License','seed/tradie-verified-license.pdf','license.pdf','Approved' WHERE NOT EXISTS (SELECT 1 FROM `"TradieCredentials`" WHERE `"TradieProfileId`"=$profileId AND `"Type`"='License' AND `"Status`"='Approved');")
        [void](Invoke-Psql "INSERT INTO `"TradieRates`" (`"TradieProfileId`",`"ServiceId`",`"HourlyRate`") SELECT $profileId, 1, 85.50 WHERE NOT EXISTS (SELECT 1 FROM `"TradieRates`" WHERE `"TradieProfileId`"=$profileId AND `"ServiceId`"=1); UPDATE `"TradieRates`" SET `"HourlyRate`"=85.50 WHERE `"TradieProfileId`"=$profileId AND `"ServiceId`"=1;")
    }
    Write-Host "PASS  $email verified with approved License credential and Service 1 rate (`$85.50)" -ForegroundColor Green

    # 3. unverified@fixo.test
    $email = "unverified@fixo.test"
    if (Test-AccountExists $email) {
        Write-Host "SKIP  $email already exists" -ForegroundColor Yellow
    } else {
        $r = Invoke-ApiJson "POST" "$api/auth/register" @{ firstName = "Unverified"; lastName = "User"; email = $email; password = $pass; role = 0 }
        if ($r.Status -in @(200, 201)) {
            Write-Host "PASS  Created $email (Homeowner, NOT verified — intentional)" -ForegroundColor Green
        } else {
            Write-Err "Failed to create $email (HTTP $($r.Status)): $($r.Body)"
            exit 1
        }
    }

    # 4. staff@fixo.test
    $email = "staff@fixo.test"
    $staffPass = "Staff-dev-only-2026!"  # staff passwords are 12+ characters
    $staffToken = Get-AuthToken $email $staffPass
    if ($staffToken) {
        Write-Host "PASS  $email already exists and active (login succeeded)" -ForegroundColor Green
    } else {
        $adminToken = Get-AuthToken "admin@tradiehunter.nz" "Admin1!TH"
        if (-not $adminToken) {
            Write-Err "Could not get superadmin token — is the stack running? (admin@tradiehunter.nz / Admin1!TH)"
            exit 1
        }
        $r = Invoke-ApiJson "POST" "$api/admin/staff/invite" @{ email = $email; firstName = "Staff"; lastName = "User" } $adminToken
        if ($r.Status -in @(200, 201, 409)) {
            $setToken = ""
            try {
                $mh = Invoke-RestMethod -Uri "$MailhogBase/api/v2/search?kind=to&query=$email" -TimeoutSec 10
                if ($mh.items -and $mh.items.Count -gt 0) {
                    $body = [string]$mh.items[0].Content.Body
                    $parts = $body.Trim() -split '\s+' | Where-Object { $_.Trim().Length -gt 20 }
                    if ($parts) { $setToken = $parts[-1].Trim() }
                }
            } catch {}
            if (-not $setToken) {
                $setToken = Invoke-Psql "SELECT `"RegistrationToken`" FROM `"AspNetUsers`" WHERE `"Email`"='$email';"
            }
            if ($setToken) {
                $sr = Invoke-ApiJson "POST" "$api/admin/staff/set-password" @{ email = $email; token = $setToken; newPassword = $staffPass }
                if ($sr.Status -eq 200) {
                    Write-Host "PASS  Created/activated $email (Staff, password set)" -ForegroundColor Green
                } else {
                    Write-Host "SKIP  $email invited but set-password failed (HTTP $($sr.Status)) — inspect MailHog" -ForegroundColor Yellow
                }
            } else {
                Write-Host "SKIP  $email invited — retrieve token from MailHog/DB to set password manually" -ForegroundColor Yellow
            }
        } else {
            Write-Err "Failed to invite $email (HTTP $($r.Status)): $($r.Body)"
            exit 1
        }
    }
}

function Get-PythonCommand {
    foreach ($cmd in @("python3", "python", "py")) {
        $found = Get-Command $cmd -ErrorAction SilentlyContinue
        if ($found) { return $cmd }
    }
    return $null
}

function Invoke-QaSetup {
    Install-QaCredentials

    if ($Fresh) {
        Ensure-JwtSecret
        Write-Warn "Wiping Docker volumes for a fresh QA deployment..."
        docker compose -f $ComposeFile down -v
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    Invoke-DockerStart ([bool]$Build)

    $apiBase     = if ($env:FIXO_API_URL) { $env:FIXO_API_URL.TrimEnd('/') } else { "http://localhost:5000" }
    $mailhogBase = if ($env:MAILHOG_URL)  { $env:MAILHOG_URL.TrimEnd('/') }  else { "http://localhost:8025" }

    Wait-ForUrl "API" "$apiBase/api/config/locale" 60
    Wait-ForAdminSeed $apiBase
    Wait-ForUrl "MailHog" "$mailhogBase/api/v2/messages" 15

    Write-Info "Seeding QA test accounts..."
    Invoke-SeedTestAccounts $apiBase $mailhogBase

    $py = Get-PythonCommand
    if ($py) {
        $pyArgs = if ($py -eq "py") { @("-3") } else { @() }
        Write-Info "Seeding admin credential queue fixtures..."
        & $py @pyArgs (Join-Path $RepoRoot "scripts\e2e-credentials.py") "--keep"
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        if ($Personas) {
            Write-Info "Provisioning fresh E2E persona fabric..."
            & $py @pyArgs (Join-Path $RepoRoot "scripts\e2e-personas.py")
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }
    } else {
        Write-Warn "Python 3 not found on PATH; skipping e2e-credentials.py --keep (install Python 3 to seed pending credentials)."
    }

    Write-Host ""
    Write-Info "QA stack ready."
    Write-Host "  API / Swagger : $apiBase/swagger"
    Write-Host "  Hangfire      : $apiBase/hangfire (Superadmin)"
    Write-Host "  Web Admin     : http://localhost:3000"
    Write-Host "  MailHog       : $mailhogBase"
    Write-Host ""
    Write-Host "  Accounts:"
    Write-Host "    admin@tradiehunter.nz     / Admin1!TH  (Superadmin)"
    Write-Host "    staff@fixo.test           / Staff-dev-only-2026!  (Staff / Web Admin, plus emailed code)"
    Write-Host "    homeowner-a@fixo.test     / Test1234!  (Homeowner, verified)"
    Write-Host "    unverified@fixo.test      / Test1234!  (Homeowner, OTP gate)"
    Write-Host "    tradie-verified@fixo.test / Test1234!  (Tradie, verified, Plumbing `$85.50/h)"
    Write-Host "    homeowner@tradiehunter.nz / Demo1!TH   (DemoSeed homeowner)"
    Write-Host "    tradie@tradiehunter.nz    / Demo1!TH   (DemoSeed tradie)"
    Write-Host ""
    Write-Host "  Next: .\dev.ps1 android2 | .\dev.ps1 android | .\dev.ps1 web"
}

function Assert-EnvJson {
    if (-not (Test-Path $EnvJson)) {
        if (Test-Path $EnvJsonExample) {
            Write-Warn ".env.json not found — copying from .env.json.example"
            Copy-Item $EnvJsonExample $EnvJson
            Write-Warn "Edit $EnvJson and replace GOOGLE_CLIENT_ID, then re-run."
            exit 1
        }
        Write-Err ".env.json missing and no example file found. Create $EnvJson."
        exit 1
    }
    if (Select-String -Path $EnvJson -Pattern "REPLACE_WITH" -Quiet) {
        Write-Warn ".env.json still contains placeholder values."
        Write-Warn "Google Sign-In will not work until you fill them in."
    }
}

function Get-AndroidDevices {
    $lines = flutter devices 2>$null | Where-Object { $_ -match "(?i)android" }
    $devices = @()
    foreach ($line in $lines) {
        $parts = $line -split '•'
        if ($parts.Count -ge 2) {
            $id = $parts[1].Trim()
            if ($id) { $devices += $id }
        }
    }
    return $devices
}

function Start-Flutter([string]$Target) {
    Assert-EnvJson
    $flutterArgs = @("--dart-define-from-file=$EnvJson")
    switch ($Target) {
        "web" { $flutterArgs += @("-d", "chrome") }
        "android" {
            $devs = Get-AndroidDevices
            if ($devs.Count -ge 1) {
                $flutterArgs += @("-d", $devs[0])
            } else {
                Write-Warn "No Android device found. Start an emulator first."
                $flutterArgs += @("-d", "android")
            }
        }
    }
    Write-Info "Starting Flutter ($Target) with dart-define from .env.json..."
    Push-Location $MobileDir
    try {
        flutter run @flutterArgs
    } finally {
        Pop-Location
    }
}

function Start-FlutterDuo {
    Assert-EnvJson
    $devs = Get-AndroidDevices
    if ($devs.Count -lt 2) {
        Write-Err "Need at least 2 running Android emulators, found $($devs.Count)."
        Write-Err "Start a second emulator with: flutter emulators --launch <emulator_id>"
        exit 1
    }
    $dev1 = $devs[0]; $dev2 = $devs[1]
    Write-Info "Device 1: $dev1"
    Write-Info "Device 2: $dev2"

    Push-Location $MobileDir
    try {
        Write-Info "Building APK (once)..."
        flutter build apk --debug --dart-define-from-file="$EnvJson"
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        Write-Info "Launching on both emulators in separate PowerShell windows..."
        Start-Process powershell -ArgumentList "-NoExit", "-Command", "cd '$MobileDir'; flutter run --no-build --dart-define-from-file='$EnvJson' -d '$dev1'"
        Start-Process powershell -ArgumentList "-NoExit", "-Command", "cd '$MobileDir'; flutter run --no-build --dart-define-from-file='$EnvJson' -d '$dev2'"
    } finally {
        Pop-Location
    }
}

function Start-FlutterAttach {
    if (-not (Test-Path $EnvJson)) {
        Write-Err ".env.json missing. Run .\dev.ps1 android first."
        exit 1
    }
    $devs = Get-AndroidDevices
    if ($devs.Count -ge 2) {
        $targetDev = $devs[1]
        Write-Info "Attaching to 2nd emulator: $targetDev"
    } elseif ($devs.Count -eq 1) {
        $targetDev = $devs[0]
        Write-Warn "Only one Android device found, attaching to: $targetDev"
    } else {
        Write-Err "No Android devices found. Start an emulator first."
        exit 1
    }
    Push-Location $MobileDir
    try {
        Write-Info "Running flutter on $targetDev (no rebuild)..."
        flutter run --no-build --dart-define-from-file="$EnvJson" -d $targetDev
    } finally {
        Pop-Location
    }
}

switch ($Command.ToLowerInvariant()) {
    "stop"           { Invoke-DockerStop }
    "docker"         { Invoke-DockerStart ([bool]$Build) }
    "qa"             { Invoke-QaSetup }
    "android"        { Invoke-DockerStart ([bool]$Build); Start-Flutter "android" }
    "web"            { Invoke-DockerStart ([bool]$Build); Start-Flutter "web" }
    "android2"       { Invoke-DockerStart ([bool]$Build); Start-FlutterDuo }
    "android-attach" { Start-FlutterAttach }
    { $_ -in @("ios", "ios2", "ios2-rebuild") } {
        Write-Err "iOS simulator commands require macOS + Xcode (use ./dev.sh $_ on macOS)."
        exit 1
    }
    default {
        Write-Err "Unknown command: $Command"
        Write-Host "Usage: .\dev.ps1 [qa|docker|stop|android|android2|android-attach|web] [-Fresh] [-Build] [-Personas]"
        exit 1
    }
}
