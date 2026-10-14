param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$EvidencePath,
    [switch]$BuildOnly
)

$ErrorActionPreference = 'Stop'
$taskRepoRoot = Split-Path -Parent $PSScriptRoot
$taskRuntimeProject = Join-Path $taskRepoRoot 'tests\PLATE.Pipeline.Runtime\PLATE.Pipeline.Runtime.csproj'
$taskTestsProject = Join-Path $taskRepoRoot 'tests\PLATE.Tests\PLATE.Tests.csproj'
$taskDotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { $taskDotnet = 'dotnet' }

& $taskDotnet build $taskRuntimeProject -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { throw 'Pipeline runtime module build failed.' }

$taskOutput = Join-Path $taskRepoRoot "tests\PLATE.Pipeline.Runtime\bin\$Configuration\PLATE.Pipeline.Runtime.dll"
Write-Host "Built: $taskOutput"
Write-Host 'No game installation or game files were modified.'
if ($BuildOnly) { return }

if ([string]::IsNullOrWhiteSpace($EvidencePath)) {
    Write-Host 'NOT RUN: pipeline checks require a JSON report captured inside EFT/Unity.'
    Write-Host 'Use -EvidencePath <report.json> after the game-side test run; -BuildOnly only verifies compilation.'
    exit 2
}

$taskEvidence = (Resolve-Path -LiteralPath $EvidencePath).Path
$taskOldEvidence = $env:PLATE_PIPELINE_REPORT
try {
    $env:PLATE_PIPELINE_REPORT = $taskEvidence
    & $taskDotnet test $taskTestsProject -c $Configuration --nologo `
        --filter 'FullyQualifiedName~PLATE.Tests.PipelineEvidenceTests' `
        --logger 'trx;LogFileName=pipeline-evidence.trx' `
        --results-directory (Join-Path $taskRepoRoot 'tests\PLATE.Tests\bin\pipeline-results')
    if ($LASTEXITCODE -ne 0) { throw 'Actual Unity pipeline evidence violated a contract or was incomplete.' }
}
finally { $env:PLATE_PIPELINE_REPORT = $taskOldEvidence }
