param([switch]$ApplyMigrations)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

Write-Host 'GeoCapture backend preparation v2 - no template generation'

$geoBackendRoot = Split-Path $PSScriptRoot -Parent
$geoApi = Join-Path $geoBackendRoot 'GeoCapture.Api/GeoCapture.Api.csproj'
$geoTests = Join-Path $geoBackendRoot 'GeoCapture.Api.Tests/GeoCapture.Api.Tests.csproj'
$geoSnapshots = Join-Path $geoBackendRoot 'GeoCapture.Api/Data/Migrations/AppDbContextModelSnapshot.cs'

if (!(Test-Path $geoApi) -or !(Test-Path $geoTests)) {
    throw 'Place this script in geo_capture_backend/tools. API or test project not found.'
}

if (!(Test-Path $geoSnapshots)) {
    throw 'The existing migration snapshot is missing. Restore your existing Data/Migrations folder.'
}

function Invoke-GeoDotnet {
    param([string[]]$Arguments)

    & dotnet @Arguments

    if ($LASTEXITCODE -ne 0) {
        throw ('Failed: dotnet ' + ($Arguments -join ' ') + '. Later steps were not run.')
    }
}

Push-Location $geoBackendRoot

try {
    Invoke-GeoDotnet -Arguments @(
        'add', $geoApi, 'package', 'ClosedXML', '--version', '0.105.1'
    )

    foreach ($geoPackage in @(
        'Microsoft.AspNetCore.Identity.EntityFrameworkCore',
        'Microsoft.AspNetCore.DataProtection.EntityFrameworkCore',
        'Microsoft.EntityFrameworkCore.Design'
    )) {
        Invoke-GeoDotnet -Arguments @(
            'add', $geoApi, 'package', $geoPackage, '--version', '10.0.15'
        )
    }

    foreach ($geoPackage in @(
        'Microsoft.AspNetCore.Mvc.Testing',
        'Microsoft.EntityFrameworkCore.Sqlite'
    )) {
        Invoke-GeoDotnet -Arguments @(
            'add', $geoTests, 'package', $geoPackage, '--version', '10.0.15'
        )
    }

    $geoConfigManifest = Join-Path $geoBackendRoot '.config/dotnet-tools.json'
    $geoRootManifest = Join-Path $geoBackendRoot 'dotnet-tools.json'

    if (!(Test-Path $geoConfigManifest) -and !(Test-Path $geoRootManifest)) {
        $geoConfigFolder = Split-Path $geoConfigManifest -Parent
        New-Item -ItemType Directory -Force -Path $geoConfigFolder | Out-Null

        $geoStream = [IO.File]::Open(
            $geoConfigManifest,
            [IO.FileMode]::CreateNew,
            [IO.FileAccess]::Write
        )

        try {
            $geoBytes = [Text.Encoding]::UTF8.GetBytes(
                '{"version":1,"isRoot":true,"tools":{}}'
            )
            $geoStream.Write($geoBytes, 0, $geoBytes.Length)
        } finally {
            $geoStream.Dispose()
        }
    }

    $geoManifest = if (Test-Path $geoConfigManifest) {
        $geoConfigManifest
    } else {
        $geoRootManifest
    }

    $geoTools = Get-Content -Raw $geoManifest | ConvertFrom-Json

    if ($null -eq $geoTools -or !$geoTools.PSObject.Properties['tools']) {
        throw ('Invalid tool manifest: ' + $geoManifest)
    }

    Write-Host ('Using tool manifest: ' + $geoManifest)

    if ($geoTools.tools.PSObject.Properties['dotnet-ef']) {
        Invoke-GeoDotnet -Arguments @(
            'tool', 'update', 'dotnet-ef',
            '--local', '--tool-manifest', $geoManifest,
            '--version', '10.0.15'
        )
    } else {
        Invoke-GeoDotnet -Arguments @(
            'tool', 'install', 'dotnet-ef',
            '--local', '--tool-manifest', $geoManifest,
            '--version', '10.0.15'
        )
    }

    Invoke-GeoDotnet -Arguments @('test', $geoTests)

    $geoMigrations = Join-Path $geoBackendRoot 'GeoCapture.Api/Data/Migrations'

    if (!(Get-ChildItem $geoMigrations -Filter '*_PersistDataProtectionKeys.cs')) {
        Invoke-GeoDotnet -Arguments @(
            'ef', 'migrations', 'add', 'PersistDataProtectionKeys',
            '--project', $geoApi,
            '--context', 'AppDbContext',
            '--output-dir', 'Data/Migrations'
        )
    }

    Invoke-GeoDotnet -Arguments @(
        'ef', 'migrations', 'has-pending-model-changes',
        '--project', $geoApi,
        '--context', 'AppDbContext'
    )

    if ($ApplyMigrations) {
        Invoke-GeoDotnet -Arguments @(
            'run', '--project', $geoApi,
            '--no-launch-profile', '--', 'migrate-all'
        )
    }

    Write-Host 'SUCCESS: Backend prepared.'
} finally {
    Pop-Location
}