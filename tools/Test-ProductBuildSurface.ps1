[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$AssemblyPath,
    [Parameter(Mandatory = $true)][string]$Profile,
    [Parameter(Mandatory = $true)][string]$BuildRecord,
    [string]$Revit2024InstallDir,
    [string]$FailureDirectory,
    [string]$ResultPath
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'lib\RwpCommon.psm1') -Force
$Revit2024InstallDir = Resolve-RwpRevitInstallDir $Revit2024InstallDir
$root = Split-Path -Parent $PSScriptRoot
$runId = [Guid]::NewGuid().ToString('N')
if ([String]::IsNullOrWhiteSpace($FailureDirectory)) { $FailureDirectory = Join-Path $root '.tmp\RWP-SurfaceFailures' }

function Resolve-RepoPath([string]$Relative) { return [IO.Path]::GetFullPath((Join-Path $root ($Relative -replace '/', '\'))) }
function Get-CanonicalRelativeSource([string]$Value) {
    if ([String]::IsNullOrWhiteSpace($Value)) { return '' }
    return ([string]$Value).Replace('\', '/').TrimStart('./')
}
function Get-Array([object]$Value) {
    if ($null -eq $Value) { return @() }
    return @($Value)
}
function Get-CanonicalParameterType([Reflection.ParameterInfo]$Parameter) {
    $typeName = [string]$Parameter.ParameterType.FullName
    if ($Parameter.ParameterType.IsByRef) { return $typeName.Replace('&', '@') }
    return $typeName
}
function Test-ForbiddenMemberSpec([Reflection.MemberInfo]$Member, [string]$TypeName, [string]$Spec) {
    $open = $Spec.IndexOf('(')
    if ($open -lt 0) { return ([string]$Member.DeclaringType.FullName + '.' + [string]$Member.Name) -ceq $Spec }
    if (-not $Spec.EndsWith(')')) { return $false }
    $prefix = $Spec.Substring(0, $open)
    $expectedTypeAndName = $prefix
    $actualTypeAndName = [string]$Member.DeclaringType.FullName + '.' + [string]$Member.Name
    if ($actualTypeAndName -cne $expectedTypeAndName) { return $false }
    if ($Member.MemberType -ne [Reflection.MemberTypes]::Method -and $Member.MemberType -ne [Reflection.MemberTypes]::Constructor) { return $false }
    $parameterText = $Spec.Substring($open + 1, $Spec.Length - $open - 2)
    $expectedParameters = @()
    if (-not [String]::IsNullOrWhiteSpace($parameterText)) { $expectedParameters = @($parameterText -split ',' | ForEach-Object { $_.Trim().Replace('&', '@') }) }
    $actualParameters = @($Member.GetParameters() | ForEach-Object { Get-CanonicalParameterType $_ })
    if ($expectedParameters.Count -ne $actualParameters.Count) { return $false }
    for ($index = 0; $index -lt $expectedParameters.Count; $index++) {
        if ($expectedParameters[$index] -cne $actualParameters[$index]) { return $false }
    }
    return $true
}
function Find-MemberSpec([Type[]]$Types, [string]$Spec) {
    foreach ($type in @($Types)) {
        foreach ($member in @($type.GetMembers([Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::NonPublic -bor [Reflection.BindingFlags]::Instance -bor [Reflection.BindingFlags]::Static -bor [Reflection.BindingFlags]::DeclaredOnly))) {
            if (Test-ForbiddenMemberSpec $member $type.FullName $Spec) { return $member }
        }
    }
    return $null
}
function Add-Failure([string]$Stage, [string]$Message, [object]$Details) {
    if (-not (Test-Path -LiteralPath $FailureDirectory)) { New-Item -ItemType Directory -Path $FailureDirectory -Force | Out-Null }
    # -Profile is no longer limited by a ValidateSet, so keep it out of the file name unless it is plain.
    $path = Join-Path $FailureDirectory ("ProductSurfaceFailure-$($Profile -replace '[^A-Za-z0-9_.-]', '_')-$runId.json")
    $record = [ordered]@{ schema = 'RWP-PRODUCT-SURFACE-FAILURE/1'; runId = $runId; profile = $Profile; stage = $Stage; message = $Message; details = $Details; assemblyPath = $AssemblyPath; buildRecord = $BuildRecord; assemblySha256 = if (Test-Path -LiteralPath $AssemblyPath) { Get-Sha256 $AssemblyPath } else { $null }; utc = [DateTime]::UtcNow.ToString('o') }
    [IO.File]::WriteAllText($path, (($record | ConvertTo-Json -Depth 20) + [Environment]::NewLine), [Text.UTF8Encoding]::new($false))
    throw "$Message (diagnostic: $path)"
}

try {
    if (-not (Test-Path -LiteralPath $AssemblyPath -PathType Leaf)) { Add-Failure 'input' "Assembly does not exist: $AssemblyPath" $null }
    if (-not (Test-Path -LiteralPath $BuildRecord -PathType Leaf)) { Add-Failure 'input' "Build record does not exist: $BuildRecord" $null }
    $build = Get-Content -Raw -Encoding UTF8 -LiteralPath $BuildRecord | ConvertFrom-Json
    if ([string]$build.profile -cne $Profile) { Add-Failure 'provenance' "Build record profile mismatch: $($build.profile)" $null }
    $expectedBuildSymbols = @()
    $profilesPath = Join-Path $root 'build\source-sets\Profiles.json'
    $profilesSha256 = Get-Sha256 $profilesPath
    $profileJson = Get-Content -Raw -Encoding UTF8 -LiteralPath $profilesPath | ConvertFrom-Json
    # The profile list lives in Profiles.json; an unknown name still fails in stage 'profile'.
    # $profilesPath, $profilesSha256 and $profileJson stay: the QA surfaces and the receipt use them.
    try { $profileDefinition = Get-RwpBuildProfile $Profile } catch { Add-Failure 'profile' $_.Exception.Message $null }
    if ([string]$build.role -cne [string]$profileDefinition.role) { Add-Failure 'provenance' 'Build record role differs from authoritative profile.' ([pscustomobject]@{ expected = [string]$profileDefinition.role; actual = [string]$build.role }) }
    if ([string]$build.status -cne 'COMPILED') { Add-Failure 'provenance' 'Build record is not a completed compiled record.' ([pscustomobject]@{ expected = 'COMPILED'; actual = [string]$build.status }) }
    $capabilityProperty = $profileDefinition.PSObject.Properties | Where-Object Name -ceq 'productEvidenceCapabilityEnabled'
    if ($null -eq $capabilityProperty) { Add-Failure 'provenance' 'Authoritative profile does not declare the independent product evidence capability.' $Profile }
    $expectedProductEvidenceCapability = if ($null -eq $capabilityProperty) { $false } else { [bool]$capabilityProperty.Value }
    $buildCapabilityProperty = $build.PSObject.Properties | Where-Object Name -ceq 'productEvidenceCapabilityEnabled'
    if ($null -eq $buildCapabilityProperty) { Add-Failure 'provenance' 'Build record does not carry the independent product evidence capability.' $Profile }
    $actualBuildEvidenceCapability = if ($null -eq $buildCapabilityProperty) { $false } else { [bool]$buildCapabilityProperty.Value }
    if ($actualBuildEvidenceCapability -ne $expectedProductEvidenceCapability) {
        Add-Failure 'provenance' 'Build record product evidence capability differs from authoritative profile.' ([pscustomobject]@{ expected = $expectedProductEvidenceCapability; actual = $actualBuildEvidenceCapability })
    }
    $expectedBuildSymbols = @($profileDefinition.symbols | ForEach-Object { [string]$_ } | Sort-Object -Unique)
    $actualBuildSymbols = @($build.symbols | ForEach-Object { [string]$_ } | Sort-Object -Unique)
    if (($actualBuildSymbols -join ';') -cne ($expectedBuildSymbols -join ';')) { Add-Failure 'provenance' 'Build record symbols differ from authoritative profile.' ([pscustomobject]@{ expected = $expectedBuildSymbols; actual = $actualBuildSymbols }) }
    $recordOutput = [IO.Path]::GetFullPath([string]$build.output)
    $actualOutput = [IO.Path]::GetFullPath((Resolve-Path -LiteralPath $AssemblyPath).Path)
    if ($recordOutput -cne $actualOutput) { Add-Failure 'provenance' 'Build record output path does not identify the inspected assembly.' ([pscustomobject]@{ expected = $recordOutput; actual = $actualOutput }) }
    $hash = Get-Sha256 $AssemblyPath
    if ([string]$build.outputSha256 -cne $hash) { Add-Failure 'provenance' 'Build record output SHA-256 does not match the inspected assembly.' ([pscustomobject]@{ expected = [string]$build.outputSha256; actual = $hash }) }
    if ([int64]$build.outputBytes -ne [int64](Get-Item -LiteralPath $AssemblyPath).Length) { Add-Failure 'provenance' 'Build record output byte count does not match the inspected assembly.' ([pscustomobject]@{ expected = $build.outputBytes; actual = (Get-Item -LiteralPath $AssemblyPath).Length }) }
    if ($null -eq $build.builder -or [String]::IsNullOrWhiteSpace([string]$build.builder.path) -or -not (Test-Path -LiteralPath ([string]$build.builder.path) -PathType Leaf)) { Add-Failure 'provenance' 'Build record does not identify its builder script.' $null }
    if ((Get-Sha256 ([string]$build.builder.path)) -cne [string]$build.builder.sha256) { Add-Failure 'provenance' 'Builder script changed after compilation.' $build.builder }
    if ($null -eq $build.surfaceChecker -or [String]::IsNullOrWhiteSpace([string]$build.surfaceChecker.path) -or -not (Test-Path -LiteralPath ([string]$build.surfaceChecker.path) -PathType Leaf)) { Add-Failure 'provenance' 'Build record does not identify its surface checker.' $null }
    if ((Get-Sha256 ([string]$build.surfaceChecker.path)) -cne [string]$build.surfaceChecker.sha256) { Add-Failure 'provenance' 'Surface checker changed after compilation.' $build.surfaceChecker }

    $expectedSourceSetName = [string]$profileDefinition.sourceSet
    if ([string]$build.sourceSet -cne $expectedSourceSetName) {
        Add-Failure 'inputs' 'Build record source set does not match the authoritative profile.' ([pscustomobject]@{ expected = $expectedSourceSetName; actual = [string]$build.sourceSet })
    }
    $sourceSetPath = Resolve-RepoPath (Join-Path 'build/source-sets' $expectedSourceSetName)
    if (-not (Test-Path -LiteralPath $sourceSetPath -PathType Leaf)) { Add-Failure 'inputs' "Authoritative source set is missing: $sourceSetPath" $null }
    $sourceSetSha256 = Get-Sha256 $sourceSetPath
    if ($sourceSetSha256 -cne [string]$build.sourceSetSha256 -or $sourceSetSha256 -cne [string]$build.sourceSetSha256After) {
        Add-Failure 'inputs' 'Source-set SHA-256 is missing or changed between compile input and post-compile record.' ([pscustomobject]@{ expected = $sourceSetSha256; before = [string]$build.sourceSetSha256; after = [string]$build.sourceSetSha256After })
    }
    $authoritativeSourceSet = Get-Content -Raw -Encoding UTF8 -LiteralPath $sourceSetPath | ConvertFrom-Json
    $expectedSourcePaths = @($authoritativeSourceSet.files | ForEach-Object { Get-CanonicalRelativeSource ('src/RevitWordImporter/' + [string]$_) })
    $recordedRows = Get-Array $build.sources
    $recordedSourcePaths = @($recordedRows | ForEach-Object { Get-CanonicalRelativeSource ([string]$_.path) })
    $sourceDiff = Get-ExactSetDifference $expectedSourcePaths $recordedSourcePaths
    if ($sourceDiff.missing.Count -gt 0 -or $sourceDiff.unexpected.Count -gt 0 -or $recordedRows.Count -ne $expectedSourcePaths.Count) {
        Add-Failure 'inputs' 'Build record source rows do not exactly match the authoritative profile source list.' $sourceDiff
    }
    $postRows = Get-Array $build.sourcesPost
    if ($postRows.Count -ne $expectedSourcePaths.Count) {
        Add-Failure 'inputs' 'Build record does not contain a complete post-compile source hash list.' ([pscustomobject]@{ expectedCount = $expectedSourcePaths.Count; actualCount = $postRows.Count })
    }
    $rowByPath = @{}
    foreach ($row in $recordedRows) {
        $pathKey = Get-CanonicalRelativeSource ([string]$row.path)
        if ($rowByPath.ContainsKey($pathKey)) { Add-Failure 'inputs' "Duplicate source row in build record: $pathKey" $null }
        $rowByPath[$pathKey] = $row
    }
    $postByPath = @{}
    foreach ($row in $postRows) {
        $pathKey = Get-CanonicalRelativeSource ([string]$row.path)
        if ($postByPath.ContainsKey($pathKey)) { Add-Failure 'inputs' "Duplicate post-compile source row in build record: $pathKey" $null }
        $postByPath[$pathKey] = $row
    }
    foreach ($relative in $expectedSourcePaths) {
        $fullSource = Resolve-RepoPath $relative
        if (-not (Test-Path -LiteralPath $fullSource -PathType Leaf)) { Add-Failure 'inputs' "Authoritative source disappeared: $relative" $null }
        $item = Get-Item -LiteralPath $fullSource
        $currentHash = Get-Sha256 $fullSource
        $before = $rowByPath[$relative]
        $after = $postByPath[$relative]
        if ($null -eq $before -or [int64]$before.bytes -ne [int64]$item.Length -or [string]$before.sha256 -cne $currentHash) {
            Add-Failure 'inputs' "Current source differs from the recorded compile input: $relative" ([pscustomobject]@{ currentBytes = $item.Length; currentSha256 = $currentHash; recordedBytes = if ($null -eq $before) { $null } else { $before.bytes }; recordedSha256 = if ($null -eq $before) { $null } else { $before.sha256 } })
        }
        if ($null -eq $after -or [int64]$after.bytes -ne [int64]$item.Length -or [string]$after.sha256 -cne $currentHash) {
            Add-Failure 'inputs' "Current source differs from the recorded post-compile input: $relative" ([pscustomobject]@{ currentBytes = $item.Length; currentSha256 = $currentHash; recordedBytes = if ($null -eq $after) { $null } else { $after.bytes }; recordedSha256 = if ($null -eq $after) { $null } else { $after.sha256 } })
        }
    }

    $surfaceEntries = @()
    $surfaceManifestPath = $profilesPath
    $surfaceManifestSha256 = $profilesSha256
    $exclusionsManifestPath = $null
    $exclusionsManifestSha256 = $null
    if ($Profile -eq 'ProductLocked') {
        $surfaceManifestPath = Resolve-RepoPath 'build/surfaces/Product.entrypoints.json'
        $surfaceManifestSha256 = Get-Sha256 $surfaceManifestPath
        $exclusionsManifestPath = Resolve-RepoPath 'build/surfaces/Product.exclusions.json'
        $exclusionsManifestSha256 = Get-Sha256 $exclusionsManifestPath
        $surfaceJson = Get-Content -Raw -Encoding UTF8 -LiteralPath $surfaceManifestPath | ConvertFrom-Json
        $surfaceEntries = @($surfaceJson.entries)
    } else {
        $surfaceName = [string]$profileDefinition.surface
        $surfaceEntries = @($profileJson.surfaces.PSObject.Properties | Where-Object Name -eq $surfaceName | ForEach-Object Value)
        if ($surfaceEntries.Count -eq 0) { Add-Failure 'profile' "Missing expected QA surface: $surfaceName" $null }
        if ($surfaceName -ne 'QA.ordinary') {
            $surfaceEntries = @(($profileJson.surfaces.PSObject.Properties | Where-Object Name -eq 'QA.ordinary' | ForEach-Object Value) + $surfaceEntries)
        }
    }
    $expectedKeys = @($surfaceEntries | ForEach-Object { [string]$_.kind + '|' + [string]$_.type } | Sort-Object -Unique)

    $resolving = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $resolver = [System.ResolveEventHandler]{
        param($sender, $eventArgs)
        $name = $null
        try { $name = (New-Object Reflection.AssemblyName($eventArgs.Name)).Name } catch { return $null }
        if (-not $resolving.Add($name)) { return $null }
        try {
            foreach ($directory in @((Split-Path -Parent $actualOutput), $Revit2024InstallDir)) {
                $candidate = Join-Path $directory ($name + '.dll')
                if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                    try { return [Reflection.Assembly]::ReflectionOnlyLoadFrom($candidate) } catch { }
                }
            }
            try { return [Reflection.Assembly]::ReflectionOnlyLoad($eventArgs.Name) } catch { return $null }
        } finally { [void]$resolving.Remove($name) }
    }
    [AppDomain]::CurrentDomain.add_ReflectionOnlyAssemblyResolve($resolver)
    try {
        $revitApiAssembly = [Reflection.Assembly]::ReflectionOnlyLoadFrom((Join-Path $Revit2024InstallDir 'RevitAPI.dll'))
        $revitUiAssembly = [Reflection.Assembly]::ReflectionOnlyLoadFrom((Join-Path $Revit2024InstallDir 'RevitAPIUI.dll'))
        $assembly = [Reflection.Assembly]::ReflectionOnlyLoadFrom($actualOutput)
        if ([IO.Path]::GetFullPath($assembly.Location) -cne $actualOutput) { Add-Failure 'metadata' 'Reflection-only loader returned a different assembly location.' $assembly.Location }
        try { $types = @($assembly.GetTypes()) } catch {
            $loaderMessages = New-Object System.Collections.Generic.List[string]
            $exception = $_.Exception
            while ($null -ne $exception) {
                if ($exception.PSObject.Properties.Name -contains 'LoaderExceptions' -and $null -ne $exception.LoaderExceptions) {
                    foreach ($loaderException in @($exception.LoaderExceptions)) { [void]$loaderMessages.Add([string]$loaderException) }
                }
                $exception = $exception.InnerException
            }
            Add-Failure 'metadata' "Reflection-only type load failed: $($_.Exception.Message)" ([pscustomobject]@{ loaderExceptions = @($loaderMessages); assembly = $actualOutput })
        }
        $interfaceNames = @{
            'IExternalApplication' = 'Autodesk.Revit.UI.IExternalApplication'
            'IExternalCommand' = 'Autodesk.Revit.UI.IExternalCommand'
            'IExternalDBApplication' = 'Autodesk.Revit.DB.IExternalDBApplication'
            'IExternalCommandAvailability' = 'Autodesk.Revit.UI.IExternalCommandAvailability'
        }
        $interfaceTypes = @{
            'IExternalApplication' = $revitUiAssembly.GetType($interfaceNames['IExternalApplication'], $true, $false)
            'IExternalCommand' = $revitUiAssembly.GetType($interfaceNames['IExternalCommand'], $true, $false)
            'IExternalDBApplication' = $revitApiAssembly.GetType($interfaceNames['IExternalDBApplication'], $true, $false)
            'IExternalCommandAvailability' = $revitUiAssembly.GetType($interfaceNames['IExternalCommandAvailability'], $true, $false)
        }
        $actualKeys = New-Object System.Collections.Generic.List[string]
        foreach ($type in $types) {
            if (-not ($type.IsPublic -or ($type.IsNested -and $type.IsNestedPublic))) { continue }
            foreach ($kind in $interfaceNames.Keys) {
                $expectedInterface = $interfaceTypes[$kind]
                $implemented = @($type.GetInterfaces() | Where-Object { $_.FullName -ceq $expectedInterface.FullName -and $_.Assembly.FullName -ceq $expectedInterface.Assembly.FullName })
                if ($implemented.Count -gt 0) { [void]$actualKeys.Add($kind + '|' + $type.FullName) }
            }
        }
        $actualSorted = @($actualKeys | Sort-Object -Unique)
        $surfaceDiff = Get-ExactSetDifference $expectedKeys $actualSorted
        if ($surfaceDiff.missing.Count -gt 0 -or $surfaceDiff.unexpected.Count -gt 0) {
            Add-Failure 'PS02' 'Compiled public Revit entrypoint surface differs from the independent expected set.' ([pscustomobject]@{ missing = $surfaceDiff.missing; unexpected = $surfaceDiff.unexpected; expected = $expectedKeys; actual = $actualSorted })
        }

        if ($Profile -eq 'ProductLocked') {
            $requiredProductTypes = @(
                'RevitWordImporter.Revit.FrameReflowUpdater',
                'RevitWordImporter.Revit.LinkLifecycleService',
                'RevitWordImporter.Revit.LinkRenderCore',
                'RevitWordImporter.Revit.LinkRefreshService',
                'RevitWordImporter.Revit.RefreshEvidence',
                'RevitWordImporter.Revit.LinkLifecycleEvidence',
                'RevitWordImporter.Revit.Phase1ArtifactWriter',
                'RevitWordImporter.Docx.StableDocxSnapshotService',
                'RevitWordImporter.Revit.ManagedFrameRepository',
                'RevitWordImporter.Revit.NativeLayoutRenderer',
                'RevitWordImporter.Revit.WorksharingSafetyGate',
                'RevitWordImporter.Core.EvidenceOutcomePolicy',
                'RevitWordImporter.Revit.OperationEvidenceReceiptRepository',
                'RevitWordImporter.Revit.OperationEvidenceSession',
                'RevitWordImporter.Revit.OperationEvidenceJournal'
            )
            $typeNameSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
            foreach ($type in @($types)) { [void]$typeNameSet.Add([string]$type.FullName) }
            $missingProductTypes = @($requiredProductTypes | Where-Object { -not $typeNameSet.Contains($_) })
            if ($missingProductTypes.Count -gt 0) { Add-Failure 'PS05' 'Product assembly is missing a required shared implementation type.' $missingProductTypes }
        }

        $allMembers = @()
        foreach ($type in @($types)) {
            $allMembers += @($type.GetMembers([Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::NonPublic -bor [Reflection.BindingFlags]::Instance -bor [Reflection.BindingFlags]::Static -bor [Reflection.BindingFlags]::DeclaredOnly))
        }

        if ($Profile -eq 'ProductLocked') {
            $exclusions = Get-Content -Raw -Encoding UTF8 -LiteralPath $exclusionsManifestPath | ConvertFrom-Json
            $typeNames = @($types | ForEach-Object FullName)
            $forbiddenTypeHits = @($exclusions.forbiddenTypes | Where-Object { $typeNames -contains [string]$_ })
            if ($forbiddenTypeHits.Count -gt 0) { Add-Failure 'PS03' 'Product assembly contains a type from the independent QA deny set.' $forbiddenTypeHits }
            foreach ($spec in @($exclusions.forbiddenMembers | ForEach-Object { [string]$_ })) {
                $hit = @($allMembers | Where-Object { Test-ForbiddenMemberSpec $_ $_.DeclaringType.FullName $spec })
                if ($hit.Count -gt 0) { Add-Failure 'PS03' 'Product assembly contains a forbidden QA member.' $spec }
            }
            foreach ($member in @($allMembers | Where-Object { $_.DeclaringType.FullName -eq 'RevitWordImporter.Docx.StableDocxSnapshotService' -and $_.MemberType -eq [Reflection.MemberTypes]::Method })) {
                if (@($member.GetParameters() | Where-Object { $_.ParameterType.FullName -eq 'System.Action' }).Count -gt 0) { Add-Failure 'PS03' 'Product StableDocxSnapshotService contains an Action callback member.' $member.ToString() }
            }
        } else {
            $requiredQaMembers = @(
                'RevitWordImporter.Revit.PlaceManagedFrameCommand.RenderFailureInjectionHook',
                'RevitWordImporter.Revit.PlaceManagedFrameCommand.OnRenderedBeforeBaseline()',
                'RevitWordImporter.Revit.Phase1ArtifactWriter.WriteFault',
                'RevitWordImporter.Revit.Phase1ArtifactWriter.OnBeforeWrite(System.String)',
                'RevitWordImporter.Revit.LinkRenderCore.SourceReadFault',
                'RevitWordImporter.Revit.LinkRenderCore.OnBeforeSourceRead(System.String)',
                'RevitWordImporter.Revit.LinkLifecycleService.InjectFailureStage',
                'RevitWordImporter.Revit.LinkLifecycleService.SourceReadFault',
                'RevitWordImporter.Revit.LinkLifecycleService.OnMutationApplied(System.String)',
                'RevitWordImporter.Revit.LinkLifecycleService.OnBeforeSourceRead(System.String)',
                'RevitWordImporter.Docx.StableDocxSnapshotService.Capture(System.String,System.Action)',
                'RevitWordImporter.Docx.StableDocxSnapshotService.AfterReadForTests',
                'RevitWordImporter.Docx.StableDocxSnapshotService.OnSourceBytesRead()'
            )
            foreach ($spec in $requiredQaMembers) {
                if ($null -eq (Find-MemberSpec ([Type[]]$types) $spec)) { Add-Failure 'PS05' 'QA assembly is missing a required compiled test hook member.' $spec }
            }
            $pendingSpec = 'RevitWordImporter.Revit.Phase1ArtifactWriter.WriteWithArchive(System.String,System.String,System.String,System.Boolean,System.String@)'
            $pendingMember = Find-MemberSpec ([Type[]]$types) $pendingSpec
            if ($Profile -eq 'PairQa') {
                if ($null -eq $pendingMember) { Add-Failure 'PS05' 'Pair QA assembly is missing the compiled pending-evidence overload.' $pendingSpec }
            } elseif ($null -ne $pendingMember) {
                Add-Failure 'PS05' 'Ordinary QA assembly contains the Pair-only pending-evidence overload.' $pendingSpec
            }
        }

        $buildInfo = $assembly.GetType('RevitWordImporter.Revit.WorksharingBuildInfo', $false, $false)
        if ($null -eq $buildInfo) { Add-Failure 'PS04' 'WorksharingBuildInfo type is absent.' $null }
        $flagValues = @{}
        foreach ($flagName in @('PairQaMutationsEnabled', 'TransactionOutcomeEvidenceEnabled')) {
            $field = $buildInfo.GetField($flagName, [Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::NonPublic -bor [Reflection.BindingFlags]::Static)
            if ($null -eq $field -or -not $field.IsInitOnly -or $field.IsLiteral -or $field.FieldType.FullName -ne 'System.Boolean') { Add-Failure 'PS04' "Build flag is not static readonly Boolean: $flagName" $null }
            $flagValues[$flagName] = $null
        }
        $cctor = $buildInfo.TypeInitializer
        $il = if ($null -eq $cctor -or $null -eq $cctor.GetMethodBody()) { @() } else { @($cctor.GetMethodBody().GetILAsByteArray()) }
        $pendingConstant = $null
        $seenWrites = @{}
        $offset = 0
        $returned = $false
        while ($offset -lt $il.Count) {
            if ($returned) { Add-Failure 'PS04' 'Build flag .cctor contains trailing instructions after ret.' $il }
            $opcode = [int]$il[$offset]; $offset++
            if ($opcode -eq 0x00) { continue }
            if ($opcode -eq 0x15) { if ($null -ne $pendingConstant) { Add-Failure 'PS04' 'Build flag initializer pushes more than one value before a store.' $il }; $pendingConstant = -1; continue }
            if ($opcode -ge 0x16 -and $opcode -le 0x1E) { if ($null -ne $pendingConstant) { Add-Failure 'PS04' 'Build flag initializer pushes more than one value before a store.' $il }; $pendingConstant = $opcode - 0x16; continue }
            if ($opcode -eq 0x1F) { if ($null -ne $pendingConstant) { Add-Failure 'PS04' 'Build flag initializer pushes more than one value before a store.' $il }; if ($offset -ge $il.Count) { Add-Failure 'PS04' 'Truncated ldc.i4 initializer.' $il }; $pendingConstant = [sbyte]$il[$offset]; $offset++; continue }
            if ($opcode -eq 0x20) { if ($null -ne $pendingConstant) { Add-Failure 'PS04' 'Build flag initializer pushes more than one value before a store.' $il }; if ($offset + 3 -ge $il.Count) { Add-Failure 'PS04' 'Truncated ldc.i4 initializer.' $il }; $pendingConstant = [BitConverter]::ToInt32($il, $offset); $offset += 4; continue }
            if ($opcode -eq 0x80) {
                if ($offset + 3 -ge $il.Count) { Add-Failure 'PS04' 'Truncated stsfld initializer.' $il }
                $token = [BitConverter]::ToUInt32($il, $offset); $offset += 4
                $targetName = $null
                foreach ($flagName in @('PairQaMutationsEnabled', 'TransactionOutcomeEvidenceEnabled')) {
                    $field = $buildInfo.GetField($flagName, [Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::NonPublic -bor [Reflection.BindingFlags]::Static)
                    if ($field.MetadataToken -eq $token) {
                        $targetName = $flagName
                        if ($null -eq $pendingConstant -or ($pendingConstant -ne 0 -and $pendingConstant -ne 1)) { Add-Failure 'PS04' 'Build flag initializer writes a non-constant value.' $flagName }
                        if ($seenWrites.ContainsKey($flagName)) { Add-Failure 'PS04' 'Build flag initializer writes a readonly flag more than once.' $flagName }
                        $flagValues[$flagName] = [bool]($pendingConstant -eq 1); $seenWrites[$flagName] = $true
                        $pendingConstant = $null
                    }
                }
                if ($null -eq $targetName) { Add-Failure 'PS04' 'Build flag initializer writes an unknown static field.' ([pscustomobject]@{ token = $token; il = $il }) }
                continue
            }
            if ($opcode -eq 0x2A) {
                if ($null -ne $pendingConstant) { Add-Failure 'PS04' 'Build flag initializer leaves a constant on the evaluation stack.' $il }
                $returned = $true
                continue
            }
            Add-Failure 'PS04' 'Build flag .cctor contains an unexpected opcode; initializer was not executed.' ([pscustomobject]@{ offset = $offset - 1; opcode = ('0x{0:X2}' -f $opcode); il = $il })
        }
        if ($il.Count -gt 0 -and -not $returned) { Add-Failure 'PS04' 'Build flag .cctor has no terminating ret.' $il }
        $expectedPair = [bool]$profileDefinition.pairQaMutationsEnabled
        $expectedOutcome = [bool]$profileDefinition.transactionOutcomeEvidenceEnabled
        foreach ($flagName in @('PairQaMutationsEnabled', 'TransactionOutcomeEvidenceEnabled')) {
            $expected = if ($flagName -eq 'PairQaMutationsEnabled') { $expectedPair } else { $expectedOutcome }
            $actual = $flagValues[$flagName]
            if ($null -eq $actual) { $actual = $false }
            if ([bool]$actual -ne $expected) { Add-Failure 'PS04' "Compiled build flag differs from profile: $flagName" ([pscustomobject]@{ expected = $expected; actual = $actual; il = $il }) }
        }
        $modeField = $buildInfo.GetField('Mode', [Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::NonPublic -bor [Reflection.BindingFlags]::Static)
        if ($null -eq $modeField -or -not $modeField.IsLiteral -or [string]$modeField.GetRawConstantValue() -cne [string]$profileDefinition.mode) { Add-Failure 'PS04' 'Compiled WorksharingBuildInfo.Mode differs from profile.' $null }

        $evidencePolicy = $assembly.GetType('RevitWordImporter.Core.EvidenceOutcomePolicy', $false, $false)
        if ($null -eq $evidencePolicy) { Add-Failure 'PS04' 'EvidenceOutcomePolicy type is absent.' $null }
        $capabilityField = if ($null -eq $evidencePolicy) { $null } else { $evidencePolicy.GetField('ProductEvidenceCapabilityEnabled', [Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::NonPublic -bor [Reflection.BindingFlags]::Static) }
        if ($null -eq $capabilityField -or -not $capabilityField.IsLiteral -or $capabilityField.FieldType.FullName -ne 'System.Boolean') {
            Add-Failure 'PS04' 'Product evidence capability is not an internal constant Boolean.' $null
        }
        $actualProductEvidenceCapability = if ($null -eq $capabilityField) { $false } else { [bool]$capabilityField.GetRawConstantValue() }
        if ($actualProductEvidenceCapability -ne $expectedProductEvidenceCapability) {
            Add-Failure 'PS04' 'Compiled product evidence capability differs from profile.' ([pscustomobject]@{ expected = $expectedProductEvidenceCapability; actual = $actualProductEvidenceCapability })
        }
    } finally {
        [AppDomain]::CurrentDomain.remove_ReflectionOnlyAssemblyResolve($resolver)
    }
    if ([String]::IsNullOrWhiteSpace($ResultPath)) { $ResultPath = $AssemblyPath + '.surface.json' }
    $resultPath = [IO.Path]::GetFullPath($ResultPath)
    $result = [ordered]@{
        schema = 'RWP-PRODUCT-SURFACE-RESULT/2'
        runId = $runId
        profile = $Profile
        assemblyPath = $actualOutput
        assemblySha256 = $hash
        buildRecord = [IO.Path]::GetFullPath($BuildRecord)
        builder = $build.builder
        surfaceChecker = [pscustomobject]@{ path = $PSCommandPath; sha256 = Get-Sha256 $PSCommandPath }
        sourceSet = $expectedSourceSetName
        sourceSetSha256 = $sourceSetSha256
        profilesManifest = $profilesPath
        profilesManifestSha256 = $profilesSha256
        surfaceManifest = $surfaceManifestPath
        surfaceManifestSha256 = $surfaceManifestSha256
        exclusionsManifest = $exclusionsManifestPath
        exclusionsManifestSha256 = $exclusionsManifestSha256
        expectedSurface = @($expectedKeys)
        actualSurface = @($actualSorted)
        expectedSurfaceCount = $expectedKeys.Count
        actualSurfaceCount = $actualSorted.Count
        observedFlags = [ordered]@{ PairQaMutationsEnabled = [bool]$(if ($null -eq $flagValues['PairQaMutationsEnabled']) { $false } else { $flagValues['PairQaMutationsEnabled'] }); TransactionOutcomeEvidenceEnabled = [bool]$(if ($null -eq $flagValues['TransactionOutcomeEvidenceEnabled']) { $false } else { $flagValues['TransactionOutcomeEvidenceEnabled'] }); ProductEvidenceCapabilityEnabled = $actualProductEvidenceCapability }
        mode = [string]$modeField.GetRawConstantValue()
        status = 'PASS'
        utc = [DateTime]::UtcNow.ToString('o')
    }
    if (Test-Path -LiteralPath $resultPath) { Add-Failure 'output' "Refusing to overwrite existing surface result: $resultPath" $null }
    [IO.File]::WriteAllText($resultPath, (($result | ConvertTo-Json -Depth 10) + [Environment]::NewLine), [Text.UTF8Encoding]::new($false))
    Write-Host "Compiled surface PASS: $actualOutput"
} catch {
    if ($_.Exception.Message -notmatch 'diagnostic:') { Add-Failure 'unhandled' $_.Exception.Message $null }
    throw
}
