[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$temporaryRoot = [IO.Path]::GetFullPath((Join-Path $root '.tmp'))
$commonModule = Join-Path $root 'tools\lib\RwpCommon.psm1'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$runId = [Guid]::NewGuid().ToString('N')
$testDirectory = [IO.Path]::GetFullPath((Join-Path $temporaryRoot ('V11Phase4Pure-' + $runId)))
$compilerTemp = Join-Path $testDirectory '.compiler-temp'
$output = Join-Path $testDirectory ('RwpV11Phase4Pure-' + $runId + '.dll')
$sources = @(
    (Join-Path $root 'src\RevitWordImporter\Core\LinkFreshnessPolicies.cs'),
    (Join-Path $root 'src\RevitWordImporter\Core\LinkRefreshPlanner.cs'),
    (Join-Path $root 'tests\v1_1\phase4\pure\Program.cs')
)
$passed = $false
$workspaceCreated = $false
$environmentCaptured = $false
$stage = 'preflight'
$oldTemp = $null
$oldTmp = $null

if (-not (Test-Path -LiteralPath $temporaryRoot)) {
    New-Item -ItemType Directory -Path $temporaryRoot | Out-Null
}

Import-Module -Name $commonModule -Force
Assert-NoReparseAncestors -Path $temporaryRoot -RequiredRoot $root
if ([IO.Path]::GetDirectoryName($testDirectory) -ine $temporaryRoot) {
    throw 'The Phase 4 pure test workspace is not directly under the repository .tmp directory.'
}

Write-Host "Phase 4 pure test workspace: $testDirectory"
try {
    if (Test-Path -LiteralPath $testDirectory) {
        throw 'The unique Phase 4 pure test workspace already exists.'
    }

    New-Item -ItemType Directory -Path $testDirectory | Out-Null
    $workspaceCreated = $true
    Assert-NoReparseAncestors -Path $testDirectory -RequiredRoot $root
    New-Item -ItemType Directory -Path $compilerTemp | Out-Null
    foreach ($required in @($commonModule, $csc) + $sources) {
        if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
            throw "Missing Phase 4 pure test input: $required"
        }
    }

    $oldTemp = [Environment]::GetEnvironmentVariable('TEMP', 'Process')
    $oldTmp = [Environment]::GetEnvironmentVariable('TMP', 'Process')
    $environmentCaptured = $true
    [Environment]::SetEnvironmentVariable('TEMP', $compilerTemp, 'Process')
    [Environment]::SetEnvironmentVariable('TMP', $compilerTemp, 'Process')

    $stage = 'C# compilation'
    & $csc /nologo /target:library /nowin32manifest /langversion:5 ("/out:{0}" -f $output) @sources
    $compilerExitCode = $LASTEXITCODE
    if ($compilerExitCode -ne 0) { throw "Phase 4 pure C# test compilation failed with exit code $compilerExitCode." }

    $stage = 'Phase 4 pure test execution'
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($output))
    $exitCode = [int]$assembly.GetType('Program').GetMethod('Run').Invoke($null, @())
    if ($exitCode -ne 0) { throw "Phase 4 pure C# tests failed with exit code $exitCode." }

    $passed = $true
}
finally {
    if ($environmentCaptured) {
        [Environment]::SetEnvironmentVariable('TEMP', $oldTemp, 'Process')
        [Environment]::SetEnvironmentVariable('TMP', $oldTmp, 'Process')
    }

    if (-not $passed -and $workspaceCreated) {
        Write-Host "Phase 4 pure test failed during $stage; its workspace is retained at $testDirectory"
    }
}

try {
    Assert-NoReparseAncestors -Path $testDirectory -RequiredRoot $root
    $workspace = Get-Item -LiteralPath $testDirectory -Force
    if (-not $workspace.PSIsContainer -or ($workspace.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw 'The Phase 4 pure test workspace changed type or became a reparse point.'
    }

    $entries = @(Get-ChildItem -LiteralPath $testDirectory -Force -Recurse)
    $reparseEntries = @($entries | Where-Object { ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 })
    if ($reparseEntries.Count -gt 0) {
        throw 'The Phase 4 pure test workspace contains a reparse point.'
    }

    Remove-Item -LiteralPath $testDirectory -Recurse -Force
    if (Test-Path -LiteralPath $testDirectory) {
        throw "Phase 4 pure test workspace cleanup did not remove $testDirectory"
    }
}
catch {
    Write-Host "Phase 4 pure test cleanup failed; inspect the retained workspace at $testDirectory"
    throw
}

Write-Host 'Phase 4 pure tests passed; their owned temporary workspace was removed.'
