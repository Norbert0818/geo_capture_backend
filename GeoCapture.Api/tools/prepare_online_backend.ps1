param([switch]$ApplyMigrations)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Write-Host 'GeoCapture backend preparation started...'
$geoBackendRoot = Split-Path $PSScriptRoot -Parent
$geoApi = Join-Path $geoBackendRoot 'GeoCapture.Api/GeoCapture.Api.csproj'
$geoTests = Join-Path $geoBackendRoot 'GeoCapture.Api.Tests/GeoCapture.Api.Tests.csproj'
$geoSnapshots = Join-Path $geoBackendRoot 'GeoCapture.Api/Data/Migrations/AppDbContextModelSnapshot.cs'
if (!(Test-Path $geoApi) -or !(Test-Path $geoTests)) { throw 'Place this script in the backend tools folder, next to GeoCapture.Api and GeoCapture.Api.Tests.' }
if (!(Test-Path $geoSnapshots)) { throw 'The existing AppDbContext migration snapshot is missing. Restore your existing Data/Migrations folder before continuing.' }
function Invoke-GeoDotnet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw 'A dotnet step failed. Later steps were not run.' }
}
Push-Location $geoBackendRoot
try {
    Invoke-GeoDotnet -Arguments @('add', $geoApi, 'package', 'ClosedXML', '--version', '0.105.1')
    foreach ($geoPackage in @('Microsoft.AspNetCore.Identity.EntityFrameworkCore', 'Microsoft.AspNetCore.DataProtection.EntityFrameworkCore', 'Microsoft.EntityFrameworkCore.Design')) {
        Invoke-GeoDotnet -Arguments @('add', $geoApi, 'package', $geoPackage, '--version', '10.0.15')
    }
    foreach ($geoPackage in @('Microsoft.AspNetCore.Mvc.Testing', 'Microsoft.EntityFrameworkCore.Sqlite')) {
        Invoke-GeoDotnet -Arguments @('add', $geoTests, 'package', $geoPackage, '--version', '10.0.15')
    }
    $geoConfigManifest = Join-Path $geoBackendRoot '.config/dotnet-tools.json'
    $geoRootManifest = Join-Path $geoBackendRoot 'dotnet-tools.json'
    if (!(Test-Path $geoConfigManifest) -and !(Test-Path $geoRootManifest)) {
        Invoke-GeoDotnet -Arguments @('new', 'tool-manifest')
    }
    $geoManifest = if (Test-Path $geoConfigManifest) { $geoConfigManifest } else { $geoRootManifest }
    if (!(Test-Path $geoManifest)) { throw 'The dotnet tool manifest was not created.' }
    $geoTools = Get-Content -Raw $geoManifest | ConvertFrom-Json
    if ($geoTools.tools.PSObject.Properties['dotnet-ef']) {
        Invoke-GeoDotnet -Arguments @('tool', 'update', 'dotnet-ef', '--local', '--tool-manifest', $geoManifest, '--version', '10.0.15')
    } else {
        Invoke-GeoDotnet -Arguments @('tool', 'install', 'dotnet-ef', '--local', '--tool-manifest', $geoManifest, '--version', '10.0.15')
    }
    Invoke-GeoDotnet -Arguments @('test', $geoTests)
    $geoMigrations = Join-Path $geoBackendRoot 'GeoCapture.Api/Data/Migrations'
    if (!(Get-ChildItem $geoMigrations -Filter '*_PersistDataProtectionKeys.cs')) {
        Invoke-GeoDotnet -Arguments @('ef', 'migrations', 'add', 'PersistDataProtectionKeys', '--project', $geoApi, '--context', 'AppDbContext', '--output-dir', 'Data/Migrations')
    }
    Invoke-GeoDotnet -Arguments @('ef', 'migrations', 'has-pending-model-changes', '--project', $geoApi, '--context', 'AppDbContext')
    if ($ApplyMigrations) { Invoke-GeoDotnet -Arguments @('run', '--project', $geoApi, '--no-launch-profile', '--', 'migrate-all') }
    Write-Host 'Backend prepared. Commit the project changes, tool manifest and generated Data/Migrations files.'
} finally { Pop-Location }