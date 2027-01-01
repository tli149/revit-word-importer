[CmdletBinding()]
param(
    # Left empty when not given: the default depends on $productVersion, which is set in the body
    # below, and a parameter default cannot read a variable that the body sets.
    [string]$InstallRoot,
    [string]$AddinsDirectory = (Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2024'),
    [switch]$RemoveInstalledFiles
)

$ErrorActionPreference = 'Stop'

# The version of this package. build/product-identity.json (productVersion) is the source; this
# one copy lets the uninstaller run alone on a customer machine, and tools/Run-Tooling-Tests.ps1
# (T2) checks that it matches. Everything below that names a version is built from it.
$productVersion = '1.6.0'
$assemblyFileName = 'RevitWordImporter.v' + $productVersion + '.dll'
# The folder that holds one v<version> folder per installed version. It is never removed as a
# whole (see Get-RemovalRefusal), because the other versions' rollback trees and evidence live in it.
$productRoot = Join-Path $env:LOCALAPPDATA 'RWP\RevitWordImporter'
if (-not $PSBoundParameters.ContainsKey('InstallRoot')) {
    $InstallRoot = Join-Path $productRoot ('v' + $productVersion)
}

# Full path without trailing separators, so that 'C:\x\' and 'C:\x' compare as the same folder.
# GetFullPath alone keeps the trailing separator, and the installer's record keeps whichever
# spelling its -InstallRoot had.
function Get-ComparablePath([string]$Path) {
    return [IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
}

# DLLs of other versions in Folder (and below it with -Recurse). A rollback may have restored the
# same product ID to another version, and a directory that holds a DLL of another version holds
# that version's tree, which this uninstaller must preserve.
function Get-OtherVersionDlls([string]$Folder, [string]$DllName, [switch]$Recurse) {
    return @(Get-ChildItem -LiteralPath $Folder -File -Force -Recurse:$Recurse |
        Where-Object { $_.Name -like 'RevitWordImporter.v*.dll' -and $_.Name -ine $DllName })
}

# The first link or junction (reparse point) that makes a recursive removal of Folder unsafe, as
# its path, or $null when there is none. A removal that goes through a link can reach a folder
# that no path check saw, so these count: Folder itself, every existing folder above it up to the
# drive root (a junction there makes another path name the same folder), and every file and folder
# below it. The folders below are walked by hand because Get-ChildItem -Recurse enters a junction
# in Windows PowerShell 5.1, and a link is only looked at here, never entered. A reparse point
# that cannot be told apart from a link (a cloud placeholder, for example) counts as a link.
function Get-FirstLinkOnRemovalPath([string]$Folder) {
    $reparse = [IO.FileAttributes]::ReparsePoint
    $folderInfo = New-Object IO.DirectoryInfo ([IO.Path]::GetFullPath($Folder))
    for ($ancestor = $folderInfo; $null -ne $ancestor; $ancestor = $ancestor.Parent) {
        if ($ancestor.Exists -and ($ancestor.Attributes -band $reparse) -ne 0) { return $ancestor.FullName }
    }
    $pending = New-Object 'System.Collections.Generic.Stack[IO.DirectoryInfo]'
    $pending.Push($folderInfo)
    while ($pending.Count -gt 0) {
        foreach ($entry in $pending.Pop().GetFileSystemInfos()) {
            if (($entry.Attributes -band $reparse) -ne 0) { return $entry.FullName }
            if ($entry -is [IO.DirectoryInfo]) { $pending.Push($entry) }
        }
    }
    return $null
}

# The reason Folder may not be removed recursively, or $null when it is this version's own
# installation and nothing else. The caller runs it before the manifest is removed, so that a
# refusal leaves the manifest and the files as they were.
function Get-RemovalRefusal([string]$Folder, [string]$ProductRoot, [string]$DllName) {
    $folderComparable = Get-ComparablePath $Folder

    # The folder that holds all versions, and every folder above it, would take other versions'
    # trees and evidence along. Being inside the default location is not a reason to remove a
    # folder; only the install record below is.
    $productRootComparable = Get-ComparablePath $ProductRoot
    if ($productRootComparable -ieq $folderComparable -or
        $productRootComparable.StartsWith($folderComparable + '\', [StringComparison]::OrdinalIgnoreCase)) {
        return "Refusing to remove the folder that holds all RWP versions, or a folder above it: $Folder"
    }

    # The installer writes this record into its install root, and this version's DLL next to it.
    # The record must name exactly this folder; a longer path that merely starts with it is not a match.
    $recordPath = Join-Path $Folder 'RWP_V11_INSTALLATION.txt'
    if (-not (Test-Path -LiteralPath $recordPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath (Join-Path $Folder $DllName) -PathType Leaf)) {
        return "Refusing to recursively remove a folder that does not hold both RWP_V11_INSTALLATION.txt and ${DllName}: $Folder"
    }
    $recordText = [string](Get-Content -Raw -Encoding UTF8 -LiteralPath $recordPath)
    $recordedRoots = @($recordText -split '\r?\n' |
        Where-Object { $_.StartsWith('Install root: ', [StringComparison]::Ordinal) } |
        ForEach-Object { $_.Substring('Install root: '.Length).TrimEnd('\', '/') })
    if ($recordedRoots.Count -ne 1 -or $recordedRoots[0] -ine $folderComparable) {
        return "Refusing to recursively remove a folder whose RWP_V11_INSTALLATION.txt does not name it as the install root: $Folder"
    }

    # The checks above compare paths as text. A link on the way makes a path that passed them name
    # another folder (the folder that holds all versions, through a junction above this one), and a
    # link inside the folder makes the removal reach what the link points to. This runs before the
    # search below, which would enter a link.
    try {
        $link = Get-FirstLinkOnRemovalPath $Folder
    } catch {
        return "Refusing to recursively remove a folder that could not be checked for links or junctions ($($_.Exception.Message)): $Folder"
    }
    if ($link) {
        return "Refusing to recursively remove a folder that is, contains, or sits below a link or junction ($link): $Folder"
    }

    # The check on the folder's own files runs earlier and does not look into subfolders, but a
    # recursive removal reaches every other version's tree below this folder.
    try {
        $otherVersionDllsBelow = @(Get-OtherVersionDlls $Folder $DllName -Recurse)
    } catch {
        return "Refusing to recursively remove a folder that could not be searched for the DLL of another version ($($_.Exception.Message)): $Folder"
    }
    if ($otherVersionDllsBelow.Count -gt 0) {
        return "Refusing to recursively remove a folder that holds the DLL of another version below it ($($otherVersionDllsBelow[0].FullName)): $Folder"
    }
    return $null
}

if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
    throw 'Close Revit before uninstalling Word Importer.'
}

$installRootFull = [IO.Path]::GetFullPath($InstallRoot)
$targetManifest = Join-Path ([IO.Path]::GetFullPath($AddinsDirectory)) 'RevitWordImporter.v1.1.addin'
$productId = '6D3BB86F-00A0-442C-9B65-D5BFAB0BFAE1'

# This uninstaller may remove only its own version's registration and must preserve the other
# versions' trees, so a directory that holds a DLL of another version is left alone.
$otherVersionDlls = @()
if (Test-Path -LiteralPath $installRootFull -PathType Container) {
    $otherVersionDlls = @(Get-OtherVersionDlls $installRootFull $assemblyFileName)
}
if ($otherVersionDlls.Count -gt 0) {
    throw "Refusing to touch a directory containing the DLL of another version ($($otherVersionDlls[0].Name)): $installRootFull"
}
$manifestExists = Test-Path -LiteralPath $targetManifest
if ($manifestExists) {
    [xml]$manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath $targetManifest
    $entries = @($manifest.RevitAddIns.AddIn)
    $expectedAssembly = Join-Path $installRootFull $assemblyFileName
    if ($entries.Count -ne 1 -or [string]$entries[0].AddInId -ine $productId -or
        [IO.Path]::GetFullPath([string]$entries[0].Assembly) -ine $expectedAssembly) {
        throw "Refusing to remove a different version or unrelated manifest: $targetManifest"
    }
}

# Every check that can refuse the removal of the files runs here, before the manifest is removed,
# so that a refused removal does not leave the registration gone and the files in place.
$removeFiles = $RemoveInstalledFiles -and (Test-Path -LiteralPath $installRootFull)
if ($removeFiles) {
    $removalRefusal = Get-RemovalRefusal $installRootFull $productRoot $assemblyFileName
    if ($removalRefusal) { throw $removalRefusal }
}

if ($manifestExists) {
    Remove-Item -LiteralPath $targetManifest -Force
    Write-Host "Removed manifest: $targetManifest"
}

if ($removeFiles) {
    Remove-Item -LiteralPath $installRootFull -Recurse -Force
    Write-Host "Removed installed files and local evidence: $installRootFull"
} elseif (Test-Path -LiteralPath $installRootFull) {
    Write-Host "Installed files and evidence were preserved: $installRootFull"
    Write-Host 'Run again with -RemoveInstalledFiles to remove them.'
}

Write-Host ('Word Importer ' + $productVersion + ' uninstallation completed.')
