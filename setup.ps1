
param(
    [ValidateSet(
        "build", "start", "stop", "restart",
        "status", "logs", "check", "db",
        "openai", "test", "debug", "all"
    )]
    [string]$Action = "check",

    [string]$Service = "",

    [string]$GatewayUrl = "http://localhost:8080",

    [string]$OpenAIPingUrl = "",

    [switch]$AllowPaidApiCall
)

$ErrorActionPreference = "Stop"
$Root = $PSScriptRoot
Set-Location $Root

function Write-Step($message) {
    Write-Host "`n==> $message" -ForegroundColor Cyan
}

function Resolve-Docker {
    Write-Step "Locating Docker Desktop CLI"

    $command = Get-Command docker.exe -ErrorAction SilentlyContinue

    if ($command) {
        return $command.Source
    }

    $candidates = @(
        "$env:ProgramFiles\Docker\Docker\resources\bin\docker.exe",
        "$env:LOCALAPPDATA\Programs\Docker\Docker\resources\bin\docker.exe"
    )

    foreach ($candidate in $candidates) {
        if (Test-Path $candidate -PathType Leaf) {
            Write-Host "Found Docker: $candidate" -ForegroundColor Green

            # Make Docker available to this PowerShell process.
            $dockerDir = Split-Path $candidate
            $env:Path = "$dockerDir;$env:Path"

            return $candidate
        }
    }

    throw @"
Docker CLI could not be found.

Verify that Docker Desktop is installed and running.

Expected installation directory:
C:\Program Files\Docker\Docker\resources\bin

If Docker is installed elsewhere, add its CLI directory to PATH.
"@
}

function Invoke-Docker {
    & $script:DockerExe @args

    if ($LASTEXITCODE -ne 0) {
        throw "Docker command failed with exit code $LASTEXITCODE."
    }
}

function Invoke-Compose {
    & $script:DockerExe compose @args

    if ($LASTEXITCODE -ne 0) {
        throw "Docker Compose failed with exit code $LASTEXITCODE."
    }
}

function Check-Docker {
    Write-Step "Checking Docker Engine"

    & $script:DockerExe info --format '{{.ServerVersion}}'

    if ($LASTEXITCODE -ne 0) {
        throw "Docker Desktop is installed but the Docker Engine is unavailable."
    }

    Write-Host "Docker Engine available." -ForegroundColor Green

    Write-Step "Validating Docker Compose"

    Invoke-Compose config --quiet

    Write-Host "Compose configuration valid." -ForegroundColor Green
}

function Build-Services {
    Write-Step "Building Docker services"

    if ($Service) {
        Invoke-Compose build $Service
    }
    else {
        Invoke-Compose build
    }
}

function Start-Services {
    Write-Step "Starting Docker services"

    if ($Service) {
        Invoke-Compose up -d --build $Service
    }
    else {
        Invoke-Compose up -d --build
    }

    Invoke-Compose ps
}

function Stop-Services {
    Write-Step "Stopping Docker services"

    if ($Service) {
        Invoke-Compose stop $Service
    }
    else {
        Invoke-Compose down
    }
}

function Show-Status {
    Write-Step "Container status"

    Invoke-Compose ps
}

function Invoke-Query($sql) {
    # Windows PowerShell 5.1 breaks quoted native arguments. Send the SQL on stdin.
    # Keep double quotes out of the sh command for the same reason.
    $sql | & $script:DockerExe compose exec -T postgres `
        sh -c 'PGPASSWORD=$POSTGRES_PASSWORD psql -h 127.0.0.1 -U $POSTGRES_USER -d $POSTGRES_DB -v ON_ERROR_STOP=1 -At'

    if ($LASTEXITCODE -ne 0) {
        throw "Database query failed with exit code $LASTEXITCODE."
    }
}

function Check-Database {
    Write-Step "Checking PostgreSQL readiness"

    Invoke-Compose exec -T postgres `
        sh -c 'pg_isready -U "$POSTGRES_USER" -d "$POSTGRES_DB"'

    Write-Step "Checking database queries"

    Invoke-Query "SELECT current_database(), current_user;"

    Write-Step "Checking pgvector"

    $result = Invoke-Query "SELECT extversion FROM pg_extension WHERE extname = 'vector';"

    if ($result) {
        Write-Host "pgvector version: $($result -join ', ')" -ForegroundColor Green
    }
    else {
        Write-Host "WARNING: pgvector is not enabled. No current feature uses it." -ForegroundColor Yellow
    }
}

function Test-Endpoint($url) {
    try {
        $response = Invoke-WebRequest `
            -Uri $url `
            -UseBasicParsing `
            -TimeoutSec 10

        Write-Host "PASS: $url (HTTP $($response.StatusCode))" -ForegroundColor Green
        return $true
    }
    catch {
        Write-Host "FAIL: $url" -ForegroundColor Red
        return $false
    }
}

function Check-Services {
    Write-Step "Checking API Gateway"

    if (-not (Test-Endpoint "$GatewayUrl/health")) {
        throw "API Gateway health check failed."
    }

    Write-Step "Checking internal container status"

    $services = @(
        "business-service",
        "agent-service",
        "database-service",
        "external-gateway"
    )

    foreach ($name in $services) {
        $containerId = & $script:DockerExe compose ps -q $name

        if ($LASTEXITCODE -ne 0 -or -not $containerId) {
            throw "$name container was not found."
        }

        $state = & $script:DockerExe inspect `
            --format '{{.State.Status}} {{if .State.Health}}{{.State.Health.Status}}{{end}}' `
            $containerId

        if ($LASTEXITCODE -ne 0) {
            throw "Could not inspect $name."
        }

        Write-Host "$name : $state"

        if ($state -notmatch '^running(\s|$)' -or
            $state -match 'unhealthy') {
            throw "$name is not healthy/running."
        }
    }

    Write-Host "Container checks completed." -ForegroundColor Green
    Write-Host "Note: Containers without Docker health checks were only checked for running state." -ForegroundColor Yellow
}

function Check-OpenAI {
    Write-Step "Checking OpenAI through External Gateway"

    if (-not $AllowPaidApiCall) {
        throw "Use -AllowPaidApiCall to authorize a real provider request."
    }

    if (-not $OpenAIPingUrl) {
        throw "Specify the authenticated diagnostic URL with -OpenAIPingUrl."
    }

    # The endpoint must be secured and reachable only through
    # an approved local diagnostic route.
    # Adapt the payload to the actual service contract.
    $body = @{
        prompt = "Reply with OK only."
        maxOutputTokens = 8
    } | ConvertTo-Json

    $response = Invoke-RestMethod `
        -Uri $OpenAIPingUrl `
        -Method Post `
        -ContentType "application/json" `
        -Body $body `
        -TimeoutSec 45

    # The diagnostic endpoint should report actual provider success.
    if ($response.providerConnected -ne $true) {
        throw "The diagnostic endpoint did not confirm OpenAI connectivity."
    }

    Write-Host "OpenAI provider connectivity verified." -ForegroundColor Green
}

function Run-Tests {
    Write-Step "Running .NET tests"

    $solution = Get-ChildItem $Root -File |
        Where-Object { $_.Extension -in @(".slnx", ".sln") } |
        Select-Object -First 1

    if (-not $solution) {
        throw "No .NET solution file found in repository root."
    }

    & dotnet test $solution.FullName

    if ($LASTEXITCODE -ne 0) {
        throw ".NET tests failed."
    }
}

function Show-Diagnostics {
    Write-Step "Docker diagnostics"

    Invoke-Compose ps
    Invoke-Compose logs --tail 100
}

try {
    $script:DockerExe = Resolve-Docker

    Write-Host "Using: $script:DockerExe" -ForegroundColor DarkGray

    Check-Docker

    switch ($Action) {
        "build"   { Build-Services }
        "start"   { Start-Services }
        "stop"    { Stop-Services }
        "restart" {
            if ($Service) {
                Invoke-Compose restart $Service
            }
            else {
                Invoke-Compose restart
            }
        }
        "status"  { Show-Status }
        "logs" {
            if ($Service) {
                Invoke-Compose logs -f $Service
            }
            else {
                Invoke-Compose logs -f
            }
        }
        "db"     { Check-Database }
        "check"  {
            Show-Status
            Check-Database
            Check-Services
        }
        "openai" { Check-OpenAI }
        "test"   { Run-Tests }
        "debug"  { Show-Diagnostics }
        "all" {
            Build-Services
            Start-Services
            Check-Database
            Check-Services
            Run-Tests
        }
    }

    Write-Host "`nOperation completed successfully." -ForegroundColor Green
}
catch {
    Write-Host "`nFAILED: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
