[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'lib\RwpCommon.psm1') -Force
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$runId = [Guid]::NewGuid().ToString('N')
$testDirectory = Join-Path $root ('.tmp\V11Phase1Pure-' + $runId)
New-Item -ItemType Directory -Path $testDirectory -Force | Out-Null
$compilerTemp = Join-Path $testDirectory '.compiler-temp'
New-Item -ItemType Directory -Path $compilerTemp -Force | Out-Null
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$env:TEMP = $compilerTemp
$env:TMP = $compilerTemp
$output = Join-Path $testDirectory ('RwpV11Phase1Pure-' + $runId + '.dll')
$sources = @(
    (Join-Path $root 'src\RevitWordImporter\Core\LinkModelPolicies.cs'),
    (Join-Path $root 'src\RevitWordImporter\Docx\StableDocxSnapshotService.cs'),
    (Join-Path $root 'src\RevitWordImporter\Docx\StableDocxSnapshotService.QaHooks.cs'),
    (Join-Path $root 'tests\v1_1\phase1\pure\Program.cs')
)

try {
    # The pure harness exercises the QA-only callback in the companion file.
    # Compile it with the same explicit QA hook used by the Phase 1 QA profile;
    # otherwise the companion's partial implementation is absent and this test would fail to compile
    # (or stop exercising the changing-source case).
    & $csc /nologo /target:library /nowin32manifest /langversion:5 /define:RWP_QA_TEST_HOOKS ("/out:{0}" -f $output) @sources
    if ($LASTEXITCODE -ne 0) {
        throw "Pure C# test compilation failed with exit code $LASTEXITCODE."
    }

    $assembly = [System.Reflection.Assembly]::Load([IO.File]::ReadAllBytes($output))
    $exitCode = [int]$assembly.GetType('Program').GetMethod('Run').Invoke($null, @())
    if ($exitCode -ne 0) {
        throw "Pure C# tests failed with exit code $exitCode."
    }
} finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
}

# The compiler and pure fixture both run below this unique workspace.
Assert-NoReparseAncestors -Path $testDirectory -RequiredRoot $root
if (Get-ChildItem -LiteralPath $testDirectory -Force -Recurse -Attributes ReparsePoint) {
    throw 'The Phase 1 pure test workspace contains a reparse point.'
}
Remove-Item -LiteralPath $testDirectory -Recurse -Force
if (Test-Path -LiteralPath $testDirectory) { throw 'The owned Phase 1 workspace was not removed.' }
Write-Host 'Phase 1 pure tests passed; their owned temporary workspace was removed.'
