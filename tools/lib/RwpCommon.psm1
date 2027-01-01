# Shared helpers for the core tools under tools/ (roadmap stage 1).
#
# Why a module and not a dot-sourced .ps1: a dot-sourced file runs in the caller's scope and
# can silently overwrite the caller's variables. A module exposes only the functions listed in
# Export-ModuleMember at the bottom and keeps everything else private.
#
# Why almost no state: tools/Run-V11-Phase5-Tests.ps1 runs Run-V11-Phase4-Tests.ps1 in the same
# process, and both import this module with -Force. Anything that changes per call would leak
# between those runs, so the only state is the repository root, which is fixed by where this
# file lives. Everything else arrives as a parameter.
#
# Scripts under deployment/ are copied to customer machines and must run alone. They must not
# import this module.
Set-StrictMode -Version 2.0

# tools/lib -> tools -> repository root. Deriving it from this file's own location means every
# caller resolves relative paths against the same root, wherever the process was started.
$script:RepositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..')).TrimEnd('\')

# The hash is computed over a file stream instead of with Get-FileHash. When MSBuild starts a
# PowerShell child process, Get-FileHash can be missing because Microsoft.PowerShell.Utility is
# not on the module path (see the workaround at the top of tools/Invoke-ProductMsBuildBuild.ps1),
# and a stream needs nothing beyond .NET. The output is the same lowercase hex string.
function Get-Sha256 {
    param([Parameter(Mandatory = $true)][string]$Path)
    $algorithm = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($Path)
    try { return ([BitConverter]::ToString($algorithm.ComputeHash($stream)) -replace '-', '').ToLowerInvariant() }
    finally { $stream.Dispose(); $algorithm.Dispose() }
}

# Both sets are ordinal (case-sensitive): a path that differs only by case is a different
# entry here, because the source-set manifests are compared byte for byte. Sorting is for a
# stable message only.
function Get-ExactSetDifference {
    param(
        [Parameter(Mandatory = $true)][AllowNull()][AllowEmptyCollection()][AllowEmptyString()][string[]]$Expected,
        [Parameter(Mandatory = $true)][AllowNull()][AllowEmptyCollection()][AllowEmptyString()][string[]]$Actual
    )
    $expectedSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    $actualSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($item in @($Expected)) { [void]$expectedSet.Add([string]$item) }
    foreach ($item in @($Actual)) { [void]$actualSet.Add([string]$item) }
    return [pscustomobject]@{
        missing = @($expectedSet | Where-Object { -not $actualSet.Contains($_) } | Sort-Object)
        unexpected = @($actualSet | Where-Object { -not $expectedSet.Contains($_) } | Sort-Object)
    }
}

function Assert-ExactSet {
    param(
        [Parameter(Mandatory = $true)][AllowNull()][AllowEmptyCollection()][AllowEmptyString()][string[]]$Expected,
        [Parameter(Mandatory = $true)][AllowNull()][AllowEmptyCollection()][AllowEmptyString()][string[]]$Actual,
        [Parameter(Mandatory = $true)][string]$Label
    )
    $difference = Get-ExactSetDifference -Expected $Expected -Actual $Actual
    if ($difference.missing.Count -gt 0 -or $difference.unexpected.Count -gt 0) {
        throw "${Label} mismatch. Missing: $($difference.missing -join ', '); Unexpected: $($difference.unexpected -join ', ')"
    }
}

# Walks from Path up to RequiredRoot and refuses a junction or symlink on the way. A reparse
# point could redirect a build input or output outside the tree that was checked.
function Assert-NoReparseAncestors {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$RequiredRoot
    )
    $rootFull = [IO.Path]::GetFullPath($RequiredRoot).TrimEnd('\')
    $candidate = [IO.Path]::GetFullPath($Path)
    while ($true) {
        $item = Get-Item -LiteralPath $candidate -ErrorAction Stop
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Reparse-point path is not allowed in build inputs/output ancestors: $candidate" }
        if ($candidate.TrimEnd('\') -ieq $rootFull) { return }
        $parent = Split-Path -Parent $candidate
        if ([String]::IsNullOrWhiteSpace($parent) -or $parent -ieq $candidate) { throw "Path does not terminate at required root: ${Path}" }
        $candidate = $parent
    }
}

# The test scripts collect every failed check and report them together, so a contract miss is
# appended to the caller's list instead of thrown. The list is passed by reference on purpose:
# the caller owns it and decides when to fail. The match is case-insensitive (the -notmatch
# default) because the accepted checks were written and approved that way.
function Assert-TextContract {
    param(
        [Parameter(Mandatory = $true)][AllowEmptyCollection()][System.Collections.Generic.List[string]]$Failures,
        [Parameter(Mandatory = $true)][string]$RelativePath,
        [Parameter(Mandatory = $true)][string]$Pattern,
        [Parameter(Mandatory = $true)][string]$Label
    )
    $path = Join-Path $script:RepositoryRoot $RelativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        $Failures.Add("Missing ${Label} file: $RelativePath")
        return
    }
    if ((Get-Content -Raw -Encoding UTF8 -LiteralPath $path) -notmatch $Pattern) {
        # The pattern is part of the message so a failed run says which text was expected.
        $Failures.Add("Missing ${Label} contract in $RelativePath (pattern: $Pattern)")
    }
}

# The counterpart of Assert-TextContract: the text must not appear. A missing file is a
# failure too, otherwise a renamed file would make every "absent" check pass vacuously.
function Assert-TextAbsent {
    param(
        [Parameter(Mandatory = $true)][AllowEmptyCollection()][System.Collections.Generic.List[string]]$Failures,
        [Parameter(Mandatory = $true)][string]$RelativePath,
        [Parameter(Mandatory = $true)][string]$Pattern,
        [Parameter(Mandatory = $true)][string]$Label
    )
    $path = Join-Path $script:RepositoryRoot $RelativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        $Failures.Add("Missing ${Label} file: $RelativePath")
        return
    }
    if ((Get-Content -Raw -Encoding UTF8 -LiteralPath $path) -match $Pattern) {
        $Failures.Add("${Label} check failed in $RelativePath. Rejected pattern remains: $Pattern")
    }
}

# build/source-sets/Profiles.json owns the list of build profiles; tools look a profile up here
# instead of keeping their own ValidateSet. The name must match exactly (case-sensitive), as in
# the compile builder, so a differently cased name cannot select another profile's definition.
function Get-RwpBuildProfile {
    param([Parameter(Mandatory = $true)][string]$Name)
    $all = @(Read-RwpProfileProperties)
    $found = @($all | Where-Object { $_.Name -ceq $Name })
    if ($found.Count -ne 1) {
        throw "Unknown build profile: ${Name}. Known profiles: $((@($all | ForEach-Object { $_.Name })) -join ', ')"
    }
    return $found[0].Value
}

# Not exported: the one place that reads Profiles.json, shared by the two lookups around it.
function Read-RwpProfileProperties {
    $profilePath = Join-Path $script:RepositoryRoot 'build\source-sets\Profiles.json'
    if (-not (Test-Path -LiteralPath $profilePath -PathType Leaf)) { throw "Missing authoritative build profile file: $profilePath" }
    $profiles = Get-Content -Raw -Encoding UTF8 -LiteralPath $profilePath | ConvertFrom-Json
    return @($profiles.profiles.PSObject.Properties)
}

# Build-Phase0.ps1 refuses a DefineConstants symbol that belongs to no profile, so a typo cannot
# compile quietly without the code it was meant to switch on. The set of known symbols is the
# union of what the profiles declare, which keeps a new profile's symbol from needing an edit in
# the builder. Sort-Object -Unique is the rule the builder applies to a profile's expected
# symbols, so both sides are ordered and de-duplicated the same way.
function Get-RwpKnownBuildSymbols {
    $symbols = New-Object System.Collections.Generic.List[string]
    foreach ($profileProperty in @(Read-RwpProfileProperties)) {
        $symbolProperty = $profileProperty.Value.PSObject.Properties['symbols']
        if ($null -eq $symbolProperty) { continue }
        foreach ($symbol in @($symbolProperty.Value)) { $symbols.Add([string]$symbol) }
    }
    return @($symbols | Sort-Object -Unique)
}

# build/product-identity.json owns the facts that name the product on a machine (add-in id,
# Revit year, default Revit install folder, default install root, product version). The shape is
# checked on every read so a damaged file stops the tool instead of feeding a wrong value to a build.
# Path is a parameter only so the tool tests can point this at a temporary file.
function Get-RwpProductIdentity {
    param([string]$Path = (Join-Path $script:RepositoryRoot 'build\product-identity.json'))
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Missing product identity file: $Path" }
    try { $identity = Get-Content -Raw -Encoding UTF8 -LiteralPath $Path | ConvertFrom-Json }
    catch { throw "Product identity file is not valid JSON: $Path ($($_.Exception.Message))" }
    if ($null -eq $identity -or $identity -isnot [pscustomobject]) { throw "Product identity file does not hold a JSON object: $Path" }
    $expectedSchema = 'RWP-PRODUCT-IDENTITY/1'
    foreach ($name in @('schema', 'addinId', 'revitYear', 'revitDefaultInstallDir', 'productInstallRoot', 'productVersion')) {
        $property = $identity.PSObject.Properties[$name]
        if ($null -eq $property -or $property.Value -isnot [string] -or [String]::IsNullOrWhiteSpace($property.Value)) {
            throw "Product identity property '$name' is missing or is not a non-empty string: $Path"
        }
    }
    if ($identity.schema -cne $expectedSchema) { throw "Product identity schema is '$($identity.schema)' but '$expectedSchema' is required: $Path" }
    if ($identity.addinId -cnotmatch '^[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}$') {
        throw "Product identity addinId '$($identity.addinId)' is not an upper-case GUID: $Path"
    }
    if ($identity.revitYear -cnotmatch '^\d{4}$') { throw "Product identity revitYear '$($identity.revitYear)' is not a four-digit year: $Path" }
    # The version becomes part of package, DLL and folder names, so only digits and dots are allowed.
    # \z rather than $, because $ would also accept a trailing line break.
    if ($identity.productVersion -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+\z') { throw "Product identity productVersion '$($identity.productVersion)' is not three dot-separated numbers such as 1.2.1: $Path" }
    return $identity
}

# Git writes diagnostics to stderr for expected misses (such as an optional absent tree).
# Capturing both streams in one result keeps Windows PowerShell's native-command error policy
# from turning a caller-controlled nonzero exit code into an exception.
# Callers pass their own -Revit2024InstallDir through, empty when the user gave none. The
# default lives in the product identity file only, so no script carries a copy of it.
function Resolve-RwpRevitInstallDir {
    param([Parameter(Position = 0)][AllowNull()][AllowEmptyString()][string]$Value)
    if (-not [String]::IsNullOrWhiteSpace($Value)) { return $Value }
    return (Get-RwpProductIdentity).revitDefaultInstallDir
}

# The checker is run in a separate Windows PowerShell 5.1 process by its absolute path: it loads
# assemblies in the reflection-only context, which must not share a process with the caller, and
# a bare "powershell.exe" would depend on PATH.
function Invoke-ProductSurfaceCheck {
    param(
        [Parameter(Mandatory = $true)][string]$AssemblyPath,
        [Parameter(Mandatory = $true)][string]$Profile,
        [Parameter(Mandatory = $true)][string]$BuildRecord,
        [Parameter(Mandatory = $true)][string]$Revit2024InstallDir,
        [Parameter(Mandatory = $true)][string]$ResultPath
    )
    $checker = Join-Path $script:RepositoryRoot 'tools\Test-ProductBuildSurface.ps1'
    $powershell51 = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
    if (-not (Test-Path -LiteralPath $powershell51 -PathType Leaf)) { throw "Windows PowerShell 5.1 was not found: $powershell51" }
    & $powershell51 -NoProfile -ExecutionPolicy Bypass -File $checker -AssemblyPath $AssemblyPath -Profile $Profile -BuildRecord $BuildRecord -Revit2024InstallDir $Revit2024InstallDir -ResultPath $ResultPath
    if ($LASTEXITCODE -ne 0) { throw "Compiled output surface checker failed with exit code $LASTEXITCODE." }
}

Export-ModuleMember -Function @(
    'Get-Sha256'
    'Get-ExactSetDifference'
    'Assert-ExactSet'
    'Assert-NoReparseAncestors'
    'Assert-TextContract'
    'Assert-TextAbsent'
    'Get-RwpBuildProfile'
    'Get-RwpKnownBuildSymbols'
    'Get-RwpProductIdentity'
    'Resolve-RwpRevitInstallDir'
    'Invoke-ProductSurfaceCheck'
)
