$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$outputDirectory = Join-Path $env:TEMP 'rwp-phase0-core-smoke'
$output = Join-Path $outputDirectory 'CoreCompileSmoke.exe'
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null

& $csc /nologo /target:exe /out:$output `
    (Join-Path $root 'src\RevitWordImporter\Docx\ListMarkerFormatter.cs') `
    (Join-Path $root 'src\RevitWordImporter\Revit\LayoutUnits.cs') `
    (Join-Path $root 'tests\CoreCompileSmoke\Program.cs')

& $output
