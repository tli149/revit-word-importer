[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$runId = [Guid]::NewGuid().ToString('N')
$testDirectory = Join-Path $root ('.tmp\V11Phase3Pure-' + $runId)
New-Item -ItemType Directory -Path $testDirectory -Force | Out-Null
$compilerTemp = Join-Path $testDirectory '.compiler-temp'
New-Item -ItemType Directory -Path $compilerTemp -Force | Out-Null
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$env:TEMP = $compilerTemp
$env:TMP = $compilerTemp
$output = Join-Path $testDirectory ('RwpV11Phase3Pure-' + $runId + '.dll')
$sources = @(
    (Join-Path $root 'src\RevitWordImporter\Core\LinkFreshnessPolicies.cs'),
    (Join-Path $root 'tests\v1_1\phase3\pure\Program.cs')
)

try {
    & $csc /nologo /target:library /nowin32manifest /langversion:5 ("/out:{0}" -f $output) @sources
    if ($LASTEXITCODE -ne 0) {
        throw "Phase 3 pure C# test compilation failed with exit code $LASTEXITCODE."
    }

    $assembly = [Reflection.Assembly]::LoadFile($output)
    $type = $assembly.GetType('Program')
    $exitCode = [int]$type.GetMethod('Run').Invoke($null, @())
    if ($exitCode -ne 0) {
        throw "Phase 3 pure C# tests failed with exit code $exitCode."
    }

    $performance = [string]$type.GetMethod('Benchmark').Invoke($null, @())
    # Keep each fresh measurement inside its unique run directory. The accepted
    # dated performance record remains read-only and is used only for comparison.
    $performancePath = Join-Path $testDirectory 'RWP_V11_Phase3_ManageLinksProfile.csv'
    [IO.Directory]::CreateDirectory((Split-Path -Parent $performancePath)) | Out-Null
    [IO.File]::WriteAllText($performancePath, $performance, [Text.UTF8Encoding]::new($false))
    Write-Host "Phase 3 non-blocking 5/10-link projection profiles: $performancePath"
} finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
    if (Test-Path -LiteralPath $output) {
        try { Remove-Item -LiteralPath $output -Force } catch { }
    }
    if (Test-Path -LiteralPath $compilerTemp) {
        Remove-Item -LiteralPath $compilerTemp -Recurse -Force
    }
}
