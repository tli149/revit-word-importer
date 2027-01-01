[CmdletBinding()]
param(
    [string]$Revit2024InstallDir,
    [string]$OutputDirectory,
    [ValidateSet('Build', 'Rebuild')][string]$MSBuildTarget = 'Build',
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string]$MSBuildPath = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe'
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'lib\RwpCommon.psm1') -Force
$Revit2024InstallDir = Resolve-RwpRevitInstallDir $Revit2024InstallDir
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $root 'src\RevitWordImporter\RevitWordImporter.csproj'
$sourceRoot = Join-Path $root 'src\RevitWordImporter'
$manifestPath = Join-Path $root 'build\source-sets\Product.sources.json'
$buildScript = Join-Path $PSScriptRoot 'Build-Phase0.ps1'
$checkerScript = Join-Path $PSScriptRoot 'Test-ProductBuildSurface.ps1'
$runId = [Guid]::NewGuid().ToString('N')

function Get-RepoRelative([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    $prefix = $root.TrimEnd('\') + '\'
    if (-not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { throw "Path escapes repository root: $Path" }
    return $full.Substring($prefix.Length).Replace('\', '/')
}
function Write-Failure([string]$Directory, [object]$Record) {
    if (-not (Test-Path -LiteralPath $Directory)) { New-Item -ItemType Directory -Path $Directory -Force | Out-Null }
    $path = Join-Path $Directory ("BuildProductFailure-$runId.json")
    [IO.File]::WriteAllText($path, (($Record | ConvertTo-Json -Depth 20) + [Environment]::NewLine), [Text.UTF8Encoding]::new($false))
    return $path
}

if (-not (Test-Path -LiteralPath $project -PathType Leaf)) { throw "Product project is missing: $project" }
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw "Product source manifest is missing: $manifestPath" }
if (-not (Test-Path -LiteralPath $buildScript -PathType Leaf)) { throw "Product csc builder is missing: $buildScript" }
if (-not (Test-Path -LiteralPath $checkerScript -PathType Leaf)) { throw "Product surface checker is missing: $checkerScript" }
if (-not (Test-Path -LiteralPath $MSBuildPath -PathType Leaf)) { throw "MSBuild was not found: $MSBuildPath" }
Assert-NoReparseAncestors $sourceRoot $root

$manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath $manifestPath | ConvertFrom-Json
$expectedSourcePaths = @($manifest.files | ForEach-Object { 'src/RevitWordImporter/' + ([string]$_).Replace('\', '/') })
if ($expectedSourcePaths.Count -eq 0) { throw 'Product source manifest lists no file.' }

if ([String]::IsNullOrWhiteSpace($OutputDirectory)) { $OutputDirectory = Join-Path $root ('.tmp\RWP-Product-' + $runId) }
$runRoot = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $runRoot) { throw "Refusing to reuse existing Product build output root: $runRoot" }
New-Item -ItemType Directory -Path $runRoot -Force | Out-Null
Assert-NoReparseAncestors $runRoot $root
$objDirectory = Join-Path $runRoot 'obj'
$candidateDirectory = Join-Path $runRoot 'candidate'
$candidatePath = Join-Path $candidateDirectory 'RevitWordImporter.dll'
$buildRecordPath = $candidatePath + '.build.json'
$inputListPath = Join-Path $objDirectory 'Rwp.Product.compile.inputs.txt'
$failureDirectory = Join-Path $root '.tmp\RWP-BuildProductFailures'
$record = [ordered]@{
    schema = 'RWP-BUILD-PRODUCT-RECORD/1'
    runId = $runId
    profile = 'ProductLocked'
    role = 'ProductLocked'
    project = $project
    projectSha256 = Get-Sha256 $project
    sourceSet = 'Product.sources.json'
    sourceSetSha256 = Get-Sha256 $manifestPath
    expectedCompileCount = $expectedSourcePaths.Count
    msbuild = $MSBuildPath
    msbuildTarget = $MSBuildTarget
    configuration = $Configuration
    output = $candidatePath
    inputList = $inputListPath
    startedUtc = [DateTime]::UtcNow.ToString('o')
    status = 'STARTED'
}

try {
    $msbuildArgs = @(
        $project,
        "/t:$MSBuildTarget",
        '/p:BuildProfile=ProductLocked',
        "/p:Configuration=$Configuration",
        '/p:Platform=AnyCPU',
        "/p:Revit2024InstallDir=$Revit2024InstallDir",
        "/p:RwpMsBuildRunRoot=$runRoot",
        "/p:IntermediateOutputPath=$objDirectory\",
        "/p:RwpProductMsBuildOutputDirectory=$candidateDirectory",
        '/p:DefineConstants=',
        '/nologo',
        '/v:minimal'
    )
    & $MSBuildPath @msbuildArgs
    $msbuildExit = $LASTEXITCODE
    $record.msbuildExitCode = $msbuildExit
    if ($msbuildExit -ne 0) { throw "MSBuild $MSBuildTarget failed with exit code $msbuildExit." }
    if (-not (Test-Path -LiteralPath $inputListPath -PathType Leaf)) { throw "MSBuild did not emit its evaluated Compile input list: $inputListPath" }
    $compileItems = @(Get-Content -Encoding UTF8 -LiteralPath $inputListPath | Where-Object { -not [String]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim().Trim('"') })
    $actualCompilePaths = @($compileItems | ForEach-Object {
        $full = [IO.Path]::GetFullPath($_)
        $repoRelative = Get-RepoRelative $full
        if (-not $repoRelative.StartsWith('src/RevitWordImporter/', [StringComparison]::OrdinalIgnoreCase)) { throw "MSBuild Compile item is outside Product source root: $repoRelative" }
        $repoRelative
    })
    $compileDiff = Get-ExactSetDifference $expectedSourcePaths $actualCompilePaths
    if ($compileItems.Count -ne $expectedSourcePaths.Count -or $compileDiff.missing.Count -gt 0 -or $compileDiff.unexpected.Count -gt 0) {
        throw "MSBuild evaluated Compile set differs from Product.sources.json. Missing: $($compileDiff.missing -join ', '); Unexpected: $($compileDiff.unexpected -join ', ')"
    }
    $record.inputListSha256 = Get-Sha256 $inputListPath
    $record.actualCompilePaths = @($actualCompilePaths)
    $record.projectSha256After = Get-Sha256 $project
    $record.sourceSetSha256After = Get-Sha256 $manifestPath
    if ([string]$record.sourceSetSha256After -cne [string]$record.sourceSetSha256 -or [string]$record.projectSha256After -cne [string]$record.projectSha256) { throw 'Project or authoritative source manifest changed during MSBuild.' }
    if (-not (Test-Path -LiteralPath $candidatePath -PathType Leaf)) { throw "MSBuild completed without the Product candidate: $candidatePath" }
    $record.outputBytes = (Get-Item -LiteralPath $candidatePath).Length
    $record.outputSha256 = Get-Sha256 $candidatePath
    if (-not (Test-Path -LiteralPath $buildRecordPath -PathType Leaf)) { throw "Delegated Build-Phase0 record is missing: $buildRecordPath" }
    $delegated = Get-Content -Raw -Encoding UTF8 -LiteralPath $buildRecordPath | ConvertFrom-Json
    if ([string]$delegated.profile -cne 'ProductLocked' -or [string]$delegated.sourceSet -cne 'Product.sources.json') { throw 'Delegated Build-Phase0 record does not identify ProductLocked/Product.sources.json.' }
    if ($null -eq $delegated.productEvidenceCapabilityEnabled -or [bool]$delegated.productEvidenceCapabilityEnabled -ne $true) { throw 'Delegated ProductLocked record does not enable the independent product evidence capability.' }
    $record.delegatedBuildRecord = $buildRecordPath
    $record.delegatedBuildRecordSha256 = Get-Sha256 $buildRecordPath
    $freshSurfaceResult = Join-Path $runRoot 'product-msbuild.surface.json'
    Invoke-ProductSurfaceCheck -AssemblyPath $candidatePath -Profile ProductLocked -BuildRecord $buildRecordPath -Revit2024InstallDir $Revit2024InstallDir -ResultPath $freshSurfaceResult
    $record.surfaceResult = $freshSurfaceResult
    $record.surfaceResultSha256 = Get-Sha256 $freshSurfaceResult
    $surfaceReceipt = Get-Content -Raw -Encoding UTF8 -LiteralPath $freshSurfaceResult | ConvertFrom-Json
    $record.authoritativeManifests = [pscustomobject]@{
        profiles = [pscustomobject]@{ path = [string]$surfaceReceipt.profilesManifest; sha256 = [string]$surfaceReceipt.profilesManifestSha256 }
        surface = [pscustomobject]@{ path = [string]$surfaceReceipt.surfaceManifest; sha256 = [string]$surfaceReceipt.surfaceManifestSha256 }
        exclusions = if ($null -eq $surfaceReceipt.exclusionsManifest) { $null } else { [pscustomobject]@{ path = [string]$surfaceReceipt.exclusionsManifest; sha256 = [string]$surfaceReceipt.exclusionsManifestSha256 } }
    }
    $record.status = 'PASS'
    $record.completedUtc = [DateTime]::UtcNow.ToString('o')
    $recordPath = Join-Path $runRoot 'Build-Product.record.json'
    [IO.File]::WriteAllText($recordPath, (($record | ConvertTo-Json -Depth 20) + [Environment]::NewLine), [Text.UTF8Encoding]::new($false))
    Write-Host "Product MSBuild contract PASS: $candidatePath"
    Write-Host "Product build record: $recordPath"
} catch {
    $record.status = 'FAILED'
    $record.failure = [pscustomobject]@{ message = $_.Exception.Message; category = $_.CategoryInfo.Category }
    $record.completedUtc = [DateTime]::UtcNow.ToString('o')
    $failurePath = Write-Failure $failureDirectory $record
    throw "Product MSBuild contract failed; preserved diagnostic: $failurePath"
}
