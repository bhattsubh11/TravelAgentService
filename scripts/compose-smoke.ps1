$ErrorActionPreference = 'Stop'
# Run after docker compose up --build -d. Uses only the public Gateway.
$base = 'http://localhost:8080'
$body = @{ country='ID'; destination='Bali'; budget=2500; currency='USD'; durationDays=7; preferences=@('beaches','quiet') } | ConvertTo-Json
$job = Invoke-RestMethod "$base/api/v1/research/jobs" -Method Post -ContentType 'application/json' -Body $body
$deadline = (Get-Date).AddSeconds(60)
do {
    Start-Sleep -Milliseconds 250
    $status = Invoke-RestMethod "$base$($job.statusUrl)"
} while ($status.status -notin @('Completed','Failed','Cancelled') -and (Get-Date) -lt $deadline)
if ($status.status -ne 'Completed') { throw "Research did not complete: $($status.status)" }
$result = Invoke-RestMethod "$base$($job.resultsUrl)"
if ($result.destinations.Count -ne 4 -or !$result.isMock) { throw 'Unexpected mock results' }
# The gatekeeper blocks a link in free text.
$bad = @{ country='ID'; destination='see www.example.com'; budget=2500; currency='USD'; durationDays=7; preferences=@('quiet') } | ConvertTo-Json
$rejected = Invoke-RestMethod "$base/api/v1/research/jobs" -Method Post -ContentType 'application/json' -Body $bad
$deadline = (Get-Date).AddSeconds(60)
do {
    Start-Sleep -Milliseconds 250
    $status = Invoke-RestMethod "$base$($rejected.statusUrl)"
} while ($status.status -notin @('Completed','Failed','Cancelled') -and (Get-Date) -lt $deadline)
if ($status.status -ne 'Failed' -or $status.errorCode -ne 'request_rejected') { throw "Gatekeeper did not reject: $($status.status) $($status.errorCode)" }
# A collection run stores items. A live search uses the Tavily plan and a live model costs money, so skip the run then.
$providers = Get-Content (Join-Path $PSScriptRoot '..\config\appsettings.ExternalGateway.local.json') -Raw | ConvertFrom-Json
if ($providers.OpenAI.Mode -ne 'OpenAI' -and @($result.destinations.evidence | Where-Object { -not $_.isMock }).Count -eq 0) {
    $run = docker compose exec -T agent-service curl --fail --silent -H 'Content-Type: application/json' -d '{}' http://localhost:8080/internal/v1/collection/runs | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $run.status -ne 'Succeeded' -or $run.searches -lt 55) { throw "Collection run failed: $($run.status) $($run.errorCode)" }
    Write-Output "Collection run: $($run.searches) searches, $($run.itemsAdded) new items, $($run.notesAdded) notes."
} else { Write-Warning 'A provider is live. The collection run was not started.' }
docker compose exec -T gateway curl --fail --silent http://agent-service:8080/health
if ($LASTEXITCODE -ne 0) { throw 'Agent DNS/health failed' }
# Execute DNS and health requests inside the existing container; no internal host ports are needed.
docker compose exec -T gateway curl --fail --silent http://business-service:8080/health
if ($LASTEXITCODE -ne 0) { throw 'Business DNS/health failed' }
docker compose exec -T business-service curl --fail --silent http://database-service:8080/health
if ($LASTEXITCODE -ne 0) { throw 'Database DNS/health failed' }
docker compose exec -T agent-service curl --fail --silent http://external-gateway:8080/health
if ($LASTEXITCODE -ne 0) { throw 'External Gateway DNS/health failed' }
Write-Output 'PASS: Docker service discovery and mock end-to-end research.'

