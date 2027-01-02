. (Join-Path $PSScriptRoot '../workload/DevelopmentEnvironment.ps1')

# The manual package compiles the Host's runtime graph. Bootstrap and Setup
# are built separately by the shared packager against the actual payload.
$script:ManualTestHostProject = 'src/JueMingR.TerrariaHost/JueMingR.TerrariaHost.csproj'
$script:ManualTestRuntimeOutputs = [ordered]@{
    'JueMingR.TerrariaHost' = @('JueMingR.TerrariaHost.dll')
    'JueMingR.Platform' = @('JueMingR.Platform.dll')
    'JueMingR.Features' = @('JueMingR.Features.dll')
    'JueMingR.Infrastructure' = @('JueMingR.Infrastructure.dll')
    'JueMingR.PredictionWorker' = @('JueMingR.PredictionWorker.exe', 'JueMingR.PredictionWorker.exe.config')
}
function Get-ManualTestBuildArguments([string] $Root, [string] $Commit, [string] $BuildRoot) {
    return @('-p:Configuration=Release', '-p:Platform=x86', "-p:SourceRevisionId=$Commit",
        "-p:JueMingRBuildRoot=$BuildRoot", "-p:TerrariaReferencesDirectory=$(Join-Path $Root 'external/TerrariaRefs')",
        "-p:HarmonyReferencesDirectory=$(Join-Path $Root 'external/Harmony')", '-p:JueMingRAimLight=false',
        '-p:JueMingRBlueprintDiagnostic=false', '-p:JueMingRTargetGestureDiagnostic=false')
}

function Get-ManualTestProjectInputs([string] $Root, [string] $Commit, [string] $EvaluationRoot, [string[]] $Projects, [string[]] $ExtraArguments) {
    $arguments = @(Get-ManualTestBuildArguments $Root $Commit $EvaluationRoot) + $ExtraArguments
    $projectPaths = New-Object 'Collections.Generic.Queue[string]'
    foreach ($project in $Projects) { $projectPaths.Enqueue((Join-Path $Root $project)) }
    $seen = New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $paths = New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $localImports = New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $kinds = @('Compile', 'EmbeddedResource', 'ProjectReference', 'Reference', 'AdditionalFiles', 'Analyzer', 'Content', 'None')
    # MSBuildAllProjects can omit directory imports. Read the selected paths
    # directly, including overrides, and bind evaluated compiler options.
    $importProperties = @('DirectoryBuildPropsPath', 'DirectoryBuildTargetsPath', 'CustomBeforeMicrosoftCommonTargets', 'CustomAfterMicrosoftCommonTargets')
    $compilerProperties = @('DefineConstants', 'LangVersion', 'CodePage', 'Optimize', 'DebugType', 'DebugSymbols',
        'WarningLevel', 'TreatWarningsAsErrors', 'NoWarn', 'AllowUnsafeBlocks', 'CheckForOverflowUnderflow',
        'Deterministic', 'PathMap', 'TargetFrameworkRootPath', 'FrameworkPathOverride', 'CscToolPath', 'CscToolExe',
        'AssemblyName', 'AssemblyVersion', 'FileVersion', 'InformationalVersion', 'OutputType', 'MSBuildToolsPath', 'MSBuildVersion')
    $properties = @('MSBuildAllProjects', 'ApplicationIcon', 'AppConfig', 'TargetFramework', 'PlatformTarget') + $importProperties + $compilerProperties
    $rows = @(while ($projectPaths.Count) {
        $projectPath = $projectPaths.Dequeue()
        if (-not $seen.Add($projectPath)) { continue }
        [void]$paths.Add($projectPath)
        $json = @(Invoke-JmrDevelopmentCommand -Action { & dotnet.exe msbuild $projectPath -nologo @arguments ('-getItem:' + ($kinds -join ',')) ('-getProperty:' + ($properties -join ',')) })
        if ($LASTEXITCODE -ne 0) { throw ('Manual test MSBuild evaluation failed: ' + ($json -join ' ')) }
        $evaluation = ($json -join "`n") | ConvertFrom-Json
        if ($evaluation.Properties.TargetFramework -cne 'net472' -or $evaluation.Properties.PlatformTarget -cne 'x86') {
            throw 'The manual test build requires the ordinary net472/x86 product.'
        }
        $projectName = $projectPath.Replace($Root + '\', '').Replace('\', '/')
        foreach ($property in $compilerProperties) {
            'property:' + $projectName + ':' + $property + ':' + $evaluation.Properties.$property
        }
        $imports = @($evaluation.Properties.MSBuildAllProjects.Split(';', [StringSplitOptions]::RemoveEmptyEntries))
        $imports += @($importProperties | ForEach-Object { $evaluation.Properties.$_ })
        foreach ($path in $imports) {
            if ($path -and -not [IO.Path]::IsPathRooted($path)) { $path = Join-Path (Split-Path -Parent $projectPath) $path }
            if (-not [IO.File]::Exists($path)) { continue }
            $path = [IO.Path]::GetFullPath($path)
            [void]$paths.Add($path)
            if (-not $path.StartsWith($evaluation.Properties.MSBuildToolsPath + '\', [StringComparison]::OrdinalIgnoreCase)) {
                [void]$localImports.Add($path)
            }
        }
        foreach ($property in @('ApplicationIcon', 'AppConfig')) {
            $path = [string]$evaluation.Properties.$property
            if ($path) {
                if (-not [IO.Path]::IsPathRooted($path)) { $path = Join-Path (Split-Path -Parent $projectPath) $path }
                [void]$paths.Add([IO.Path]::GetFullPath($path))
            }
        }
        foreach ($kind in $kinds) {
            foreach ($item in $evaluation.Items.$kind) {
                if ($kind -eq 'None' -and $item.Filename + $item.Extension -ine 'App.config' -and
                    -not $item.PSObject.Properties['CopyToOutputDirectory']) { continue }
                $path = $item.FullPath
                if ($kind -eq 'Reference') {
                    if (-not $item.PSObject.Properties['HintPath']) { continue }
                    $path = [string]$item.HintPath
                    if (-not [IO.Path]::IsPathRooted($path)) { $path = Join-Path (Split-Path -Parent $projectPath) $path }
                    $path = [IO.Path]::GetFullPath($path)
                }
                # These resources are generated by the shared packager. Their
                # actual bytes are bound by the existing ZIP/Setup consumer.
                if ($path.StartsWith($EvaluationRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { continue }
                if ($kind -eq 'ProjectReference') { $projectPaths.Enqueue($path) }
                [void]$paths.Add($path)
                'item:' + $projectName + ':' + $kind + ':' + $path.Replace($Root + '\', '').Replace('\', '/')
            }
        }
    })
    foreach ($name in @('global.json', 'NuGet.Config', 'Directory.Packages.props')) {
        $path = Join-Path $Root $name
        if ([IO.File]::Exists($path)) { [void]$paths.Add($path) }
    }
    $rows += @(foreach ($path in $paths) {
        $name = $path.Replace($Root + '\', '').Replace('\', '/')
        $name + ':' + (Get-WorkloadFileHash -LiteralPath $path).Hash
    })
    # A custom Import can introduce target-time or nested sources the evaluated
    # item list cannot prove. Keep building that graph, without cache reuse.
    $unresolvedImport = $false
    foreach ($path in (@($seen) + @($localImports))) {
        [xml]$document = [IO.File]::ReadAllText($path)
        if ($document.SelectSingleNode('//*[local-name()="Import"]')) {
            $unresolvedImport = $true
            break
        }
    }
    return [pscustomobject]@{inputs=@($rows | Sort-Object -Unique); canReuse=(-not $unresolvedImport)}
}

function Get-ManualTestPackageInputs([string] $Root, [string] $Commit) {
    $sdk = [string](Invoke-JmrDevelopmentCommand -Action { & dotnet.exe --version })
    if ($LASTEXITCODE -ne 0 -or $sdk.Trim() -cne '10.0.203') { throw 'The locked .NET SDK 10.0.203 is unavailable.' }
    $evaluationRoot = Join-Path $Root 'artifacts\build\ManualTest\evaluation'
    $runtime = Get-ManualTestProjectInputs $Root $Commit $evaluationRoot @($script:ManualTestHostProject) @()
    $guard = 'scripts/workload/DevelopmentEnvironment.ps1'
    $compileInputs = @('manual-runtime-1', 'sdk:10.0.203;Release;net472;x86', ('commit:' + $Commit),
        ($guard + ':' + (Get-WorkloadFileHash -LiteralPath (Join-Path $Root $guard)).Hash)) + $runtime.inputs
    $packaging = Get-ManualTestProjectInputs $Root $Commit $evaluationRoot @(
        'src/JueMingR.Bootstrap/JueMingR.Bootstrap.csproj', 'src/JueMingR.Setup/JueMingR.Setup.csproj'
    ) @("-p:JueMingRBundleDirectory=$evaluationRoot\bundle", "-p:JueMingRSetupPayloadDirectory=$evaluationRoot\standard")
    $packageInputs = @($compileInputs) + $packaging.inputs
    $packageInputs += @(foreach ($name in @('THIRD-PARTY-NOTICES.md', 'external/Harmony/LICENSE',
        'eng/Harmony.baseline.json', 'eng/TerrariaReferences.baseline.json',
        'scripts/build-phase0s-validation-package.ps1', 'scripts/phase0s/ManualTestBuild.Support.ps1',
        'scripts/phase0s/PackageCleanup.Support.ps1', 'scripts/phase0s/TransientBuildCleanup.ps1',
        'scripts/workload/Workload.Cleanup.ps1',
        'scripts/TwoFileBundle.Support.ps1', 'scripts/verify-existing-package.ps1',
        'scripts/phase0s/PackageVerification.Support.ps1', 'scripts/phase0s/Phase0S.ScriptSupport.ps1')) {
        $name + ':' + (Get-WorkloadFileHash -LiteralPath (Join-Path $Root $name)).Hash
    })
    return [pscustomobject]@{
        compileInputs = $compileInputs
        packageInputs = $packageInputs
        compileFingerprint = Get-WorkloadHash $compileInputs
        packageFingerprint = Get-WorkloadHash $packageInputs
        canReuseRuntime = $runtime.canReuse
    }
}

function Get-ManualTestRuntimeOutputRows([string] $BuildRoot) {
    foreach ($project in $script:ManualTestRuntimeOutputs.Keys) {
        foreach ($name in $script:ManualTestRuntimeOutputs[$project]) {
            $relative = "bin/$project/x86/Release/net472/$name"
            $path = Join-Path $BuildRoot $relative
            if (-not (Test-Phase0SOrdinaryFile -Path $path)) { throw 'A required manual test runtime output is missing.' }
            [ordered]@{path=$relative; length=(Get-Item -LiteralPath $path).Length; sha256=(Get-WorkloadFileHash -LiteralPath $path).Hash}
        }
    }
}

function Get-ManualTestRelease([string] $Root, [string] $Commit, $Inputs, [bool] $Rebuild, [bool] $Clean) {
    $cache = Join-Path $Root ('artifacts/build/ManualTest/' + $Inputs.compileFingerprint.Substring(0, 24))
    if (-not $Rebuild -and $Inputs.canReuseRuntime -and [IO.Directory]::Exists($cache)) {
        foreach ($directory in (Get-ChildItem -LiteralPath $cache -Directory | Sort-Object Name -Descending)) {
            # Retired payloads retain only their receipt for provenance.
            if (![IO.Directory]::Exists([IO.Path]::Combine($directory.FullName,'bin'))) { continue }
            $recordPath = Join-Path $directory.FullName 'build-record.json'
            $record = Read-WorkloadJson $recordPath
            if ($null -eq $record) { continue }
            try {
                if ($record.schemaVersion -ne 1 -or $record.packageMode -cne 'MANUAL_TEST' -or $record.commit -cne $Commit -or
                    $record.compileFingerprint -cne $Inputs.compileFingerprint -or
                    (Get-WorkloadHash @($record.compileInputs)) -cne $Inputs.compileFingerprint) { continue }
                $actual = @(Get-ManualTestRuntimeOutputRows $directory.FullName)
                if (($actual | ConvertTo-Json -Compress) -cne ($record.outputs | ConvertTo-Json -Compress)) { continue }
                Write-Host 'REUSED verified manual test Release runtime build.'
                return [pscustomobject]@{root=$directory.FullName; recordPath=$recordPath; reused=$true; outputs=$actual}
            } catch { continue }
        }
    }
    $workRoot = Join-Path $cache ([Guid]::NewGuid().ToString('N'))
    $recordPath = Join-Path $workRoot 'build-record.json'
    Stop-WorkloadReadWindow
    $arguments = @(Get-ManualTestBuildArguments $Root $Commit $workRoot)
    Invoke-JmrDevelopmentCommand -Action { & dotnet.exe build (Join-Path $Root $script:ManualTestHostProject) --no-incremental --nologo @arguments } | ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE -ne 0) { throw 'The manual test Release runtime build failed.' }
    # Publish a reusable receipt only after verifying the inputs stayed stable
    # during compilation. Failed attempts leave no reusable build record.
    $after = Get-ManualTestPackageInputs $Root $Commit
    if ($Inputs.compileFingerprint -cne $after.compileFingerprint -or (Invoke-WorkloadGit $Root @('rev-parse', 'HEAD')) -cne $Commit) {
        throw 'The runtime inputs changed during the manual test Release build.'
    }
    Start-WorkloadReadWindow
    $outputs = @(Get-ManualTestRuntimeOutputRows $workRoot)
    $record = [ordered]@{
        schemaVersion=1; packageMode='MANUAL_TEST'; commit=$Commit; clean=$Clean; sdk='10.0.203'
        configuration='Release'; targetFramework='net472'; platformTarget='x86'; project=$script:ManualTestHostProject
        compileFingerprint=$Inputs.compileFingerprint; compileInputs=$Inputs.compileInputs; outputs=$outputs
        productChecks='NOT_EXECUTED'; releaseEligible=$false; generatedAtUtc=[DateTime]::UtcNow.ToString('O')
    }
    Write-Phase0SBuilderTextCreateNew $recordPath (($record | ConvertTo-Json -Depth 5) + "`n")
    return [pscustomobject]@{root=$workRoot; recordPath=$recordPath; reused=$false; outputs=$outputs}
}
