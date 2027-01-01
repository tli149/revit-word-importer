[CmdletBinding()]
param(
    [string]$RunId = ''
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'lib\RwpCommon.psm1') -Force
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($RunId)) {
    # Keep the generated workspace path below the Windows MAX_PATH boundary
    # even after the journal adds its attempt and record UUID components.
    $RunId = ([Guid]::NewGuid().ToString('N').Substring(0, 12))
}
$RunId = $RunId -replace '[^A-Za-z0-9_.-]', '_'
$scratch = Join-Path $root (Join-Path '.tmp' ('RWP-EvidenceTests-' + $RunId))
if (Test-Path -LiteralPath $scratch) {
    throw "Refusing to overwrite an existing B-01 test output root: $scratch"
}

$null = New-Item -ItemType Directory -Path $scratch
$null = New-Item -ItemType Directory -Path (Join-Path $scratch 'deployment/generated/worksharing-history') -Force
$null = New-Item -ItemType Directory -Path (Join-Path $scratch 'tests') -Force
[IO.File]::WriteAllText(
    (Join-Path $scratch 'tests/RWP_TextFrame_AnchorTopLeft.rfa'),
    'B-01 pure harness workspace marker',
    (New-Object Text.UTF8Encoding($false)))

$exe = Join-Path $scratch ('RwpEvidenceTests-' + $RunId + '.exe')
$geometryExe = Join-Path $scratch ('FrameGeometryRepositoryTests-' + $RunId + '.exe')
$compileLog = Join-Path $scratch 'B01-compile.log'
$geometryCompileLog = Join-Path $scratch 'B01-FrameGeometry-compile.log'
$testLog = Join-Path $scratch 'B01-EvidenceTests.log'
$geometryTestLog = Join-Path $scratch 'B01-FrameGeometryRepositoryTests.log'
$summaryPath = Join-Path $scratch 'B01-EvidenceTests.summary.json'
$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
}
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
    throw 'The .NET Framework C# compiler was not found.'
}

$sourceFiles = @(
    (Join-Path $root 'src/RevitWordImporter/Core/EvidenceOutcomePolicy.cs'),
    (Join-Path $root 'src/RevitWordImporter/Core/EvidenceJson.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/Phase1ArtifactWriter.cs'),
    # The QA-only hook implementation lets this source-level fixture inject a write failure.
    (Join-Path $root 'src/RevitWordImporter/Revit/Phase1ArtifactWriter.QaHooks.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/OperationEvidenceJournal.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/OperationEvidenceReceiptRepository.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/OperationEvidenceSession.cs'),
    # The commit entry that the updater and the receipt repository commit through.
    (Join-Path $root 'src/RevitWordImporter/Revit/TransactionCommit.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/PlacementOutcome.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/ChainedRenderFailurePreprocessor.cs'),
    (Join-Path $root 'src/RevitWordImporter/Core/LinkModelPolicies.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/ImportDocxCommand.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/RenderLinkedDocxCommand.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/EditStyleCommand.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/RwpStyleDialog.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/PlaceManagedFrameCommand.cs'),
    # The real updater and the real files it needs without Revit.  Its other
    # collaborators are same-name stand-ins in FrameReflowFailureTests.cs, and
    # ProductDialog compiles against the TaskDialog stub in RevitStubs.cs.
    (Join-Path $root 'src/RevitWordImporter/Revit/FrameReflowUpdater.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/FrameContract.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/ManagedFrameRecord.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/RwpStylePreset.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/WorksharingSafetyGate.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/WorksharingBuildInfo.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/ProductDialog.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/LinkStateText.cs'),
    (Join-Path $root 'src/RevitWordImporter/Docx/DocxModels.cs'),
    # The real successful-render bookkeeping entry, exercised by the updater
    # and lifecycle cases against their same-name Revit collaborators.
    (Join-Path $root 'src/RevitWordImporter/Revit/LinkRenderCore.Baseline.cs'),
    # The real Refresh service and result mapping, with the real planner it
    # plans through.  Its other collaborators are same-name stand-ins in
    # RefreshOutcomeTests.cs.
    (Join-Path $root 'src/RevitWordImporter/Revit/RefreshCommands.cs'),
    (Join-Path $root 'src/RevitWordImporter/Core/LinkRefreshPlanner.cs'),
    (Join-Path $root 'src/RevitWordImporter/Core/LinkFreshnessPolicies.cs'),
    # The real link lifecycle service.  Its other collaborators are same-name
    # stand-ins in LifecycleOutcomeTests.cs and the files before it.
    (Join-Path $root 'src/RevitWordImporter/Revit/LinkLifecycleService.cs'),
    (Join-Path $root 'tests/b01/pure/RevitStubs.cs'),
    (Join-Path $root 'tests/b01/pure/ManagedFrameRepositoryAdapter.cs'),
    (Join-Path $root 'tests/b01/pure/FrameReflowFailureTests.cs'),
    (Join-Path $root 'tests/b01/pure/TransactionCommitCleanupTests.cs'),
    (Join-Path $root 'tests/b01/pure/PlacementOutcomeTests.cs'),
    (Join-Path $root 'tests/b01/pure/ChainedRenderFailurePreprocessorTests.cs'),
    (Join-Path $root 'tests/b01/pure/RefreshOutcomeTests.cs'),
    (Join-Path $root 'tests/b01/pure/LinkStateTextTests.cs'),
    (Join-Path $root 'tests/b01/pure/DialogWordingTests.cs'),
    (Join-Path $root 'tests/b01/pure/LifecycleOutcomeTests.cs'),
    (Join-Path $root 'tests/b01/pure/Program.cs')
)
foreach ($source in $sourceFiles) {
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "B-01 harness source is missing: $source"
    }
}

$compileArguments = @(
    '/nologo',
    '/target:exe',
    '/langversion:5',
    '/optimize+',
    '/debug:pdbonly',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    '/define:RWP_QA_TEST_HOOKS',
    ('/out:' + $exe)
) + $sourceFiles

$geometrySourceFiles = @(
    (Join-Path $root 'tests/b01/pure/RevitStubs.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/FrameSuccessfulGeometryRepository.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/ManageLinksCatalogService.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/ManageLinksCommand.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/FrameAssetSelectionService.cs'),
    (Join-Path $root 'src/RevitWordImporter/Docx/StableDocxSnapshotService.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/FrameContract.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/ManagedFrameRecord.cs'),
    (Join-Path $root 'src/RevitWordImporter/Core/LinkModelPolicies.cs'),
    (Join-Path $root 'src/RevitWordImporter/Core/LinkRefreshPlanner.cs'),
    (Join-Path $root 'src/RevitWordImporter/Core/LinkFreshnessPolicies.cs'),
    (Join-Path $root 'src/RevitWordImporter/Core/EvidenceJson.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/FrameMetadata.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/FrameLinkMetadata.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/GeneratedTextNoteMetadata.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/ManagedFrameRepository.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/RwpStyleRepository.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/RwpStylePreset.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/FrameAssignmentService.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/LayoutInputFingerprintService.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/LinkRenderStateRepository.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/LinkRenderCore.Baseline.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/LinkRenderCore.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/RefreshCommands.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/LinkStateText.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/LinkSelectionService.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/LinkStateSnapshotService.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/LinkLifecycleService.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/TransactionCommit.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/ChainedRenderFailurePreprocessor.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/WorksharingBuildInfo.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/WorksharingSafetyGate.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/ProductDialog.cs'),
    (Join-Path $root 'src/RevitWordImporter/Revit/Phase1ArtifactWriter.cs'),
    (Join-Path $root 'tests/b01/pure/FrameGeometryRepositoryTests.cs')
)
foreach ($source in $geometrySourceFiles) {
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "B-01 frame geometry test source is missing: $source"
    }
}

$compileOutput = @(& $csc @compileArguments 2>&1 | ForEach-Object { [string]$_ })
$compileExitCode = $LASTEXITCODE
if ($compileExitCode -ne 0) {
    $compileOutput += 'FAIL B01-EvidenceTests compile exit code ' + $compileExitCode
}
[IO.File]::WriteAllLines($compileLog, $compileOutput, (New-Object Text.UTF8Encoding($false)))

$geometryCompileArguments = @(
    '/nologo',
    '/target:exe',
    '/langversion:5',
    '/optimize+',
    '/debug:pdbonly',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    ('/out:' + $geometryExe)
) + $geometrySourceFiles
$geometryCompileOutput = @(& $csc @geometryCompileArguments 2>&1 | ForEach-Object { [string]$_ })
$geometryCompileExitCode = $LASTEXITCODE
if ($geometryCompileExitCode -ne 0) {
    $geometryCompileOutput += 'FAIL B01-FrameGeometry compile exit code ' + $geometryCompileExitCode
}
[IO.File]::WriteAllLines($geometryCompileLog, $geometryCompileOutput, (New-Object Text.UTF8Encoding($false)))

$testOutput = @()
$testExitCode = 1
if ($compileExitCode -eq 0) {
    $testOutput = @(& $exe $root 2>&1 | ForEach-Object { [string]$_ })
    $testExitCode = $LASTEXITCODE
    if ($testExitCode -ne 0 -and -not ($testOutput | Where-Object { $_ -like 'FAIL B01-*' -or $_ -like 'FAILURE B01-*' })) {
        $testOutput += 'FAIL B01-EvidenceTests exit code ' + $testExitCode
    }
}
else {
    $testOutput = @('FAIL B01-EvidenceTests was not run because compilation failed')
}
[IO.File]::WriteAllLines($testLog, $testOutput, (New-Object Text.UTF8Encoding($false)))

$geometryTestOutput = @()
$geometryTestExitCode = 1
if ($geometryCompileExitCode -eq 0) {
    $geometryTestOutput = @(& $geometryExe 2>&1 | ForEach-Object { [string]$_ })
    $geometryTestExitCode = $LASTEXITCODE
    if ($geometryTestExitCode -ne 0 -and -not ($geometryTestOutput | Where-Object { $_ -like 'FAIL B01-*' -or $_ -like 'FAILURE B01-*' })) {
        $geometryTestOutput += 'FAIL B01-FrameGeometry exit code ' + $geometryTestExitCode
    }
}
else {
    $geometryTestOutput = @('FAIL B01-FrameGeometry was not run because compilation failed')
}
[IO.File]::WriteAllLines($geometryTestLog, $geometryTestOutput, (New-Object Text.UTF8Encoding($false)))

$passLines = @(
    @($testOutput | Where-Object { $_ -like 'PASS B01-*' }) +
    @($geometryTestOutput | Where-Object { $_ -like 'PASS B01-*' })
)
$failLines = @(
    @($compileOutput | Where-Object { $_ -like 'FAIL B01-*' }) +
    @($geometryCompileOutput | Where-Object { $_ -like 'FAIL B01-*' }) +
    @($testOutput | Where-Object { $_ -like 'FAIL B01-*' -or $_ -like 'FAILURE B01-*' }) +
    @($geometryTestOutput | Where-Object { $_ -like 'FAIL B01-*' -or $_ -like 'FAILURE B01-*' })
)

function Get-FileHashLower([string]$path) {
    return (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant()
}

$summary = [ordered]@{
    schema = 'RWP-B01-EVIDENCE-TESTS/1'
    runId = $RunId
    status = if ($compileExitCode -ne 0 -or $geometryCompileExitCode -ne 0) { 'COMPILE_FAILED' } elseif ($testExitCode -eq 0 -and $geometryTestExitCode -eq 0) { 'PASS' } else { 'FAIL' }
    scope = 'B-01 development tests (evidence, FrameReflowUpdater failure and commit-entry cases against production code with same-name test stand-ins; separate geometry, link persistence, lifecycle and fingerprint cases against real repositories with test-only Revit stubs)'
    runtimeAcceptance = 'NOT_EXECUTED'
    scratchRoot = $scratch
    executable = if (Test-Path -LiteralPath $exe) { [ordered]@{ path = $exe; bytes = (Get-Item -LiteralPath $exe).Length; sha256 = (Get-FileHashLower $exe) } } else { $null }
    frameGeometryExecutable = if (Test-Path -LiteralPath $geometryExe) { [ordered]@{ path = $geometryExe; bytes = (Get-Item -LiteralPath $geometryExe).Length; sha256 = (Get-FileHashLower $geometryExe) } } else { $null }
    compileLog = [ordered]@{ path = $compileLog; bytes = (Get-Item -LiteralPath $compileLog).Length; sha256 = (Get-FileHashLower $compileLog) }
    testLog = [ordered]@{ path = $testLog; bytes = (Get-Item -LiteralPath $testLog).Length; sha256 = (Get-FileHashLower $testLog) }
    frameGeometryCompileLog = [ordered]@{ path = $geometryCompileLog; bytes = (Get-Item -LiteralPath $geometryCompileLog).Length; sha256 = (Get-FileHashLower $geometryCompileLog) }
    frameGeometryTestLog = [ordered]@{ path = $geometryTestLog; bytes = (Get-Item -LiteralPath $geometryTestLog).Length; sha256 = (Get-FileHashLower $geometryTestLog) }
    testExitCode = $testExitCode
    programs = @(
        [ordered]@{ name = 'B01-EvidenceTests'; compileExitCode = $compileExitCode; testExitCode = $testExitCode; result = ($testOutput | Where-Object { $_ -like 'RESULT *' } | Select-Object -Last 1) },
        [ordered]@{ name = 'B01-FrameGeometryRepositoryTests'; compileExitCode = $geometryCompileExitCode; testExitCode = $geometryTestExitCode; result = ($geometryTestOutput | Where-Object { $_ -like 'RESULT *' } | Select-Object -Last 1) }
    )
    passed = $passLines
    failed = $failLines
    sourceCount = $sourceFiles.Count
    frameGeometrySourceCount = $geometrySourceFiles.Count
    sourceFiles = @($sourceFiles | ForEach-Object {
        [ordered]@{ path = $_; bytes = (Get-Item -LiteralPath $_).Length; sha256 = (Get-FileHashLower $_) }
    })
    frameGeometrySourceFiles = @($geometrySourceFiles | ForEach-Object {
        [ordered]@{ path = $_; bytes = (Get-Item -LiteralPath $_).Length; sha256 = (Get-FileHashLower $_) }
    })
}
[IO.File]::WriteAllText($summaryPath, ($summary | ConvertTo-Json -Depth 8), (New-Object Text.UTF8Encoding($false)))

Write-Host ("B-01 pure evidence tests status: {0}" -f $summary.status)
foreach ($program in $summary.programs) {
    Write-Host ("{0}: {1}" -f $program.name, $program.result)
}
if ($summary.status -ne 'PASS') {
    Write-Host ("B-01 unique scratch root: {0}" -f $scratch)
    Write-Host ("B-01 test log: {0}" -f $testLog)
    Write-Host ("B-01 frame geometry test log: {0}" -f $geometryTestLog)
    Write-Host ("B-01 summary: {0}" -f $summaryPath)
    throw "B-01 pure evidence tests failed. See $testLog and $geometryTestLog"
}

# This run created the folder under a new name and the tests create no links in it.
Assert-NoReparseAncestors -Path $scratch -RequiredRoot $root
Remove-Item -LiteralPath $scratch -Recurse -Force
if (Test-Path -LiteralPath $scratch) {
    throw "B-01 pure evidence tests passed, but their workspace could not be removed: $scratch"
}
Write-Host 'B-01 pure evidence tests passed; their owned temporary workspace was removed.'
