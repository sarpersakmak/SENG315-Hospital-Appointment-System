<#
.SYNOPSIS
  One-click preparation of the LIVE demo on a local machine.

  Opens everything the demo needs, each in its own window:
    1. API server log        (dotnet run - shows [Redis PUB] / [Redis SUB] lines)
    2. Frontend web server   (http://localhost:5500)
    3. Redis listener        (redis-cli PSUBSCRIBE "appointments:*")
    4. Database console      (psql - paste queries from scripts/demo-queries.sql)
    5. Browser tabs          (UI + WSDL)

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\demo-start.ps1 -Reset
    -Reset      empties patients/appointments/notifications so IDs start at 1 (doctors and slots stay)
    -NoBrowser  do not open browser tabs
#>
param(
    [switch]$Reset,
    [switch]$NoBrowser
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root

function Test-Url([string]$url) {
    try { return (Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 3).StatusCode -eq 200 } catch { return $false }
}

function Open-Window([string]$title, [string]$command) {
    $script = "`$Host.UI.RawUI.WindowTitle = '$title'; Set-Location -LiteralPath '$root'; $command"
    Start-Process -FilePath 'powershell.exe' -ArgumentList @('-NoExit', '-NoProfile', '-Command', $script) | Out-Null
}

Write-Host '[1/5] Starting PostgreSQL + Redis (docker compose)...' -ForegroundColor Cyan
# via cmd: docker reports progress on stderr, which Windows PowerShell 5.1 would treat as an error
cmd /c "docker compose up -d postgres redis >nul 2>nul"
if ($LASTEXITCODE -ne 0) { throw 'docker compose failed - is Docker Desktop running?' }
foreach ($container in 'hospital-postgres', 'hospital-redis') {
    for ($i = 0; $i -lt 40; $i++) {
        if ((docker inspect -f '{{.State.Health.Status}}' $container) -eq 'healthy') { break }
        Start-Sleep -Seconds 1
    }
    Write-Host "      $container is healthy"
}

Write-Host '[2/5] SOAP API on http://localhost:5000 ...' -ForegroundColor Cyan
if (Test-Url 'http://localhost:5000/health') {
    Write-Host '      already running (its log is in the window/terminal where you started it)'
} else {
    Open-Window 'DEMO 1 - API server log' 'dotnet run --project src/Hospital.Api --launch-profile http'
    for ($i = 0; $i -lt 120 -and -not (Test-Url 'http://localhost:5000/health'); $i++) { Start-Sleep -Seconds 1 }
    if (-not (Test-Url 'http://localhost:5000/health')) { throw 'The API did not start - check the "DEMO 1 - API server log" window.' }
    Write-Host '      started'
}

if ($Reset) {
    Write-Host '      resetting demo data (IDs restart at 1)...'
    Get-Content -LiteralPath "$root\scripts\reset-demo-data.sql" | docker exec -i hospital-postgres psql -U hospital -d hospitaldb -q -t
}

Write-Host '[3/5] Frontend on http://localhost:5500 ...' -ForegroundColor Cyan
if (Test-Url 'http://localhost:5500/') {
    Write-Host '      already running'
} else {
    Open-Window 'DEMO 2 - Frontend web server' 'python scripts/serve_frontend.py 5500'
    for ($i = 0; $i -lt 20 -and -not (Test-Url 'http://localhost:5500/'); $i++) { Start-Sleep -Milliseconds 500 }
}

Write-Host '[4/5] Redis listener and database console...' -ForegroundColor Cyan
Open-Window 'DEMO 3 - Redis PSUBSCRIBE appointments:*' "Write-Host 'Listening on appointments:* (book or cancel in the UI)' -ForegroundColor Green; docker exec -it hospital-redis redis-cli PSUBSCRIBE 'appointments:*'"
Open-Window 'DEMO 4 - PostgreSQL (psql)' "Write-Host 'Paste queries from scripts\demo-queries.sql  (exit with \q)' -ForegroundColor Green; docker exec -it hospital-postgres psql -U hospital -d hospitaldb"

if (-not $NoBrowser) {
    Write-Host '[5/5] Opening the UI and the WSDL in the browser...' -ForegroundColor Cyan
    Start-Process 'http://localhost:5500/'
    Start-Process 'http://localhost:5000/HospitalService.svc?wsdl'
}

Write-Host ''
Write-Host 'Demo is ready:' -ForegroundColor Green
Write-Host '  UI    http://localhost:5500'
Write-Host '  WSDL  http://localhost:5000/HospitalService.svc?singleWsdl   (import this into SoapUI)'
Write-Host '  SQL   scripts\demo-queries.sql      Guide: docs\DEMO_GUIDE.md'
