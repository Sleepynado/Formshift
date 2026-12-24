$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
dotnet build .\plugin\Formshift.csproj -c Release --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$pluginOut = Join-Path $PSScriptRoot "plugin\bin\Release"
foreach ($needed in @("Formshift.dll", "Formshift.json")) {
    $path = Join-Path $pluginOut $needed
    if (-not (Test-Path $path)) {
        Write-Error "Missing plugin file: $path"
        exit 1
    }
}

$publishDir = Join-Path $PSScriptRoot "plugins\Formshift"
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null
Copy-Item (Join-Path $pluginOut "Formshift\latest.zip") (Join-Path $publishDir "latest.zip") -Force

Write-Host ""
Write-Host "Dalamud plugin package:"
Write-Host (Resolve-Path (Join-Path $publishDir "latest.zip"))
Write-Host "Dalamud dev plugin folder:"
Write-Host (Resolve-Path $pluginOut)
