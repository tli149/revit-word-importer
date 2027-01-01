[CmdletBinding()]
param(
    [string]$Revit2024InstallDir,
    [string]$Configuration = 'ProductLocked',
    [string]$OutputDirectory,
    [string]$OutputFileName = 'RevitWordImporter.dll',
    [string]$Profile,
    [string[]]$DefineConstants = @()
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'lib\RwpCommon.psm1') -Force
$Revit2024InstallDir = Resolve-RwpRevitInstallDir $Revit2024InstallDir
$root = Split-Path -Parent $PSScriptRoot
$sourceRoot = Join-Path $root 'src\RevitWordImporter'
$profilePath = Join-Path $root 'build\source-sets\Profiles.json'
$productSourcesPath = Join-Path $root 'build\source-sets\Product.sources.json'
$qaSourcesPath = Join-Path $root 'build\source-sets\Qa.sources.json'
$runId = [Guid]::NewGuid().ToString('N')

function Get-AbsolutePath([string]$Path) {
    if ([IO.Path]::IsPathRooted($Path)) { return [IO.Path]::GetFullPath($Path) }
    return [IO.Path]::GetFullPath((Join-Path $root $Path))
}

function Get-RelativeRepoPath([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    $repo = [IO.Path]::GetFullPath($root).TrimEnd('\') + '\'
    if (-not $full.StartsWith($repo, [StringComparison]::OrdinalIgnoreCase)) { throw "Path escapes repository root: $full" }
    return $full.Substring($repo.Length).Replace('\', '/')
}

function Get-SourceManifestPath([string]$Path) {
    $repoRelative = Get-RelativeRepoPath $Path
    $prefix = 'src/RevitWordImporter/'
    if (-not $repoRelative.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { throw "Source path is outside the authoritative source root: $Path" }
    return $repoRelative.Substring($prefix.Length)
}

# Older callers pass one compile symbol and no -Profile. Which profile a symbol stood for is
# history, not something Profiles.json records, so this table stays here; it is closed and gets
# no new entry (new profiles are selected with -Profile).
function Get-LegacyProfile([string]$Symbol) {
    switch -CaseSensitive ($Symbol) {
        'RWP_WORKSHARING_PAIR_QA' { return 'PairQa' }
        'RWP_CR001_QA' { return 'Cr001Qa' }
        'RWP_CR001_SPIKE' { return 'Cr001SpikeQa' }
        'RWP_B04_PROBE' { return 'B04ProbeQa' }
        'RWP_QA_TEST_HOOKS' { return 'Phase1Qa' }
        default { throw "Unknown legacy DefineConstants symbol: $Symbol" }
    }
}

if (-not (Test-Path -LiteralPath $profilePath -PathType Leaf)) { throw "Missing authoritative build profile file: $profilePath" }
if (-not (Test-Path -LiteralPath $productSourcesPath -PathType Leaf)) { throw "Missing authoritative Product source set: $productSourcesPath" }
if (-not (Test-Path -LiteralPath $qaSourcesPath -PathType Leaf)) { throw "Missing authoritative QA source set: $qaSourcesPath" }

# Preserve old callers only through an exact symbol-to-profile mapping.
$legacyProfileInferred = $false
$providedSymbols = @($DefineConstants | Where-Object { -not [String]::IsNullOrWhiteSpace($_) } | ForEach-Object { ([string]$_ -split '[;,]') } | Where-Object { -not [String]::IsNullOrWhiteSpace($_) } | ForEach-Object { ([string]$_).Trim() })
$knownSymbols = @(Get-RwpKnownBuildSymbols)
$unknownSymbols = @($providedSymbols | Where-Object { $candidate = $_; -not (@($knownSymbols | Where-Object { $_ -ceq $candidate }).Count -gt 0) })
if ($unknownSymbols.Count -gt 0) { throw "Unknown or case-mismatched DefineConstants symbol(s): $($unknownSymbols -join ', ')" }
$seenSymbols = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
foreach ($symbol in $providedSymbols) { if (-not $seenSymbols.Add($symbol)) { throw "Duplicate DefineConstants symbol: $symbol" } }
if (-not $PSBoundParameters.ContainsKey('Profile')) {
    if ($providedSymbols.Count -eq 0) {
        $Profile = 'ProductLocked'
    } elseif ($providedSymbols.Count -eq 1) {
        $Profile = Get-LegacyProfile $providedSymbols[0]
        $legacyProfileInferred = $true
    } else {
        throw "Legacy DefineConstants do not map to one approved profile: $($providedSymbols -join ', ')"
    }
}
if ($Profile -eq 'ProductLocked' -and $providedSymbols.Count -gt 0 -and $PSBoundParameters.ContainsKey('Profile')) {
    throw 'Explicit ProductLocked profile cannot carry QA DefineConstants.'
}
$profileDefinition = Get-RwpBuildProfile $Profile
$expectedSymbols = @($profileDefinition.symbols | ForEach-Object { [string]$_ } | Sort-Object -Unique)
# B-12: the same set in another order is the same set. The expected side is sorted, so the
# received side gets the same sort before the two are compared; duplicates were refused above,
# so -Unique drops nothing. The record and /define: then carry the sorted order, as before.
$providedSymbols = @($providedSymbols | Sort-Object -Unique)
if (($providedSymbols -join ';') -ne ($expectedSymbols -join ';')) {
    if ($providedSymbols.Count -gt 0) {
        if (-not $legacyProfileInferred) { throw "Profile '$Profile' requires symbols [$($expectedSymbols -join ', ')], received [$($providedSymbols -join ', ')]" }
    }
    if ($providedSymbols.Count -eq 0 -or $legacyProfileInferred) { $providedSymbols = $expectedSymbols }
}

$sourceSetName = [string]$profileDefinition.sourceSet
$sourceSetPath = Join-Path (Join-Path $root 'build\source-sets') $sourceSetName
$sourceRootFull = [IO.Path]::GetFullPath($sourceRoot)
Assert-NoReparseAncestors $sourceRootFull $root
Assert-NoReparseAncestors ([IO.Path]::GetFullPath($sourceSetPath)) $root
$sourceSet = Get-Content -Raw -Encoding UTF8 -LiteralPath $sourceSetPath | ConvertFrom-Json
if ($sourceSet.role -eq 'ProductLocked' -and $Profile -ne 'ProductLocked') { throw 'QA profile resolved to Product source set.' }
if ($sourceSet.role -eq 'QA' -and $Profile -eq 'ProductLocked') { throw 'Product profile resolved to QA source set.' }
$manifestPaths = @($sourceSet.files | ForEach-Object { [string]$_ })
if ($manifestPaths.Count -eq 0) { throw "Source set is empty: $sourceSetPath" }
$duplicateManifestPaths = @($manifestPaths | Group-Object { $_.ToLowerInvariant() } | Where-Object Count -gt 1)
if ($duplicateManifestPaths.Count -gt 0) { throw "Source set contains case-insensitive duplicate paths: $($duplicateManifestPaths.Name -join ', ')" }

$actualSourcePaths = @(Get-ChildItem -LiteralPath $sourceRoot -Recurse -File -Filter '*.cs' | ForEach-Object { Get-RelativeRepoPath $_.FullName } | ForEach-Object { $_.Substring('src/RevitWordImporter/'.Length) })
if ($sourceSet.role -eq 'QA') {
    Assert-ExactSet $actualSourcePaths $manifestPaths 'QA source classification'
} else {
    $qaSet = Get-Content -Raw -Encoding UTF8 -LiteralPath $qaSourcesPath | ConvertFrom-Json
    $qaPaths = @($qaSet.files | ForEach-Object { [string]$_ })
    Assert-ExactSet $qaPaths $actualSourcePaths 'current src classification against QA corpus'
}

$sources = New-Object System.Collections.Generic.List[string]
foreach ($relative in $manifestPaths) {
    if ([String]::IsNullOrWhiteSpace($relative) -or $relative.Contains('*') -or $relative.Contains('?') -or $relative.Contains('..') -or $relative.StartsWith('/') -or $relative -match '^[A-Za-z]:') { throw "Invalid source-set path: $relative" }
    $full = Get-AbsolutePath (Join-Path 'src\RevitWordImporter' ($relative -replace '/', '\'))
    if (-not $full.StartsWith(([IO.Path]::GetFullPath($sourceRoot).TrimEnd('\') + '\'), [StringComparison]::OrdinalIgnoreCase)) { throw "Source path escapes source root: $relative" }
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { throw "Source set file is missing: $relative" }
    Assert-NoReparseAncestors $full $sourceRootFull
    $item = Get-Item -LiteralPath $full
    [void]$sources.Add($full)
}

if ([String]::IsNullOrWhiteSpace($OutputDirectory)) { $OutputDirectory = ".tmp\RWP-$Profile-$runId" }
$outputDirectory = Get-AbsolutePath $OutputDirectory
if (-not (Test-Path -LiteralPath $outputDirectory)) { New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null }
Assert-NoReparseAncestors $outputDirectory $root
if ([IO.Path]::GetFileName($OutputFileName) -ne $OutputFileName -or [String]::IsNullOrWhiteSpace($OutputFileName)) { throw 'OutputFileName must be a file name without directory components.' }
$output = Join-Path $outputDirectory $OutputFileName
$recordPath = $output + '.build.json'
if (Test-Path -LiteralPath $output) { throw "Refusing to overwrite existing build output: $output" }
if (Test-Path -LiteralPath $recordPath) { throw "Refusing to overwrite existing build record: $recordPath" }

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$windowsBase = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll'
$windowsForms = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.Windows.Forms.dll'
$drawing = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.Drawing.dll'
$openXmlRoot = Join-Path $env:USERPROFILE '.nuget\packages'
$openXml = Join-Path $openXmlRoot 'documentformat.openxml\3.5.1\lib\net46\DocumentFormat.OpenXml.dll'
$openXmlFramework = Join-Path $openXmlRoot 'documentformat.openxml.framework\3.5.1\lib\net46\DocumentFormat.OpenXml.Framework.dll'
$references = @((Join-Path $Revit2024InstallDir 'RevitAPI.dll'), (Join-Path $Revit2024InstallDir 'RevitAPIUI.dll'), $openXml, $openXmlFramework, $windowsBase, $windowsForms, $drawing)
$required = @($csc) + $references
$missing = @($required | Where-Object { -not (Test-Path -LiteralPath $_ -PathType Leaf) })
if ($missing.Count -gt 0) { throw "Missing build input(s): $($missing -join '; ')" }

$sourceRows = @($sources | ForEach-Object { [pscustomobject]@{ path = Get-RelativeRepoPath $_; bytes = (Get-Item -LiteralPath $_).Length; sha256 = Get-Sha256 $_ } })
$referenceRows = @($references | ForEach-Object { [pscustomobject]@{ path = $_; bytes = (Get-Item -LiteralPath $_).Length; sha256 = Get-Sha256 $_ } })
$sourceSetHash = Get-Sha256 $sourceSetPath
$profilesManifestPath = $profilePath
$surfaceManifestPath = if ($Profile -eq 'ProductLocked') { Join-Path $root 'build\surfaces\Product.entrypoints.json' } else { $profilePath }
$exclusionsManifestPath = if ($Profile -eq 'ProductLocked') { Join-Path $root 'build\surfaces\Product.exclusions.json' } else { $null }
$compilerTemp = Join-Path $outputDirectory ('.compiler-temp-' + $runId)
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$buildRecord = [ordered]@{
    schema = 'RWP-BUILD-RECORD/2'
    runId = $runId
    profile = $Profile
    role = [string]$profileDefinition.role
    configuration = $Configuration
    symbols = @($providedSymbols)
    mode = [string]$profileDefinition.mode
    pairQaMutationsEnabled = [bool]$profileDefinition.pairQaMutationsEnabled
    transactionOutcomeEvidenceEnabled = [bool]$profileDefinition.transactionOutcomeEvidenceEnabled
    productEvidenceCapabilityEnabled = [bool]$profileDefinition.productEvidenceCapabilityEnabled
    sourceSet = [string]$sourceSetName
    sourceSetSha256 = $sourceSetHash
    sourceSetSha256After = $null
    authoritativeManifests = [pscustomobject]@{
        profiles = [pscustomobject]@{ path = $profilesManifestPath; sha256 = Get-Sha256 $profilesManifestPath }
        surface = [pscustomobject]@{ path = $surfaceManifestPath; sha256 = Get-Sha256 $surfaceManifestPath }
        exclusions = if ($null -eq $exclusionsManifestPath) { $null } else { [pscustomobject]@{ path = $exclusionsManifestPath; sha256 = Get-Sha256 $exclusionsManifestPath } }
    }
    builder = [pscustomobject]@{ path = $PSCommandPath; sha256 = Get-Sha256 $PSCommandPath }
    surfaceChecker = [pscustomobject]@{ path = (Join-Path $PSScriptRoot 'Test-ProductBuildSurface.ps1'); sha256 = if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'Test-ProductBuildSurface.ps1') -PathType Leaf) { Get-Sha256 (Join-Path $PSScriptRoot 'Test-ProductBuildSurface.ps1') } else { $null } }
    compiler = [pscustomobject]@{ path = $csc; sha256 = Get-Sha256 $csc }
    references = @($referenceRows)
    sources = @($sourceRows)
    sourcesPost = $null
    output = $output
    startedUtc = [DateTime]::UtcNow.ToString('o')
    status = 'STARTED'
}

try {
    New-Item -ItemType Directory -Path $compilerTemp -Force | Out-Null
    $env:TEMP = $compilerTemp
    $env:TMP = $compilerTemp
    $referenceArgs = @($references | ForEach-Object { '/reference:' + $_ })
    $defineArgs = @()
    if ($providedSymbols.Count -gt 0) { $defineArgs = @(('/define:' + ($providedSymbols -join ';'))) }
    & $csc /nologo /target:library /nowin32manifest /platform:anycpu /langversion:5 /optimize+ ("/out:{0}" -f $output) @defineArgs @referenceArgs @sources
    if ($LASTEXITCODE -ne 0) { throw "C# compiler failed with exit code $LASTEXITCODE." }
    if (-not (Test-Path -LiteralPath $output -PathType Leaf)) { throw 'C# compiler returned success without producing the requested output.' }
    $sourceRowsPost = @($sources | ForEach-Object { [pscustomobject]@{ path = Get-RelativeRepoPath $_; bytes = (Get-Item -LiteralPath $_).Length; sha256 = Get-Sha256 $_ } })
    $sourceSetHashAfter = Get-Sha256 $sourceSetPath
    $sourceDiff = Compare-Object -CaseSensitive -ReferenceObject @($sourceRows | ForEach-Object { "$($_.path)|$($_.bytes)|$($_.sha256)" }) -DifferenceObject @($sourceRowsPost | ForEach-Object { "$($_.path)|$($_.bytes)|$($_.sha256)" })
    if ($null -ne $sourceDiff -or $sourceSetHashAfter -cne $sourceSetHash) { throw 'Authoritative source inputs changed during compilation; output retained as a failed diagnostic.' }
    $buildRecord['sourcesPost'] = @($sourceRowsPost | ForEach-Object { $_ })
    $buildRecord['sourceSetSha256After'] = $sourceSetHashAfter
    $dependencyOutputs = New-Object System.Collections.Generic.List[object]
    foreach ($dependency in @($openXml, $openXmlFramework)) {
        $destination = Join-Path $outputDirectory ([IO.Path]::GetFileName($dependency))
        if (Test-Path -LiteralPath $destination) {
            if ((Get-Sha256 $destination) -cne (Get-Sha256 $dependency)) { throw "Refusing to overwrite a differing dependency output: $destination" }
        } else {
            Copy-Item -LiteralPath $dependency -Destination $destination
        }
        [void]$dependencyOutputs.Add([pscustomobject]@{ path = $destination; bytes = (Get-Item -LiteralPath $destination).Length; sha256 = Get-Sha256 $destination })
    }
    $buildRecord['dependencies'] = @($dependencyOutputs | ForEach-Object { $_ })
    $buildRecord.status = 'COMPILED'
    $buildRecord.outputBytes = (Get-Item -LiteralPath $output).Length
    $buildRecord.outputSha256 = Get-Sha256 $output
    $buildRecord.completedUtc = [DateTime]::UtcNow.ToString('o')
    [IO.File]::WriteAllText($recordPath, (($buildRecord | ConvertTo-Json -Depth 10) + [Environment]::NewLine), [Text.UTF8Encoding]::new($false))
    Invoke-ProductSurfaceCheck -AssemblyPath $output -Profile $Profile -BuildRecord $recordPath -Revit2024InstallDir $Revit2024InstallDir -ResultPath ($output + '.surface.json')
    Write-Host "Built RWP $Profile assembly: $output"
    Write-Host "Build record: $recordPath"
} catch {
    $buildRecord.status = 'FAILED'
    $buildRecord.failure = [pscustomobject]@{ message = $_.Exception.Message; category = $_.CategoryInfo.Category; stage = 'compile' }
    $buildRecord.completedUtc = [DateTime]::UtcNow.ToString('o')
    $failurePath = Join-Path $outputDirectory ("BuildFailure-$Profile-$runId.json")
    [IO.File]::WriteAllText($failurePath, (($buildRecord | ConvertTo-Json -Depth 10) + [Environment]::NewLine), [Text.UTF8Encoding]::new($false))
    throw
} finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
    if (Test-Path -LiteralPath $compilerTemp) { Remove-Item -LiteralPath $compilerTemp -Recurse -Force }
}
