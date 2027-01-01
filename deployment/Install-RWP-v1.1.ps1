[CmdletBinding()]
param(
    [string]$Revit2024InstallDir = 'C:\Program Files\Autodesk\Revit 2024',
    # Left empty when not given: the default depends on $productVersion, which is set in the body
    # below, and a parameter default cannot read a variable that the body sets.
    [string]$InstallRoot,
    [string]$AddinsDirectory = (Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2024')
)

$ErrorActionPreference = 'Stop'

# The version of this package. build/product-identity.json (productVersion) is the source; this
# one copy lets the installer run alone on a customer machine, and tools/Run-Tooling-Tests.ps1
# (T2) checks that it matches. Everything below that names a version is built from it.
$productVersion = '1.6.0'
$assemblyFileName = 'RevitWordImporter.v' + $productVersion + '.dll'
$usesDefaultInstallRoot = -not $PSBoundParameters.ContainsKey('InstallRoot')
if ($usesDefaultInstallRoot) {
    $InstallRoot = Join-Path (Join-Path $env:LOCALAPPDATA 'RWP\RevitWordImporter') ('v' + $productVersion)
}

if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
    throw 'Close Revit before installing Word Importer.'
}

$revitExecutable = Join-Path $Revit2024InstallDir 'Revit.exe'
if (-not (Test-Path -LiteralPath $revitExecutable)) {
    throw "Autodesk Revit 2024 was not found at '$Revit2024InstallDir'. Pass -Revit2024InstallDir if Revit is installed elsewhere."
}

$packageDirectory = $PSScriptRoot
$requiredPackageFiles = @(
    $assemblyFileName
    'DocumentFormat.OpenXml.dll'
    'DocumentFormat.OpenXml.Framework.dll'
    'RWP_TextFrame_AnchorTopLeft.rfa'
    'RWP_V1_1_USER_GUIDE.md'
    'RWP_V11_RELEASE_BUILD.txt'
    'LICENSE'
    'THIRD-PARTY-NOTICES.txt'
)
foreach ($name in $requiredPackageFiles) {
    $path = Join-Path $packageDirectory $name
    if (-not (Test-Path -LiteralPath $path)) {
        throw "The release package is incomplete. Missing: $name"
    }
}

$installRootFull = [IO.Path]::GetFullPath($InstallRoot)
$addinsDirectoryFull = [IO.Path]::GetFullPath($AddinsDirectory)
$evidenceDirectory = Join-Path $installRootFull 'deployment\generated'
$testsDirectory = Join-Path $installRootFull 'tests'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '-' + [Guid]::NewGuid().ToString('N')
$backupDirectory = Join-Path $installRootFull ('manifest-backups\' + $runId)
$productId = '6D3BB86F-00A0-442C-9B65-D5BFAB0BFAE1'
# Keep the legacy Final QA identity explicit; other QA identities are detected
# through their namespace, including CR001, B04 and Pair QA registrations.
$legacyFinalQaId = '81A97702-5A31-4D37-A8D2-1F9329DE6AB2'
$targetManifest = Join-Path $addinsDirectoryFull 'RevitWordImporter.v1.1.addin'

function Get-Sha256([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Get-ManifestInventory([string]$Directory) {
    if (-not (Test-Path -LiteralPath $Directory)) { return }
    foreach ($item in @(Get-ChildItem -LiteralPath $Directory -Filter '*.addin' -File)) {
        [xml]$xml = Get-Content -LiteralPath $item.FullName -Raw -Encoding UTF8
        $entries = @($xml.RevitAddIns.AddIn)
        $ours = @($entries | Where-Object {
            [string]$_.AddInId -ieq $productId -or
            [string]$_.AddInId -ieq $legacyFinalQaId -or
            [string]$_.FullClassName -like 'RevitWordImporter.*'
        })
        if ($ours.Count -gt 0 -and $ours.Count -ne $entries.Count) {
            throw "Mixed RWP/other-vendor manifest requires manual resolution: $($item.FullName)"
        }
        [pscustomobject]@{ path = $item.FullName; sha256 = (Get-Sha256 $item.FullName); isRwp = ($ours.Count -gt 0) }
    }
}

# All conflict checks precede copying files or disabling registrations. A
# machine-wide or alternate-user registration is reported, never overwritten.
$scanDirectories = @($addinsDirectoryFull,
    [IO.Path]::GetFullPath((Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2024')),
    [IO.Path]::GetFullPath((Join-Path $env:ProgramData 'Autodesk\Revit\Addins\2024'))) | Select-Object -Unique
$inventory = @($scanDirectories | ForEach-Object { Get-ManifestInventory $_ })
$conflicts = @($inventory | Where-Object { $_.isRwp -and (Split-Path -Parent $_.path) -ine $addinsDirectoryFull })
if ($conflicts.Count -gt 0) { throw "Resolve RWP registrations outside the target Addins directory first: $($conflicts.path -join ', ')" }
if (@($inventory | Where-Object { $_.path -ieq $targetManifest -and -not $_.isRwp }).Count -gt 0) {
    throw "The target manifest belongs to another add-in: $targetManifest"
}
# A DLL of another version here means this directory holds that version's files, for example a
# rollback tree. They must be preserved, so this version goes into a directory of its own.
$otherVersionDlls = @()
if (Test-Path -LiteralPath $installRootFull -PathType Container) {
    $otherVersionDlls = @(Get-ChildItem -LiteralPath $installRootFull -File |
        Where-Object { $_.Name -like 'RevitWordImporter.v*.dll' -and $_.Name -ine $assemblyFileName })
}
if ($otherVersionDlls.Count -gt 0) {
    throw "Choose a separate v$productVersion installation directory; '$installRootFull' already holds files of another version ($($otherVersionDlls[0].Name)) that must be preserved."
}
# The uninstaller can remove the whole install root, so a folder that already holds someone's own
# files must not become one. An earlier installation is known by the record this installer writes.
if (-not $usesDefaultInstallRoot -and (Test-Path -LiteralPath $installRootFull) -and
    -not (Test-Path -LiteralPath (Join-Path $installRootFull 'RWP_V11_INSTALLATION.txt') -PathType Leaf) -and
    @(Get-ChildItem -LiteralPath $installRootFull -Force | Select-Object -First 1).Count -gt 0) {
    throw "Choose an empty or new folder for -InstallRoot; '$installRootFull' already holds other files."
}
$copyPlan = @()
foreach ($name in $requiredPackageFiles) {
    $destination = switch ($name) {
        'RWP_TextFrame_AnchorTopLeft.rfa' { Join-Path $testsDirectory $name }
        default { Join-Path $installRootFull $name }
    }
    $source = Join-Path $packageDirectory $name
    $hash = Get-Sha256 $source
    if ((Test-Path -LiteralPath $destination) -and (Get-Sha256 $destination) -cne $hash) {
        throw "Refusing to overwrite different installed bytes; select a fresh v$productVersion directory: $destination"
    }
    $copyPlan += [pscustomobject]@{ source = $source; destination = $destination; sha256 = $hash }
}
if (Test-Path -LiteralPath $backupDirectory) { throw "Manifest backup directory already exists: $backupDirectory" }

New-Item -ItemType Directory -Path $installRootFull -Force | Out-Null
New-Item -ItemType Directory -Path $evidenceDirectory -Force | Out-Null
New-Item -ItemType Directory -Path $testsDirectory -Force | Out-Null
New-Item -ItemType Directory -Path $addinsDirectoryFull -Force | Out-Null
New-Item -ItemType Directory -Path $backupDirectory -Force | Out-Null

foreach ($file in $copyPlan) {
    Copy-Item -LiteralPath $file.source -Destination $file.destination -Force
}

Get-ChildItem -LiteralPath $installRootFull -Recurse -File | Unblock-File -ErrorAction SilentlyContinue

foreach ($file in $copyPlan) {
    if ((Get-Sha256 $file.source) -cne $file.sha256 -or (Get-Sha256 $file.destination) -cne $file.sha256) {
        throw "Installed file verification failed before manifest switch: $($file.destination)"
    }
}
$backups = @()
foreach ($item in @($inventory | Where-Object isRwp)) {
    if ((Get-Sha256 $item.path) -cne $item.sha256) { throw "Manifest changed since preflight: $($item.path)" }
    $backup = Join-Path $backupDirectory ([IO.Path]::GetFileName($item.path))
    Copy-Item -LiteralPath $item.path -Destination $backup
    if ((Get-Sha256 $backup) -cne $item.sha256) { throw "Manifest backup hash mismatch: $backup" }
    $backups += [pscustomobject]@{ original = $item.path; backup = $backup; sha256 = $item.sha256; disabled = ($item.path + '.' + $runId + '.disabled') }
}
[IO.File]::WriteAllText((Join-Path $backupDirectory 'manifest-backups.json'), (ConvertTo-Json -InputObject @($backups) -Depth 5), [Text.UTF8Encoding]::new($false))
foreach ($item in $backups) {
    if ((Get-Sha256 $item.original) -cne $item.sha256) { throw "Manifest changed before disable: $($item.original)" }
    Move-Item -LiteralPath $item.original -Destination $item.disabled
    Write-Host "Disabled superseded RWP manifest: $($item.original)"
}

$assembly = Join-Path $installRootFull $assemblyFileName
$escapedAssembly = [Security.SecurityElement]::Escape($assembly)
$manifestText = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>Word Importer</Name>
    <Assembly>$escapedAssembly</Assembly>
    <AddInId>$productId</AddInId>
    <FullClassName>RevitWordImporter.Revit.RwpApplication</FullClassName>
    <VendorId>RWP</VendorId>
    <VendorDescription>Word Importer for Revit 2024</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
[IO.File]::WriteAllText($targetManifest, $manifestText, [Text.UTF8Encoding]::new($false))

$after = @($scanDirectories | ForEach-Object { Get-ManifestInventory $_ })
$activeProduct = @($after | Where-Object isRwp)
if ($activeProduct.Count -ne 1 -or $activeProduct[0].path -ine $targetManifest) { throw 'Expected exactly one active RWP product manifest after installation.' }
foreach ($item in @($inventory | Where-Object { -not $_.isRwp })) {
    if ((Get-Sha256 $item.path) -cne $item.sha256) { throw "Unrelated manifest changed: $($item.path)" }
}
[xml]$installedManifest = Get-Content -LiteralPath $targetManifest -Raw -Encoding UTF8
$installedAddIn = $installedManifest.RevitAddIns.AddIn
if ($installedAddIn.Name -cne 'Word Importer' -or $installedAddIn.AddInId -cne $productId -or
    $installedAddIn.FullClassName -cne 'RevitWordImporter.Revit.RwpApplication' -or $installedAddIn.VendorId -cne 'RWP' -or
    [IO.Path]::GetFullPath([string]$installedAddIn.Assembly) -ine $assembly) { throw 'Installed manifest identity or assembly binding differs.' }

$installRecord = @(
    ('Word Importer ' + $productVersion + ' installation')
    ('Installed UTC: ' + [DateTime]::UtcNow.ToString('o'))
    ('Install root: ' + $installRootFull)
    ('Manifest: ' + $targetManifest)
    ('Assembly: ' + $assembly)
    ('Evidence directory: ' + $evidenceDirectory)
    ('Product DLL SHA-256: ' + (Get-FileHash -Algorithm SHA256 -LiteralPath $assembly).Hash.ToLowerInvariant())
    ('Manifest SHA-256: ' + (Get-Sha256 $targetManifest))
    ('Manifest backups: ' + $backupDirectory)
    'Active RWP manifest count: 1'
) -join [Environment]::NewLine
[IO.File]::WriteAllText(
    (Join-Path $installRootFull 'RWP_V11_INSTALLATION.txt'),
    $installRecord + [Environment]::NewLine,
    [Text.UTF8Encoding]::new($false))

Write-Host ''
Write-Host ('Word Importer ' + $productVersion + ' installation completed.')
Write-Host "Install root: $installRootFull"
Write-Host "Manifest: $targetManifest"
Write-Host "Manifest backups: $backupDirectory"
Write-Host 'Start Revit 2024 and confirm the Word Importer ribbon with eight buttons appears.'
