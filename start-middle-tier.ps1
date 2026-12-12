<#
.SYNOPSIS
Starts or stops the CoupleTravel middle tier (four .NET services and PostgreSQL) with Docker Compose.

.DESCRIPTION
Uses setup.ps1 for all Docker work. Creates missing local files from the examples.
Waits until the Gateway health route answers. The Gateway listens on port 8080.

.EXAMPLE
.\start-middle-tier.ps1

.EXAMPLE
.\start-middle-tier.ps1 -Stop
#>
param(
    [string]$GatewayUrl = "http://localhost:8080",

    [ValidateRange(10, 1800)]
    [int]$TimeoutSeconds = 180,

    [switch]$Stop
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

$setup = Join-Path $PSScriptRoot "setup.ps1"

function Write-Step($message) {
    Write-Host "`n==> $message" -ForegroundColor Cyan
}

function Copy-IfMissing($target, $example, $notice) {
    if (Test-Path $target -PathType Leaf) {
        return
    }

    if (-not (Test-Path $example -PathType Leaf)) {
        throw "Missing file: $target. The example file $example is also missing."
    }

    Copy-Item $example $target
    Write-Host $notice -ForegroundColor Yellow
}

function Test-Health($url) {
    try {
        $response = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 5
        return $response.StatusCode -eq 200
    }
    catch {
        return $false
    }
}

try {
    if (-not (Test-Path $setup -PathType Leaf)) {
        throw "setup.ps1 was not found next to this script."
    }

    if ($Stop) {
        Write-Step "Stopping the middle tier (the PostgreSQL volume stays)"
        & $setup -Action stop
        if ($LASTEXITCODE -ne 0) {
            throw "setup.ps1 failed to stop the services."
        }
        exit 0
    }

    Write-Step "Checking local files"
    # Never print these files. The .env file holds the database password.
    Copy-IfMissing ".env" ".env.example" `
        "Created .env from .env.example. Change POSTGRES_PASSWORD before you share this machine."
    Copy-IfMissing "config/appsettings.ExternalGateway.local.json" `
        "config/appsettings.ExternalGateway.example.json" `
        "Created the local External Gateway file from the example. It uses Mode=Mock (no paid API calls)."

    Write-Step "Starting Docker Compose (the first build can take several minutes)"
    & $setup -Action start
    if ($LASTEXITCODE -ne 0) {
        throw "setup.ps1 failed to start the services."
    }

    Write-Step "Waiting for $GatewayUrl/health (up to $TimeoutSeconds seconds)"
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $healthy = $false
    while ((Get-Date) -lt $deadline) {
        if (Test-Health "$GatewayUrl/health") {
            $healthy = $true
            break
        }
        Start-Sleep -Seconds 2
    }

    if (-not $healthy) {
        Write-Host "The Gateway did not become healthy in time. Container state and recent logs:" -ForegroundColor Red
        if (Get-Command docker -ErrorAction SilentlyContinue) {
            docker compose ps
            docker compose logs --tail 50
        }
        throw "Gateway health check timed out after $TimeoutSeconds seconds."
    }

    Write-Host "`nMiddle tier is running." -ForegroundColor Green
    Write-Host "  Gateway:    $GatewayUrl"
    Write-Host "  Full check: .\setup.ps1 -Action check"
    Write-Host "  Stop:       .\start-middle-tier.ps1 -Stop"
}
catch {
    Write-Host "`nFAILED: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
