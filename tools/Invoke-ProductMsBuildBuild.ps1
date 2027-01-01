[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $CompileInputsPath,
    [Parameter(Mandatory = $true)]
    [string] $OutputDirectory,
    [Parameter(Mandatory = $true)]
    [string] $OutputFileName,
    [string] $Revit2024InstallDir,
    [string] $Configuration = 'MSBuild',
    [string] $BuildProfile = 'ProductLocked',
    [string] $DefineConstants = ''
)

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$sourceRoot = [IO.Path]::GetFullPath((Join-Path $root 'src\RevitWordImporter'))
$manifestPath = [IO.Path]::GetFullPath((Join-Path $root 'build\source-sets\Product.sources.json'))
$buildScript = Join-Path $PSScriptRoot 'Build-Phase0.ps1'
$moduleRoot = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\Modules'
if ((Test-Path -LiteralPath $moduleRoot -PathType Container) -and (($env:PSModulePath -split ';') -notcontains $moduleRoot)) {
    $env:PSModulePath = if ([String]::IsNullOrWhiteSpace($env:PSModulePath)) { $moduleRoot } else { $moduleRoot + ';' + $env:PSModulePath }
}
$env:PSModuleAutoloadingPreference = 'All'
$utilityModule = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1'
if (Test-Path -LiteralPath $utilityModule -PathType Leaf) {
    Import-Module -Name $utilityModule -Force -ErrorAction Stop
}
if (-not (Get-Command Get-FileHash -ErrorAction SilentlyContinue)) {
    throw 'Windows PowerShell Microsoft.PowerShell.Utility could not provide Get-FileHash.'
}
Import-Module (Join-Path $PSScriptRoot 'lib\RwpCommon.psm1') -Force
$Revit2024InstallDir = Resolve-RwpRevitInstallDir $Revit2024InstallDir

function Get-RelativeSourcePath {
    param([string] $Path)
    $full = [IO.Path]::GetFullPath($Path)
    $prefix = $sourceRoot.TrimEnd('\') + '\'
    if (-not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "MSBuild Compile item escapes the Product source root: $Path"
    }
    return $full.Substring($prefix.Length).Replace('\', '/')
}

if ($BuildProfile -cne 'ProductLocked') {
    throw "MSBuild Product project refuses BuildProfile '$BuildProfile'; only ProductLocked is allowed."
}

$symbols = @()
if (-not [String]::IsNullOrWhiteSpace($DefineConstants)) {
    $symbols = @($DefineConstants -split '[;,\s]+' | Where-Object { -not [String]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim() } | Sort-Object -Unique)
}
if ($symbols.Count -gt 0) {
    throw "MSBuild Product project refuses DefineConstants [$($symbols -join ', ')]; ProductLocked requires an empty symbol set."
}

if (-not (Test-Path -LiteralPath $CompileInputsPath -PathType Leaf)) {
    throw "MSBuild did not emit its evaluated Compile list: $CompileInputsPath"
}
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
    throw "Authoritative Product source manifest is missing: $manifestPath"
}

$manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath $manifestPath | ConvertFrom-Json
$expected = @($manifest.files | ForEach-Object { [string] $_ })
$compileItems = @(Get-Content -Encoding UTF8 -LiteralPath $CompileInputsPath | Where-Object { -not [String]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim().Trim('"') })
if ($compileItems.Count -eq 0) {
    throw 'MSBuild evaluated Compile list is empty.'
}

$actual = New-Object System.Collections.Generic.List[string]
$seen = @{}
foreach ($item in $compileItems) {
    $relative = Get-RelativeSourcePath $item
    $key = $relative.ToLowerInvariant()
    if ($seen.ContainsKey($key)) {
        throw "MSBuild evaluated Compile list contains a case-insensitive duplicate: $relative"
    }
    $seen[$key] = $true
    [void] $actual.Add($relative)
}
Assert-ExactSet $expected @($actual) 'MSBuild evaluated Compile set against Product.sources.json'

foreach ($relative in $expected) {
    $full = Join-Path $sourceRoot ($relative -replace '/', '\')
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        throw "Product source manifest names a missing file: $relative"
    }
}

if (-not (Test-Path -LiteralPath $buildScript -PathType Leaf)) {
    throw "Product builder is missing: $buildScript"
}

# Build/Rebuild intentionally use the same authoritative csc/profile/surface path as
# Build-Phase0. The MSBuild project validates its evaluated IDE mirror above, then
# delegates compilation so it cannot become a second source or symbol authority.
& $buildScript `
    -Profile ProductLocked `
    -Revit2024InstallDir $Revit2024InstallDir `
    -Configuration $Configuration `
    -OutputDirectory $OutputDirectory `
    -OutputFileName $OutputFileName
if ($LASTEXITCODE -ne 0) {
    throw "Product builder returned exit code $LASTEXITCODE for MSBuild delegation."
}

$output = [IO.Path]::GetFullPath((Join-Path $OutputDirectory $OutputFileName))
if (-not (Test-Path -LiteralPath $output -PathType Leaf)) {
    throw "Product builder completed without its requested MSBuild output: $output"
}
Write-Host "MSBuild ProductLocked delegation completed: $output"
