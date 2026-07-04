#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Runs the test suite with coverage collection and enforces a minimum line-coverage gate.
.DESCRIPTION
    Collects coverage via the "XPlat Code Coverage" collector using coverlet.runsettings
    (which excludes bootstrapping and the untestable SSH.NET boundary), parses the
    cobertura report, prints line/branch coverage, and exits non-zero if line coverage is
    below the threshold. This is the v1.2 coverage gate (TEST-09).
.PARAMETER Threshold
    Minimum line-coverage percentage required to pass. Default: 85.
.EXAMPLE
    pwsh scripts/coverage.ps1
    pwsh scripts/coverage.ps1 -Threshold 90
#>
param([double]$Threshold = 85.0)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$results = Join-Path $repo 'tests/NasFanController.Tests/TestResults'

Push-Location $repo
try {
    if (Test-Path $results) { Remove-Item -Recurse -Force $results }

    dotnet test --settings coverlet.runsettings --collect:"XPlat Code Coverage"
    if ($LASTEXITCODE -ne 0) {
        Write-Host 'Coverage gate FAILED: tests did not pass.' -ForegroundColor Red
        exit 1
    }

    $cob = Get-ChildItem -Path $results -Recurse -Filter 'coverage.cobertura.xml' |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $cob) {
        Write-Host 'Coverage gate FAILED: no cobertura report was produced.' -ForegroundColor Red
        exit 1
    }

    [xml]$xml = Get-Content $cob.FullName
    $inv = [Globalization.CultureInfo]::InvariantCulture
    $lineRate   = [double]::Parse($xml.coverage.'line-rate', $inv) * 100.0
    $branchRate = [double]::Parse($xml.coverage.'branch-rate', $inv) * 100.0

    Write-Host ('Line coverage:   {0:N1}%' -f $lineRate)
    Write-Host ('Branch coverage: {0:N1}%' -f $branchRate)

    if ($lineRate -lt $Threshold) {
        Write-Host ('Coverage gate FAILED: line coverage {0:N1}% is below the {1:N1}% threshold.' -f $lineRate, $Threshold) -ForegroundColor Red
        exit 1
    }

    Write-Host ('Coverage gate PASSED (line coverage {0:N1}% >= {1:N1}%).' -f $lineRate, $Threshold) -ForegroundColor Green
    exit 0
}
finally {
    Pop-Location
}
