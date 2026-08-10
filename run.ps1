param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",

    [string]$ProxyUrl = "",

    [switch]$NoKill
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$frontendDir = Join-Path $root "client"
$workerProject = Join-Path $root "src\SparkClipboard.Worker\SparkClipboard.Worker.csproj"
$env:SPARKCLIPBOARD_WORKER_DATA_DIR = Join-Path $root "Data\worker"
$cargoBin = Join-Path $env:USERPROFILE ".cargo\bin"
$env:Path = "$cargoBin;$env:Path"

if ([string]::IsNullOrWhiteSpace($ProxyUrl)) {
    foreach ($port in @(7897, 7890, 7892)) {
        $listener = Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue |
            Select-Object -First 1
        if ($null -ne $listener) {
            $ProxyUrl = "http://127.0.0.1:$port"
            break
        }
    }
}

if (-not [string]::IsNullOrWhiteSpace($ProxyUrl)) {
    $env:HTTP_PROXY = $ProxyUrl
    $env:HTTPS_PROXY = $ProxyUrl
    $env:ALL_PROXY = $ProxyUrl
    Write-Host "Cargo proxy: $ProxyUrl"
}

Push-Location $root
try {
    foreach ($command in @("node", "npm", "dotnet", "cargo", "rustc")) {
        if ($null -eq (Get-Command $command -ErrorAction SilentlyContinue)) {
            throw "Missing required command: $command"
        }
    }

    if (-not (Test-Path (Join-Path $frontendDir "node_modules"))) {
        throw "Frontend dependencies are missing. Run 'npm install' in '$frontendDir' first."
    }

    if (-not $NoKill) {
        Get-Process SparkClipboard.Worker -ErrorAction SilentlyContinue | Stop-Process -Force
    }

    dotnet build $workerProject --configuration $Configuration

    Push-Location $frontendDir
    try {
        npm run tauri dev
    }
    finally {
        Pop-Location
    }
}
finally {
    Pop-Location
}
