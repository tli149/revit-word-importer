[CmdletBinding()]
param(
    [string] $Revit2024InstallDir,
    [string] $CandidateRoot = 'deployment\generated',
    # A ProductLocked DLL already written by Build-Phase0.ps1, with its .build.json beside it.
    # Packaging it instead of compiling keeps the exact binary that was accepted: csc here is
    # not deterministic, so recompiling the same sources yields a different SHA-256.
    [string] $PrebuiltProductAssembly
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'lib\RwpCommon.psm1') -Force
$Revit2024InstallDir = Resolve-RwpRevitInstallDir $Revit2024InstallDir
# Add-in id, Revit year, install root and product version come from build/product-identity.json,
# not from copies here. There is no -Version parameter: a second place to set the version could
# let the package name drift away from the version the installers carry.
$identity = Get-RwpProductIdentity
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$generatedDirectory = [IO.Path]::GetFullPath((Join-Path $root $CandidateRoot))
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '-' + ([Guid]::NewGuid().ToString('N').Substring(0, 12))
$candidateName = "RWP-v$($identity.productVersion)-Revit$($identity.revitYear)-candidate-$runId"
$candidateDirectory = Join-Path $generatedDirectory $candidateName
$buildDirectory = Join-Path $candidateDirectory 'build'
$packageName = "RWP-v$($identity.productVersion)-Revit$($identity.revitYear)"
$packageDirectory = Join-Path $candidateDirectory $packageName
$zipPath = Join-Path $candidateDirectory ($packageName + '.zip')
$zipHashPath = $zipPath + '.sha256.txt'
$assemblyName = "RevitWordImporter.v$($identity.productVersion).dll"
$buildAssembly = Join-Path $buildDirectory $assemblyName
$assembly = Join-Path $packageDirectory $assemblyName
$manifest = Join-Path $packageDirectory 'RevitWordImporter.v1.1.addin'
$frameSeedSource = Join-Path $root 'tests\RWP_TextFrame_AnchorTopLeft.rfa'
$guideSource = Join-Path $root 'deployment\RWP_V1_1_USER_GUIDE.md'
$installerSource = Join-Path $root 'deployment\Install-RWP-v1.1.ps1'
$uninstallerSource = Join-Path $root 'deployment\Uninstall-RWP-v1.1.ps1'
$installReadmeSource = Join-Path $root 'deployment\RWP_V1_1_INSTALL_README.md'
$licenseSource = Join-Path $root 'LICENSE'
$noticesSource = Join-Path $root 'THIRD-PARTY-NOTICES.txt'
$dependencyNames = @('DocumentFormat.OpenXml.dll', 'DocumentFormat.OpenXml.Framework.dll')

function Assert-Exists([string] $Path, [string] $Label) { if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "$Label is missing: $Path" } }
function Assert-FileName([string] $Name, [string] $Label) { if ([IO.Path]::GetFileName($Name) -ne $Name -or [String]::IsNullOrWhiteSpace($Name)) { throw "$Label must be a file name: $Name" } }

if (-not (Test-Path -LiteralPath $generatedDirectory -PathType Container)) { New-Item -ItemType Directory -Path $generatedDirectory -Force | Out-Null }
if (Test-Path -LiteralPath $candidateDirectory) { throw "Refusing to reuse release candidate directory: $candidateDirectory" }
if (Test-Path -LiteralPath $zipPath) { throw "Refusing to overwrite release candidate archive: $zipPath" }
if (Test-Path -LiteralPath $zipHashPath) { throw "Refusing to overwrite release candidate hash sidecar: $zipHashPath" }

foreach ($source in @($frameSeedSource, $guideSource, $installerSource, $uninstallerSource, $installReadmeSource, $licenseSource, $noticesSource)) {
    Assert-Exists $source 'Required release source'
}
Assert-FileName $assemblyName 'AssemblyName'
New-Item -ItemType Directory -Path $buildDirectory -Force | Out-Null
New-Item -ItemType Directory -Path $packageDirectory -Force | Out-Null

if ([String]::IsNullOrWhiteSpace($PrebuiltProductAssembly)) {
    try {
        & (Join-Path $PSScriptRoot 'Build-Phase0.ps1') `
            -Profile ProductLocked `
            -Revit2024InstallDir $Revit2024InstallDir `
            -Configuration "V11Release$($identity.productVersion)" `
            -OutputDirectory $buildDirectory `
            -OutputFileName $assemblyName
        if ($LASTEXITCODE -ne 0) { throw "ProductLocked builder failed with exit code $LASTEXITCODE." }
    } catch {
        throw
    }
    $buildAssembly = Join-Path $buildDirectory $assemblyName
    $buildRecordPath = $buildAssembly + '.build.json'
    $surfacePath = $buildAssembly + '.surface.json'
    $productOrigin = 'compiled by this run'
} else {
    $prebuiltAssembly = (Resolve-Path -LiteralPath $PrebuiltProductAssembly).ProviderPath
    $prebuiltRecordPath = $prebuiltAssembly + '.build.json'
    Assert-Exists $prebuiltAssembly 'Prebuilt ProductLocked assembly'
    Assert-Exists $prebuiltRecordPath 'Prebuilt ProductLocked build record'
    $prebuiltRecord = Get-Content -Raw -Encoding UTF8 -LiteralPath $prebuiltRecordPath | ConvertFrom-Json
    # The checker re-hashes the builder and checker at the paths the record names. Compare them
    # with this checkout's copies too, so a DLL built in another checkout cannot hide a local change.
    if ([string]$prebuiltRecord.builder.sha256 -cne (Get-Sha256 (Join-Path $PSScriptRoot 'Build-Phase0.ps1')) -or
        [string]$prebuiltRecord.surfaceChecker.sha256 -cne (Get-Sha256 (Join-Path $PSScriptRoot 'Test-ProductBuildSurface.ps1'))) {
        throw 'Prebuilt build record names a builder or surface checker that differs from this checkout.'
    }
    $recordedDependencyNames = @($prebuiltRecord.dependencies | ForEach-Object { [IO.Path]::GetFileName([string]$_.path) })
    if ($recordedDependencyNames.Count -ne $dependencyNames.Count -or $null -ne (Compare-Object -CaseSensitive -ReferenceObject $dependencyNames -DifferenceObject $recordedDependencyNames)) {
        throw "Prebuilt build record dependencies differ from the packaged dependency set: $($recordedDependencyNames -join ', ')"
    }
    # The surface checker runs against the original path because the build record names it.
    # Besides the entry points and flags, it re-hashes every recorded source, the builder and
    # the checker, so the package is tied to the current working tree, not only to the record.
    $buildAssembly = $prebuiltAssembly
    $buildRecordPath = $prebuiltRecordPath
    $surfacePath = Join-Path $buildDirectory ($assemblyName + '.surface.json')
    Invoke-ProductSurfaceCheck -AssemblyPath $prebuiltAssembly -Profile ProductLocked -BuildRecord $prebuiltRecordPath -Revit2024InstallDir $Revit2024InstallDir -ResultPath $surfacePath
    $productOrigin = 'prebuilt (build completed UTC ' + [string]$prebuiltRecord.completedUtc + ')'
}
Assert-Exists $buildAssembly 'ProductLocked release assembly'
Assert-Exists $buildRecordPath 'ProductLocked build record'
Assert-Exists $surfacePath 'ProductLocked surface receipt'

$buildRecord = Get-Content -Raw -Encoding UTF8 -LiteralPath $buildRecordPath | ConvertFrom-Json
$surface = Get-Content -Raw -Encoding UTF8 -LiteralPath $surfacePath | ConvertFrom-Json
if ($buildRecord.profile -cne 'ProductLocked' -or $buildRecord.role -cne 'ProductLocked' -or $buildRecord.sourceSet -cne 'Product.sources.json' -or $buildRecord.status -cne 'COMPILED') { throw 'ProductLocked build record is not an accepted ProductLocked compilation.' }
if (@($buildRecord.symbols).Count -ne 0 -or $buildRecord.pairQaMutationsEnabled -ne $false -or $buildRecord.transactionOutcomeEvidenceEnabled -ne $false) { throw 'ProductLocked build record contains QA symbols or enabled worksharing flags.' }
# The receipt must describe the entry points that build/surfaces/Product.entrypoints.json defines
# today: the same number of entries, and the SHA-256 of that very file.
$entryPointsPath = Join-Path $root 'build\surfaces\Product.entrypoints.json'
Assert-Exists $entryPointsPath 'Product entry-point definition'
$entryPointCount = @((Get-Content -Raw -Encoding UTF8 -LiteralPath $entryPointsPath | ConvertFrom-Json).entries).Count
if ($surface.profile -cne 'ProductLocked' -or $surface.status -cne 'PASS' -or $surface.expectedSurfaceCount -ne $entryPointCount -or $surface.actualSurfaceCount -ne $entryPointCount -or [string]$surface.surfaceManifestSha256 -cne (Get-Sha256 $entryPointsPath)) { throw 'ProductLocked surface receipt does not match the product entry-point definition.' }
$buildAssemblyHash = Get-Sha256 $buildAssembly
if ($buildRecord.outputSha256 -cne $buildAssemblyHash -or $surface.assemblySha256 -cne $buildAssemblyHash) { throw 'ProductLocked receipt hashes do not match the inspected DLL.' }

Copy-Item -LiteralPath $buildAssembly -Destination $assembly
if ((Get-Sha256 $assembly) -cne [string]$buildRecord.outputSha256) { throw 'Packaged ProductLocked DLL differs from its build record.' }
$assemblyHash = $buildAssemblyHash
foreach ($dependency in @($buildRecord.dependencies)) {
    $dependencyName = [IO.Path]::GetFileName([string]$dependency.path)
    $dependencyDestination = Join-Path $packageDirectory $dependencyName
    if (Test-Path -LiteralPath $dependencyDestination) { throw "Refusing to overwrite a packaged file with a dependency: $dependencyDestination" }
    Copy-Item -LiteralPath ([string]$dependency.path) -Destination $dependencyDestination
    if ((Get-Sha256 $dependencyDestination) -cne [string]$dependency.sha256) { throw "Packaged dependency differs from its build record: $dependencyName" }
}

Copy-Item -LiteralPath $frameSeedSource -Destination (Join-Path $packageDirectory 'RWP_TextFrame_AnchorTopLeft.rfa')
Copy-Item -LiteralPath $guideSource -Destination (Join-Path $packageDirectory 'RWP_V1_1_USER_GUIDE.md')
Copy-Item -LiteralPath $installerSource -Destination (Join-Path $packageDirectory 'Install-RWP-v1.1.ps1')
Copy-Item -LiteralPath $uninstallerSource -Destination (Join-Path $packageDirectory 'Uninstall-RWP-v1.1.ps1')
Copy-Item -LiteralPath $installReadmeSource -Destination (Join-Path $packageDirectory 'RWP_V1_1_INSTALL_README.md')
Copy-Item -LiteralPath $licenseSource -Destination (Join-Path $packageDirectory 'LICENSE')
Copy-Item -LiteralPath $noticesSource -Destination (Join-Path $packageDirectory 'THIRD-PARTY-NOTICES.txt')

# PackagedNames maps the full path of a build file to the name that file has in the package.
function New-PathlessReplacementMap([string[]]$RepositoryRoots, [string[]]$OutputFolders, [hashtable]$PackagedNames) {
    $replacements = New-Object System.Collections.Generic.List[object]
    foreach ($file in $PackagedNames.Keys) {
        $replacements.Add([pscustomobject]@{ From = [IO.Path]::GetFullPath($file); To = $PackagedNames[$file]; Kind = 'WholePath' })
    }
    foreach ($folder in $OutputFolders) {
        $full = [IO.Path]::GetFullPath($folder).TrimEnd('\')
        $replacements.Add([pscustomobject]@{ From = $full + '\'; To = ''; Kind = 'Output' })
        $replacements.Add([pscustomobject]@{ From = $full.Replace('\', '/') + '/'; To = ''; Kind = 'Output' })
    }
    foreach ($repositoryRoot in $RepositoryRoots) {
        $fullRoot = [IO.Path]::GetFullPath($repositoryRoot).TrimEnd('\')
        $replacements.Add([pscustomobject]@{ From = $fullRoot + '\'; To = ''; Kind = 'Repository' })
        $replacements.Add([pscustomobject]@{ From = $fullRoot.Replace('\', '/') + '/'; To = ''; Kind = 'Repository' })
        $replacements.Add([pscustomobject]@{ From = $fullRoot; To = '.'; Kind = 'WholePath' })
    }
    if (-not [String]::IsNullOrWhiteSpace($env:USERPROFILE)) {
        $profile = [IO.Path]::GetFullPath($env:USERPROFILE).TrimEnd('\')
        $replacements.Add([pscustomobject]@{ From = $profile + '\'; To = '%USERPROFILE%\'; Kind = 'UserProfile' })
        $replacements.Add([pscustomobject]@{ From = $profile.Replace('\', '/') + '/'; To = '%USERPROFILE%\'; Kind = 'UserProfile' })
        $replacements.Add([pscustomobject]@{ From = $profile; To = '%USERPROFILE%'; Kind = 'WholePath' })
    }
    return @($replacements | Sort-Object { $_.From.Length } -Descending)
}

function Convert-PathlessJsonString([string]$Value, [object[]]$Replacements) {
    foreach ($entry in $Replacements) {
        if ($entry.Kind -ceq 'WholePath') {
            if ($Value -ieq [string]$entry.From) { return [string]$entry.To }
            continue
        }
        if (-not $Value.StartsWith([string]$entry.From, [StringComparison]::OrdinalIgnoreCase)) { continue }
        $suffix = $Value.Substring(([string]$entry.From).Length)
        if ($entry.Kind -ceq 'Repository') { return $suffix.TrimStart('\', '/').Replace('\', '/') }
        if ($entry.Kind -ceq 'UserProfile') { return ([string]$entry.To + $suffix.Replace('/', '\')) }
        return ([string]$entry.To + $suffix)
    }
    return $Value
}

function Update-PathlessJsonContainer($Container, [object[]]$Replacements) {
    if ($null -eq $Container) { return }
    if ($Container -is [array]) {
        for ($index = 0; $index -lt $Container.Length; $index++) {
            $item = $Container[$index]
            if ($item -is [string]) { $Container[$index] = Convert-PathlessJsonString $item $Replacements }
            elseif ($item -is [array] -or $item -is [pscustomobject]) { Update-PathlessJsonContainer $item $Replacements }
        }
        return
    }
    if ($Container -is [pscustomobject]) {
        foreach ($property in $Container.PSObject.Properties) {
            if ($property.Value -is [string]) { $property.Value = Convert-PathlessJsonString $property.Value $Replacements }
            elseif ($property.Value -is [array] -or $property.Value -is [pscustomobject]) { Update-PathlessJsonContainer $property.Value $Replacements }
        }
    }
}

function New-PathlessRecord([string]$SourcePath, [string]$DestinationPath, [string[]]$RepositoryRoots, [string[]]$OutputFolders, [hashtable]$PackagedNames) {
    $source = Get-Content -Raw -Encoding UTF8 -LiteralPath $SourcePath | ConvertFrom-Json
    if ($null -eq $source) { throw "Source record is not valid JSON: $SourcePath" }
    $replacements = New-PathlessReplacementMap $RepositoryRoots $OutputFolders $PackagedNames
    Update-PathlessJsonContainer $source $replacements
    $json = ConvertTo-Json -InputObject $source -Depth 32
    $json = $json -replace "`r`n", "`n"
    [IO.File]::WriteAllText($DestinationPath, $json + "`n", [Text.UTF8Encoding]::new($false))
    return (Get-Content -Raw -Encoding UTF8 -LiteralPath $DestinationPath | ConvertFrom-Json)
}

$recordBuilderPath = [string]$buildRecord.builder.path
# A prebuilt DLL's record names the checkout it was built in; the surface receipt names this one.
$repositoryRoots = @((Split-Path -Parent (Split-Path -Parent $recordBuilderPath)), $root)
$outputFolders = @((Split-Path -Parent $buildAssembly), $buildDirectory)
$packagedNames = @{
    $buildAssembly = $assemblyName
    $buildRecordPath = 'RWP_PRODUCT_BUILD_RECORD.json'
    $surfacePath = 'RWP_PRODUCT_SURFACE_RECEIPT.json'
}
$publicBuildRecordPath = Join-Path $packageDirectory 'RWP_PRODUCT_BUILD_RECORD.json'
$publicSurfacePath = Join-Path $packageDirectory 'RWP_PRODUCT_SURFACE_RECEIPT.json'
$packagedBuildRecord = New-PathlessRecord $buildRecordPath $publicBuildRecordPath $repositoryRoots $outputFolders $packagedNames
$packagedSurface = New-PathlessRecord $surfacePath $publicSurfacePath $repositoryRoots $outputFolders $packagedNames
foreach ($field in @('outputSha256','profile','status','role','sourceSet','pairQaMutationsEnabled','transactionOutcomeEvidenceEnabled')) {
    if ([string]$packagedBuildRecord.$field -cne [string]$buildRecord.$field) { throw "Pathless build record changed field: $field" }
}
foreach ($field in @('assemblySha256','profile','status','expectedSurfaceCount','actualSurfaceCount','surfaceManifestSha256')) {
    if ([string]$packagedSurface.$field -cne [string]$surface.$field) { throw "Pathless surface receipt changed field: $field" }
}
if ([string]$packagedBuildRecord.output -cne $assemblyName -or [string]$packagedSurface.assemblyPath -cne $assemblyName -or
    [string]$packagedSurface.buildRecord -cne 'RWP_PRODUCT_BUILD_RECORD.json') { throw 'A pathless record names a file that is not in the package.' }

$escapedAssembly = [Security.SecurityElement]::Escape($assemblyName)
$manifestText = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>Word Importer</Name>
    <Assembly>$escapedAssembly</Assembly>
    <AddInId>$($identity.addinId)</AddInId>
    <FullClassName>RevitWordImporter.Revit.RwpApplication</FullClassName>
    <VendorId>RWP</VendorId>
    <VendorDescription>Word Importer for Revit $($identity.revitYear)</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
[IO.File]::WriteAllText($manifest, $manifestText, [Text.UTF8Encoding]::new($false))

$manifestDocument = New-Object Xml.XmlDocument
$manifestDocument.XmlResolver = $null
$manifestDocument.Load($manifest)
$addIns = @($manifestDocument.SelectNodes('/RevitAddIns/AddIn'))
if ($addIns.Count -ne 1) { throw 'Product manifest must contain exactly one AddIn.' }
$addIn = $addIns[0]
if ($addIn.Name -cne 'Word Importer' -or $addIn.VendorDescription -cne ('Word Importer for Revit ' + $identity.revitYear) -or $addIn.Type -cne 'Application' -or $addIn.FullClassName -cne 'RevitWordImporter.Revit.RwpApplication' -or $addIn.AddInId -cne $identity.addinId -or $addIn.VendorId -cne 'RWP') { throw 'Product manifest identity does not match the locked product contract.' }
$manifestTextForbid = Get-Content -Raw -Encoding UTF8 -LiteralPath $manifest
if ($manifestTextForbid -match '(?i)DBApplication|AvailabilityClassName|IExternalCommandAvailability|ribbon.*availability|availability.*ribbon') { throw 'Product manifest contains a forbidden DBApplication or availability declaration.' }
$manifestAssembly = [IO.Path]::GetFullPath((Join-Path $packageDirectory ([Net.WebUtility]::HtmlDecode([string]$addIn.Assembly))))
if ($manifestAssembly -ine [IO.Path]::GetFullPath($assembly)) { throw 'Product manifest assembly path does not bind to the inspected ProductLocked DLL.' }
if ((Get-Sha256 $manifestAssembly) -cne $assemblyHash) { throw 'Product manifest assembly hash differs from the inspected ProductLocked DLL.' }

$allowedManagedDlls = @($assemblyName) + $dependencyNames
$managedDlls = @(Get-ChildItem -LiteralPath $packageDirectory -Filter '*.dll' -File | Select-Object -ExpandProperty Name)
foreach ($dllName in $managedDlls) { if ($allowedManagedDlls -notcontains $dllName) { throw "Release candidate contains an unexpected managed DLL: $dllName" } }
$addinFiles = @(Get-ChildItem -LiteralPath $packageDirectory -Filter '*.addin' -File)
if ($addinFiles.Count -ne 1 -or $addinFiles[0].Name -ne 'RevitWordImporter.v1.1.addin') { throw 'Release candidate contains an unexpected add-in manifest set.' }

$inventory = @(
    ('Word Importer ' + $identity.productVersion + ' for Autodesk Revit ' + $identity.revitYear + ' - build record')
    ('Version: ' + $identity.productVersion)
    ('Built UTC: ' + [DateTime]::UtcNow.ToString('o'))
    'Scope: RWP_V1_1_USER_GUIDE.md lists the models Word Importer can change'
    'Contents: the product add-in and its installer only; no test builds'
    ('Default install root: ' + $identity.productInstallRoot + '\v' + $identity.productVersion)
    'Product surface receipt: RWP_PRODUCT_SURFACE_RECEIPT.json'
    ('Product DLL origin: ' + $productOrigin)
    ('Product assembly identity: ' + [Reflection.AssemblyName]::GetAssemblyName($assembly).FullName)
    ''
)
$inventoryFiles = @(
    $assembly
    (Join-Path $packageDirectory 'DocumentFormat.OpenXml.dll')
    (Join-Path $packageDirectory 'DocumentFormat.OpenXml.Framework.dll')
    (Join-Path $packageDirectory 'RWP_TextFrame_AnchorTopLeft.rfa')
    $manifest
    (Join-Path $packageDirectory 'Install-RWP-v1.1.ps1')
    (Join-Path $packageDirectory 'Uninstall-RWP-v1.1.ps1')
    (Join-Path $packageDirectory 'RWP_V1_1_INSTALL_README.md')
    (Join-Path $packageDirectory 'RWP_V1_1_USER_GUIDE.md')
    (Join-Path $packageDirectory 'RWP_PRODUCT_BUILD_RECORD.json')
    (Join-Path $packageDirectory 'RWP_PRODUCT_SURFACE_RECEIPT.json')
    (Join-Path $packageDirectory 'LICENSE')
    (Join-Path $packageDirectory 'THIRD-PARTY-NOTICES.txt')
)
foreach ($path in $inventoryFiles) {
    Assert-Exists $path 'Release candidate file'
    $inventory += ((Split-Path -Leaf $path) + ' | SHA-256 ' + (Get-Sha256 $path))
}
$recordPath = Join-Path $packageDirectory 'RWP_V11_RELEASE_BUILD.txt'
[IO.File]::WriteAllText($recordPath, ($inventory -join [Environment]::NewLine) + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))

$textExtensions = @('.json','.txt','.addin','.md','.ps1')
$leaks = New-Object System.Collections.Generic.List[string]
$rootVariants = @($root, $root.Replace('\','/'), (ConvertTo-Json $root).Trim('"'))
$profileVariants = @($env:USERPROFILE, $env:USERPROFILE.Replace('\','/'), (ConvertTo-Json $env:USERPROFILE).Trim('"'))
foreach ($file in Get-ChildItem -LiteralPath $packageDirectory -File -Recurse) {
    if ($textExtensions -notcontains $file.Extension.ToLowerInvariant() -and $file.Name -cne 'LICENSE') { continue }
    $text = [IO.File]::ReadAllText($file.FullName, [Text.Encoding]::UTF8)
    # Any user's folder counts, not only the current user's: a prebuilt record can name another one.
    if ($text -match '(?i)\b[A-Z]:[\\/]+Users[\\/]') { $leaks.Add($file.Name); continue }
    foreach ($variant in @($rootVariants + $profileVariants)) {
        if (-not [String]::IsNullOrWhiteSpace($variant) -and $text.IndexOf($variant,[StringComparison]::OrdinalIgnoreCase) -ge 0) { $leaks.Add($file.Name); break }
    }
}
if ($leaks.Count -gt 0) { throw ('Private path remains in package text: ' + (($leaks | Select-Object -Unique) -join ', ')) }

if (Test-Path -LiteralPath $zipPath) { throw "Refusing to overwrite release candidate archive: $zipPath" }
Compress-Archive -LiteralPath $packageDirectory -DestinationPath $zipPath -CompressionLevel Optimal

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $dllEntries = @($zip.Entries | Where-Object { $_.FullName.Replace('\', '/') -match ('(^|/)' + [regex]::Escape($assemblyName) + '$') })
    if ($dllEntries.Count -ne 1) { throw 'Release candidate ZIP does not contain exactly one ProductLocked DLL.' }
    $stream = $dllEntries[0].Open()
    $memory = New-Object IO.MemoryStream
    try { $stream.CopyTo($memory); $packagedDllBytes = $memory.ToArray() } finally { $memory.Dispose(); $stream.Dispose() }
    $manifestEntries = @($zip.Entries | Where-Object { $_.FullName.Replace('\', '/') -match '(^|/)RevitWordImporter\.v1\.1\.addin$' })
    if ($manifestEntries.Count -ne 1) { throw 'Release candidate ZIP does not contain exactly one Product manifest.' }
} finally { $zip.Dispose() }
$packagedHash = ([Security.Cryptography.SHA256]::Create().ComputeHash($packagedDllBytes) | ForEach-Object { $_.ToString('x2') }) -join ''
if ($packagedHash -cne $assemblyHash) { throw 'Release candidate ZIP DLL hash does not match the inspected ProductLocked DLL.' }
$zipHash = Get-Sha256 $zipPath
if (Test-Path -LiteralPath $zipHashPath) { throw "Refusing to overwrite release candidate hash sidecar: $zipHashPath" }
[IO.File]::WriteAllText($zipHashPath, "$zipHash  $([IO.Path]::GetFileName($zipPath))`n", [Text.UTF8Encoding]::new($false))

Write-Host "Built Word Importer $($identity.productVersion) release candidate: $packageDirectory"
Write-Host "Archive: $zipPath"
Write-Host "Archive SHA-256: $zipHash"
Write-Host "Product DLL SHA-256: $assemblyHash"
Write-Host "Install command: powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$packageDirectory\Install-RWP-v1.1.ps1`" -Revit2024InstallDir `"$Revit2024InstallDir`""
