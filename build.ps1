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

Write-Host ""
Write-Host "Dalamud dev plugin folder:"
Write-Host (Resolve-Path $pluginOut)
