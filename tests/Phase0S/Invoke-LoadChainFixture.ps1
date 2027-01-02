[CmdletBinding()]
param(
    [switch] $Run,
    [string] $RepositoryRoot,
    [switch] $DeferGraphics,
    [string] $GraphicsDeferralReason
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

if ($DeferGraphics -and [string]::IsNullOrWhiteSpace($GraphicsDeferralReason)) {
    throw '-DeferGraphics requires an explicitly classified environment reason and task authorization.'
}
if (-not $DeferGraphics -and -not [string]::IsNullOrWhiteSpace($GraphicsDeferralReason)) {
    throw '-GraphicsDeferralReason requires -DeferGraphics.'
}
if ($DeferGraphics) { Write-Host ('DEFERRED graphics by explicit task authorization: ' + $GraphicsDeferralReason) }

. (Join-Path $PSScriptRoot 'TestSupport.ps1')
. (Join-Path $PSScriptRoot '../../scripts/workload/DevelopmentEnvironment.ps1')
. (Join-Path $PSScriptRoot '..\..\scripts\phase0s\Phase0S.ScriptSupport.ps1')

function Get-Phase0SReflectionIdentity {
    param([Parameter(Mandatory = $true)][string] $AssemblyPath)

    $assembly = [System.Reflection.Assembly]::ReflectionOnlyLoadFrom($AssemblyPath)
    return [ordered]@{
        simpleName = $assembly.GetName().Name
        version = $assembly.GetName().Version.ToString()
        mvid = $assembly.ManifestModule.ModuleVersionId.ToString()
        sha256 = Get-Phase0SFileSha256 -Path $AssemblyPath
    }
}

function Get-Phase0SFixtureExecutable {
    param([Parameter(Mandatory = $true)][string] $RepositoryRoot)

    $projectPath = Join-Path $RepositoryRoot 'tests\Phase0SFixtureTerraria\Phase0SFixtureTerraria.csproj'
    $buildOutput = @(Invoke-JmrDevelopmentCommand -Action { & dotnet.exe build $projectPath --configuration Debug --nologo -p:Platform=x86 2>&1 })
    foreach ($line in $buildOutput) {
        Write-Host $line
    }
    if ($LASTEXITCODE -ne 0) {
        throw 'The Phase 0-S fake Terraria fixture did not build.'
    }

    $fixtureExe = Join-Path $RepositoryRoot 'tests\Phase0SFixtureTerraria\bin\x86\Debug\net472\Terraria.exe'
    if (-not [System.IO.File]::Exists($fixtureExe)) {
        throw "The fake Terraria fixture executable is missing: $fixtureExe"
    }
    $layoutArguments = @('phase0u-layout')
    if ($script:DeferGraphics) { $layoutArguments += '--defer-graphics' }
    $layoutOutput = @(& $fixtureExe @layoutArguments)
    if ($LASTEXITCODE -ne 0) { throw 'The production Phase 0-U layout/input checks failed.' }
    foreach ($line in $layoutOutput) { Write-Host $line }
    $itemsMode = if ($script:DeferGraphics) { 'items-safety' } else { 'items-host' }
    $itemsOutput = @(& $fixtureExe $itemsMode)
    if ($LASTEXITCODE -ne 0) { throw 'The production item host/UI fixture checks failed.' }
    foreach ($line in $itemsOutput) { Write-Host $line }
    if ($script:DeferGraphics) { Write-Host 'DEFERRED: Items real XNA drawing only; production geometry/input and item transaction/source/receipt/config checks above ran.' }
    $entityModes = @('entity-observation', 'entity-projection', 'entity-preferences', 'entity-controls', 'entity-style')
    if (-not $script:DeferGraphics) { $entityModes += 'entity-world' }
    foreach ($mode in $entityModes) {
        $entityOutput = @(& $fixtureExe $mode)
        foreach ($line in $entityOutput) { Write-Host $line }
        if ($LASTEXITCODE -ne 0) { throw ('Production entity check failed: ' + $mode) }
    }
    if ($script:DeferGraphics) { Write-Host 'DEFERRED: entity actual XNA world/style drawing and previews; adapter, commands, input, projection and persistence ran.' }
    $worldModes = @('world-targets-observation', 'world-targets-style', 'world-targets-projection')
    if (-not $script:DeferGraphics) { $worldModes += 'world-targets-world' }
    foreach ($mode in $worldModes) {
        $worldOutput = @(& $fixtureExe $mode)
        foreach ($line in $worldOutput) { Write-Host $line }
        if ($LASTEXITCODE -ne 0) { throw ('Production world-target check failed: ' + $mode) }
    }
    if ($script:DeferGraphics) { Write-Host 'DEFERRED: world-target XNA arrows/style and multi-time native-resource visual preview; no visual acceptance.' }
    $abiOutput = @(& powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $RepositoryRoot 'tests\Items\Verify-ItemHostAbi.ps1') -RepositoryRoot $RepositoryRoot)
    if ($LASTEXITCODE -ne 0) { throw 'The fixed item host metadata/IL check failed.' }
    foreach ($line in $abiOutput) { Write-Host $line }
    return $fixtureExe
}

function Get-Phase0SFixtureDriverExecutable {
    param([Parameter(Mandatory = $true)][string] $RepositoryRoot)

    $projectPath = Join-Path $RepositoryRoot 'tests\Phase0SFixtureTerraria\Phase0SFixtureTerraria.csproj'
    $outputRoot = Join-Path $RepositoryRoot 'artifacts\phase0s-fixture-driver\bin\'
    $objectRoot = Join-Path $RepositoryRoot 'artifacts\phase0s-fixture-driver\obj\'
    $buildOutput = @(Invoke-JmrDevelopmentCommand -Action { & dotnet.exe build $projectPath --configuration Debug --nologo -p:Platform=x86 -p:AssemblyName=Phase0SFixtureDriver -p:EmbedReLogicResource=false -p:BaseOutputPath=$outputRoot -p:BaseIntermediateOutputPath=$objectRoot 2>&1 })
    foreach ($line in $buildOutput) {
        Write-Host $line
    }
    if ($LASTEXITCODE -ne 0) {
        throw 'The Phase 0-S fixture driver did not build.'
    }

    $driverExe = Join-Path $outputRoot 'x86\Debug\net472\Phase0SFixtureDriver.exe'
    if (-not [System.IO.File]::Exists($driverExe)) {
        throw "The Phase 0-S fixture driver is missing: $driverExe"
    }
    return $driverExe
}

function Get-Phase0SProductionOutput {
    param(
        [Parameter(Mandatory = $true)][string] $RepositoryRoot,
        [Parameter(Mandatory = $true)][string] $ProjectName,
        [Parameter(Mandatory = $true)][string] $FileName
    )

    $path = Join-Path $RepositoryRoot ('artifacts\build\Debug\work\bin\' + $ProjectName + '\x86\Debug\net472\' + $FileName)
    if (-not [System.IO.File]::Exists($path)) {
        throw "The Phase 0-S production build did not produce $ProjectName/$FileName."
    }
    return $path
}

function New-Phase0SFixtureRuntimeManifest {
    param(
        [Parameter(Mandatory = $true)][string] $FixtureExe,
        [Parameter(Mandatory = $true)][string] $HostAssembly,
        [Parameter(Mandatory = $true)][string] $ManifestPath,
        [Parameter(Mandatory = $true)][string] $PackageId,
        [Parameter(Mandatory = $true)][string] $SourceCommit,
        [switch] $UseWrongTargetHash
    )

    foreach ($xnaFileName in @('Microsoft.Xna.Framework.dll', 'Microsoft.Xna.Framework.Graphics.dll', 'Microsoft.Xna.Framework.Game.dll')) {
        $xnaPath = Join-Path $RepositoryRoot ('external\TerrariaRefs\' + $xnaFileName)
        [System.Reflection.Assembly]::ReflectionOnlyLoadFrom($xnaPath) | Out-Null
    }

    $target = Get-Phase0SReflectionIdentity -AssemblyPath $FixtureExe
    $hostIdentity = Get-Phase0SReflectionIdentity -AssemblyPath $HostAssembly
    $targetAssembly = [System.Reflection.Assembly]::ReflectionOnlyLoadFrom($FixtureExe)
    $targetType = $targetAssembly.GetType('Terraria.Main', $true)
    $updateMethods = @($targetType.GetMethods(
        [System.Reflection.BindingFlags]'Instance, Public, NonPublic, DeclaredOnly') | Where-Object {
            $parameters = @($_.GetParameters())
            $_.Name -ceq 'Update' -and
            -not $_.IsStatic -and
            -not $_.IsGenericMethod -and
            $_.ReturnType.FullName -ceq 'System.Void' -and
            $parameters.Count -eq 1 -and
            $parameters[0].ParameterType.FullName -ceq 'Microsoft.Xna.Framework.GameTime'
        })
    if ($updateMethods.Count -ne 1) {
        throw 'The fake Terraria fixture does not expose exactly one Main.Update(GameTime) target.'
    }
    $updateMethod = $updateMethods[0]
    if ($SourceCommit -notmatch '^[0-9a-f]{40}$') {
        throw 'The fixture runtime manifest requires a lowercase 40-character source commit.'
    }
    $targetHash = if ($UseWrongTargetHash) { ('0' * 64) } else { $target.sha256 }
    $lines = @(
        'schemaVersion=2',
        ('packageId=' + $PackageId),
        ('sourceCommit=' + $SourceCommit),
        ('targetAssemblySimpleName=' + $target.simpleName),
        ('targetAssemblyVersion=' + $target.version),
        ('targetAssemblyMvid=' + $target.mvid),
        ('targetAssemblySha256=' + $targetHash),
        'reLogicAssemblySimpleName=ReLogic',
        'reLogicAssemblyVersion=1.0.0.0',
        'reLogicAssemblyPublicKeyToken=null',
        'reLogicAssemblyMvid=ee258be9-88a4-423d-b3ce-84b6c35b141a',
        'reLogicResourceName=Terraria.Libraries.ReLogic.ReLogic.dll',
        'reLogicResourceSha256=E1C5DCCEFFF5FD1C789FF712BABFA1A305FCED0D03C96EF30F2C14D99AA0AF29',
        'targetTypeName=Terraria.Main',
        'targetMethodName=Update',
        ('targetMethodMetadataToken=0x{0:X8}' -f $updateMethod.MetadataToken),
        'targetMethodIsStatic=false',
        'targetMethodReturnType=System.Void',
        'targetMethodParameterCount=1',
        'targetMethodParameterType=Microsoft.Xna.Framework.GameTime',
        ('hostAssemblySimpleName=' + $hostIdentity.simpleName),
        ('hostAssemblyVersion=' + $hostIdentity.version),
        ('hostAssemblyMvid=' + $hostIdentity.mvid),
        ('hostAssemblySha256=' + $hostIdentity.sha256),
        'harmonyAssemblySimpleName=0Harmony',
        'harmonyAssemblyVersion=2.4.2.0',
        'harmonyAssemblyMvid=024a0e6e-c8c2-437e-ad04-7b6279389c23',
        'harmonyAssemblySha256=7B9E756306FA3D7620E02A857C8927A6AB04973F9BD8A77D3866700A6DEAC55C',
        'patchOwner=JueMingR.Phase0S.MainUpdate',
        'evidenceFileName=phase-0-s-evidence.log'
    )
    [System.IO.File]::WriteAllLines($ManifestPath, $lines, (New-Object System.Text.UTF8Encoding($false)))
    Assert-Phase0SCondition -Condition (([System.IO.File]::ReadAllLines($ManifestPath)).Count -eq 30) -Message 'The fixture runtime manifest must contain exactly 30 lines.'
}

function New-Phase0SFixtureConfig {
    param(
        [Parameter(Mandatory = $true)][string] $ConfigPath,
        [switch] $WithoutManager
    )

    $managerLines = if ($WithoutManager) { '' } else {
@'
    <appDomainManagerAssembly value="JueMingR.Bootstrap, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null" />
    <appDomainManagerType value="JueMingR.Bootstrap.Phase0SAppDomainManager" />
'@
    }
    $config = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <runtime>
$managerLines
    <assemblyBinding xmlns="urn:schemas-microsoft-com:asm.v1">
      <probing privatePath="JueMingR.Validation" />
    </assemblyBinding>
  </runtime>
</configuration>
"@
    [System.IO.File]::WriteAllText($ConfigPath, $config, (New-Object System.Text.UTF8Encoding($false)))
}

function New-Phase0SDriverRunDirectory {
    param(
        [Parameter(Mandatory = $true)][string] $Root,
        [Parameter(Mandatory = $true)][string] $Name,
        [Parameter(Mandatory = $true)][string] $FixtureExe,
        [Parameter(Mandatory = $true)][string] $DriverExe,
        [Parameter(Mandatory = $true)][string] $ReLogicPath,
        [Parameter(Mandatory = $true)][hashtable] $ProductionOutputs,
        [Parameter(Mandatory = $true)][string] $HarmonyPath,
        [Parameter(Mandatory = $true)][string] $PackageId,
        [Parameter(Mandatory = $true)][string] $SourceCommit
    )

    $runRoot = Join-Path $Root $Name
    $sidecar = Join-Path $runRoot 'JueMingR.Validation'
    [System.IO.Directory]::CreateDirectory($sidecar) | Out-Null
    Copy-Item -LiteralPath $FixtureExe -Destination (Join-Path $runRoot 'Terraria.exe')
    $runDriverExe = Join-Path $runRoot 'Phase0SFixtureDriver.exe'
    Copy-Item -LiteralPath $DriverExe -Destination $runDriverExe
    Copy-Item -LiteralPath $ReLogicPath -Destination (Join-Path $runRoot 'fixture-relogic.bin')
    Copy-Item -LiteralPath $ProductionOutputs['Bootstrap'] -Destination (Join-Path $runRoot 'JueMingR.Bootstrap.dll')
    foreach ($namePart in @('Host', 'Platform', 'Features', 'Infrastructure')) {
        Copy-Item -LiteralPath $ProductionOutputs[$namePart] -Destination (Join-Path $sidecar (Split-Path -Leaf $ProductionOutputs[$namePart]))
    }
    Copy-Item -LiteralPath $HarmonyPath -Destination (Join-Path $sidecar '0Harmony.dll')
    New-Phase0SFixtureRuntimeManifest -FixtureExe $FixtureExe -HostAssembly $ProductionOutputs['Host'] -ManifestPath (Join-Path $sidecar 'phase-0-s-runtime.manifest') -PackageId $PackageId -SourceCommit $SourceCommit
    New-Phase0SFixtureConfig -ConfigPath ($runDriverExe + '.config') -WithoutManager
    return [pscustomobject]@{
        exePath = $runDriverExe
        evidencePath = Join-Path $sidecar 'phase-0-s-evidence.log'
        packageId = $PackageId
    }
}

function New-Phase0SFixtureRunDirectory {
    param(
        [Parameter(Mandatory = $true)][string] $Root,
        [Parameter(Mandatory = $true)][string] $Name,
        [Parameter(Mandatory = $true)][string] $FixtureExe,
        [Parameter(Mandatory = $true)][hashtable] $ProductionOutputs,
        [Parameter(Mandatory = $true)][string] $HarmonyPath,
        [Parameter(Mandatory = $true)][string] $PackageId,
        [Parameter(Mandatory = $true)][string] $SourceCommit,
        [switch] $UseWrongTargetHash
    )

    $runRoot = Join-Path $Root $Name
    $sidecar = Join-Path $runRoot 'JueMingR.Validation'
    [System.IO.Directory]::CreateDirectory($sidecar) | Out-Null
    $runFixtureExe = Join-Path $runRoot 'Terraria.exe'
    Copy-Item -LiteralPath $FixtureExe -Destination $runFixtureExe
    Copy-Item -LiteralPath $ProductionOutputs['Bootstrap'] -Destination (Join-Path $runRoot 'JueMingR.Bootstrap.dll')
    foreach ($name in @('Host', 'Platform', 'Features', 'Infrastructure', 'Worker', 'WorkerConfig')) {
        Copy-Item -LiteralPath $ProductionOutputs[$name] -Destination (Join-Path $sidecar (Split-Path -Leaf $ProductionOutputs[$name]))
    }
    Copy-Item -LiteralPath $HarmonyPath -Destination (Join-Path $sidecar '0Harmony.dll')
    New-Phase0SFixtureRuntimeManifest -FixtureExe $FixtureExe -HostAssembly $ProductionOutputs['Host'] -ManifestPath (Join-Path $sidecar 'phase-0-s-runtime.manifest') -PackageId $PackageId -SourceCommit $SourceCommit -UseWrongTargetHash:$UseWrongTargetHash
    New-Phase0SFixtureConfig -ConfigPath (Join-Path $runRoot 'Terraria.exe.config')
    return [pscustomobject]@{
        exePath = $runFixtureExe
        evidencePath = Join-Path $sidecar 'phase-0-s-evidence.log'
        packageId = $PackageId
    }
}

function Invoke-Phase0SFixtureExe {
    param(
        [Parameter(Mandatory = $true)][string] $FixtureExe,
        [Parameter(Mandatory = $true)][string] $Mode,
        [Parameter(Mandatory = $true)][string] $EvidencePath,
        [Parameter(Mandatory = $true)][string] $PackageId
    )

    $previousLocation = Get-Location
    $previousErrorActionPreference = $ErrorActionPreference
    try {
        Set-Location -LiteralPath (Split-Path -Parent $FixtureExe)
        $ErrorActionPreference = 'Continue'
        $fixtureArguments = @($Mode, $EvidencePath, $PackageId)
        if ($script:DeferGraphics) { $fixtureArguments += '--defer-graphics' }
        $output = @(& $FixtureExe @fixtureArguments 2>&1)
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousErrorActionPreference
        Set-Location -LiteralPath $previousLocation.Path
    }
    return [pscustomobject]@{ exitCode = $exitCode; output = @($output) }
}

function Invoke-Phase0SSettingsHostFixtures {
    param(
        [string] $Root, [string] $FixtureExe, [hashtable] $ProductionOutputs,
        [string] $HarmonyPath, [string] $SourceCommit
    )
    $settings = New-Phase0SFixtureRunDirectory -Root $Root -Name 'settings-host' -FixtureExe $FixtureExe -ProductionOutputs $ProductionOutputs -HarmonyPath $HarmonyPath -PackageId ('phase0s-fixture-' + [Guid]::NewGuid().ToString('N')) -SourceCommit $SourceCommit
    $gameRoot = Split-Path -Parent $settings.exePath
    $uiPath = Join-Path $gameRoot 'JueMingRData\config\ui.json'
    $biomePath = Join-Path $gameRoot 'JueMingRData\config\features\biome-display.json'
    $savedUi = $null
    foreach ($mode in @('expect-settings-save', 'expect-settings-restore', 'expect-settings-corrupt-ui', 'expect-settings-corrupt-biome')) {
        # Only mutate this marked, newly-created fixture installation after the
        # previous process exited. Protected source bytes remain the test oracle.
        if ($mode -eq 'expect-settings-corrupt-ui') {
            [System.IO.File]::WriteAllText($uiPath, '{broken-ui', (New-Object System.Text.UTF8Encoding($false)))
        }
        if ($mode -eq 'expect-settings-corrupt-biome') {
            [System.IO.File]::WriteAllBytes($uiPath, $savedUi)
            [System.IO.File]::WriteAllText($biomePath, '{broken-biome', (New-Object System.Text.UTF8Encoding($false)))
        }
        $result = Invoke-Phase0SFixtureExe -FixtureExe $settings.exePath -Mode $mode -EvidencePath $settings.evidencePath -PackageId $settings.packageId
        foreach ($line in $result.output) { Write-Host $line }
        Assert-Phase0SCondition -Condition ($result.exitCode -eq 0) -Message "Real Host settings scenario $mode failed with exit $($result.exitCode)."
        if ($mode -eq 'expect-settings-save') { $savedUi = [System.IO.File]::ReadAllBytes($uiPath) }
    }
    Write-Host 'PASS: real Host settings cross-process restore, isolated document failures and verified-executable data root.'
}

function Assert-Phase0SNoSuccessEvents {
    param([Parameter(Mandatory = $true)][string] $EvidencePath)

    if (-not [System.IO.File]::Exists($EvidencePath)) {
        return
    }
    foreach ($line in [System.IO.File]::ReadAllLines($EvidencePath)) {
        if ($line -match '^PHASE0S\|1\|[^|]+\|0[1-5]\|') {
            throw 'The invalid runtime manifest emitted a success event instead of failing closed.'
        }
    }
}

function Write-Phase0SStaleFixtureEvidence {
    param(
        [Parameter(Mandatory = $true)][string] $EvidencePath,
        [Parameter(Mandatory = $true)][string] $PackageId,
        [ValidateSet('partial', 'zero')][string] $Kind
    )

    if ($Kind -eq 'zero') {
        [System.IO.File]::WriteAllBytes($EvidencePath, (New-Object byte[] 0))
        return
    }

    $events = @('TERRARIA_ASSEMBLY_READY', 'HARMONY_READY', 'HOOK_INSTALLED')
    $lines = for ($index = 0; $index -lt $events.Count; $index++) {
        'PHASE0S|1|{0}|{1}|{2}|{3}|1' -f @(
            $PackageId,
            ($index + 1).ToString('D2', [System.Globalization.CultureInfo]::InvariantCulture),
            $events[$index],
            [DateTime]::UtcNow.AddMinutes(-5).AddSeconds($index).ToString('O', [System.Globalization.CultureInfo]::InvariantCulture))
    }
    [System.IO.File]::WriteAllLines($EvidencePath, $lines, (New-Object System.Text.UTF8Encoding($false)))
}

function Set-Phase0SFixtureManifestValue {
    param(
        [Parameter(Mandatory = $true)][string] $EvidencePath,
        [Parameter(Mandatory = $true)][string] $Key,
        [Parameter(Mandatory = $true)][string] $Value
    )

    $manifestPath = Join-Path (Split-Path -Parent $EvidencePath) 'phase-0-s-runtime.manifest'
    $lines = [System.IO.File]::ReadAllLines($manifestPath)
    $matches = @($lines | Where-Object { $_.StartsWith($Key + '=', [System.StringComparison]::Ordinal) })
    Assert-Phase0SCondition -Condition ($matches.Count -eq 1) -Message "Fixture manifest key must occur exactly once: $Key"
    for ($index = 0; $index -lt $lines.Count; $index++) {
        if ($lines[$index].StartsWith($Key + '=', [System.StringComparison]::Ordinal)) {
            $lines[$index] = $Key + '=' + $Value
        }
    }
    [System.IO.File]::WriteAllLines($manifestPath, $lines, (New-Object System.Text.UTF8Encoding($false)))
}

function New-Phase0STempInstallLaunchPackage {
    param(
        [Parameter(Mandatory = $true)][string] $RepositoryRoot,
        [Parameter(Mandatory = $true)][string] $Root,
        [Parameter(Mandatory = $true)][string] $FixtureExe,
        [Parameter(Mandatory = $true)][hashtable] $ProductionOutputs,
        [Parameter(Mandatory = $true)][string] $HarmonyPath,
        [Parameter(Mandatory = $true)][string] $SourceCommit
    )

    $packageRoot = Join-Path $Root 'installed-launch-package'
    $payloadRoot = Join-Path $packageRoot 'payload'
    $sidecarRoot = Join-Path $payloadRoot 'JueMingR.Validation'
    [System.IO.Directory]::CreateDirectory($sidecarRoot) | Out-Null
    $packageId = 'phase0t-biome-' + $SourceCommit

    New-Phase0SFixtureConfig -ConfigPath (Join-Path $payloadRoot 'Terraria.exe.config')
    Copy-Item -LiteralPath $ProductionOutputs['Bootstrap'] -Destination (Join-Path $payloadRoot 'JueMingR.Bootstrap.dll')
    foreach ($name in @('Host', 'Platform', 'Features', 'Infrastructure', 'Worker', 'WorkerConfig')) {
        Copy-Item -LiteralPath $ProductionOutputs[$name] -Destination (Join-Path $sidecarRoot (Split-Path -Leaf $ProductionOutputs[$name]))
    }
    Copy-Item -LiteralPath $HarmonyPath -Destination (Join-Path $sidecarRoot '0Harmony.dll')
    New-Phase0SFixtureRuntimeManifest -FixtureExe $FixtureExe -HostAssembly $ProductionOutputs['Host'] -ManifestPath (Join-Path $sidecarRoot 'phase-0-s-runtime.manifest') -PackageId $packageId -SourceCommit $SourceCommit

    foreach ($scriptName in @('Install-Phase0S.ps1', 'Restore-Phase0S.ps1', 'Phase0S.ScriptSupport.ps1')) {
        Copy-Item -LiteralPath (Join-Path $RepositoryRoot ('scripts\phase0s\' + $scriptName)) -Destination (Join-Path $packageRoot $scriptName)
    }

    $payloadPaths = @(
        'JueMingR.Bootstrap.dll',
        'JueMingR.Validation/0Harmony.dll',
        'JueMingR.Validation/JueMingR.Features.dll',
        'JueMingR.Validation/JueMingR.Infrastructure.dll',
        'JueMingR.Validation/JueMingR.Platform.dll',
        'JueMingR.Validation/JueMingR.PredictionWorker.exe',
        'JueMingR.Validation/JueMingR.PredictionWorker.exe.config',
        'JueMingR.Validation/JueMingR.TerrariaHost.dll',
        'JueMingR.Validation/phase-0-s-runtime.manifest',
        'Terraria.exe.config'
    )
    $payloadEntries = @($payloadPaths | ForEach-Object {
        $path = Join-Path $payloadRoot $_
        [ordered]@{
            installRelativePath = $_
            length = [int64](Get-Item -LiteralPath $path).Length
            sha256 = Get-Phase0SFileSha256 -Path $path
        }
    })
    $manifest = [ordered]@{
        schemaVersion = 1
        packageId = $packageId
        sourceCommit = $SourceCommit
        target = [ordered]@{
            simpleName = 'Terraria'
            version = '1.4.5.8'
            mvid = '2c29f6c3-4bd9-4add-9c58-da159804e083'
            sha256 = '960A03BFF6050CF7BE16DFC1A7B19E10FC2C4F8F835A6A3B135A50DD9E6BA2F3'
        }
        payload = $payloadEntries
    }
    [System.IO.File]::WriteAllText(
        (Join-Path $packageRoot 'phase-0-s-package.manifest.json'),
        (ConvertTo-Phase0SCanonicalPackageManifestText -Manifest $manifest),
        (New-Object System.Text.UTF8Encoding($false)))

    return [pscustomobject]@{
        root = $packageRoot
        packageId = $packageId
    }
}

function Invoke-Phase0STempPackageScript {
    param(
        [Parameter(Mandatory = $true)][string] $PackageRoot,
        [Parameter(Mandatory = $true)][string] $ScriptName,
        [Parameter(Mandatory = $true)][string] $TerrariaDirectory
    )

    return Invoke-Phase0SWindowsPowerShell -ScriptPath (Join-Path $PackageRoot $ScriptName) -Arguments @('-TerrariaDirectory', $TerrariaDirectory)
}

function Assert-Phase0STempPackageSuccess {
    param(
        [Parameter(Mandatory = $true)][pscustomobject] $Result,
        [Parameter(Mandatory = $true)][string] $Operation,
        [Parameter(Mandatory = $true)][string] $Code,
        [Parameter(Mandatory = $true)][string] $PackageId
    )

    Assert-Phase0SCondition -Condition ($Result.exitCode -eq 0 -and $Result.output.Count -eq 1) -Message "TEMP $Operation did not return one successful JSON result."
    $json = [string] $Result.output[0] | ConvertFrom-Json
    Assert-Phase0SCondition -Condition (
        [int]$json.schemaVersion -eq 1 -and
        [string]$json.operation -ceq $Operation -and
        [string]$json.status -ceq 'success' -and
        [string]$json.code -ceq $Code -and
        [int]$json.exitCode -eq 0 -and
        [string]$json.packageId -ceq $PackageId) -Message "TEMP $Operation result differs from the fixed success contract."
}

function Assert-Phase0SSourceContract {
    param([Parameter(Mandatory = $true)][string] $RepositoryRoot)

    $hostPath = Join-Path $RepositoryRoot 'src\JueMingR.TerrariaHost\Phase0SLoadChainHost.cs'
    $bootstrapPath = Join-Path $RepositoryRoot 'src\JueMingR.Bootstrap\Phase0SAppDomainManager.cs'
    $hostText = [System.IO.File]::ReadAllText($hostPath)
    $bootstrapText = [System.IO.File]::ReadAllText($bootstrapPath)
    $patchCalls = [regex]::Matches($hostText, 'harmony\.Patch\(')
    if ($patchCalls.Count -ne 4 -or
        [regex]::Matches($hostText, 'new HarmonyMethod\(postfixMethod\)').Count -ne 1 -or
        [regex]::Matches($hostText, 'new HarmonyMethod\(drawSetupPostfixMethod\)').Count -ne 1 -or
        [regex]::Matches($hostText, 'new HarmonyMethod\(inputPostfixMethod\)').Count -ne 1 -or
        [regex]::Matches($hostText, 'new HarmonyMethod\(npcHoverPrefixMethod\)').Count -ne 1 -or
        $hostText -notmatch '(?s)private static void Postfix\(List<GameInterfaceLayer> ____gameInterfaceLayers\).*?Interlocked\.CompareExchange\(ref postfixGate, 1, 0\) == 0.*?EnsureBiomeLayerForHandoff\(____gameInterfaceLayers\);.*?context\.UpdateRuntime\(\);' -or
        $hostText -notmatch '(?s)private static void DrawSetupPostfix\(List<GameInterfaceLayer> ____gameInterfaceLayers\).*?InsertBiomeLayer\(____gameInterfaceLayers\);' -or
        $hostText -notmatch '(?s)catch \(Exception exception\).*?HandlePostfixFailure\(context, stage, exception\);.*?private static void HandlePostfixFailure.*?context\.FailRuntimeClosed\(\);' -or
        $hostText -match 'OneTimeDiagnosticPrefix|Phase0SDiagnosticSentinel|MAIN_INITIALIZE_POSTFIX_FIRED' -or
        $hostText -match 'Task\.Run|new\s+Thread\s*\(|new\s+(?:System\.Threading\.)?Timer\s*\(|ConcurrentQueue|Queue<') {
        throw 'The production Host source does not match the three postfixes plus one conditional NPC prefix, one-shot evidence, no-diagnostic/no-background contract.'
    }

    if ([regex]::Matches($bootstrapText, 'ThreadPool\.QueueUserWorkItem\(').Count -ne 1 -or
        $bootstrapText -match 'Task\.Run|new\s+Thread\s*\(|new\s+(?:System\.Threading\.)?Timer\s*\(|Thread\.Sleep|SpinWait|ConcurrentQueue|Queue<' -or
        $bootstrapText -notmatch '(?s)Waiting\s*,\s*Queued\s*,\s*Installing\s*,\s*Installed\s*,\s*Failed' -or
        $bootstrapText -notmatch '(?s)state = InstallState\.Installing;\s*if \(assemblyLoadHandlerDepth != 0\).*?Install\(request\.TargetAssembly, request\.ReLogicAssembly\)' -or
        $bootstrapText -notmatch 'ReferenceEquals\(AppDomain\.CurrentDomain, request\.AppDomain\)' -or
        $bootstrapText -notmatch 'ReferenceEquals\(targetAssembly, request\.TargetAssembly\)' -or
        $bootstrapText -notmatch 'ReferenceEquals\(reLogicAssembly, request\.ReLogicAssembly\)') {
        throw 'The Bootstrap source does not match the one-work-item, callback-outside, exact-object lifecycle contract.'
    }

    foreach ($removedPath in @(
        'src\JueMingR.Bootstrap\Phase0SDiagnosticSentinel.cs',
        'src\JueMingR.TerrariaHost\Phase0SDiagnosticSentinel.cs')) {
        if ([System.IO.File]::Exists((Join-Path $RepositoryRoot $removedPath))) {
            throw "Removed diagnostic source still exists: $removedPath"
        }
    }
}

function Invoke-Phase0SLoadChainFixtureTests {
    param([Parameter(Mandatory = $true)][string] $RepositoryRoot)

    Assert-Phase0SSourceContract -RepositoryRoot $RepositoryRoot
    $buildResult = Invoke-Phase0SWindowsPowerShell -ScriptPath (Join-Path $RepositoryRoot 'scripts\build.ps1') -Arguments @('-Configuration', 'Debug')
    foreach ($line in $buildResult.output) {
        Write-Host $line
    }
    if ($buildResult.exitCode -ne 0) {
        throw "The Phase 0-S production Debug build failed with exit $($buildResult.exitCode)."
    }
    $sourceCommit = (& git -C $RepositoryRoot rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or $sourceCommit -notmatch '^[0-9a-f]{40}$') {
        throw 'The fixture harness requires a source commit identity.'
    }
    $fixtureExe = Get-Phase0SFixtureExecutable -RepositoryRoot $RepositoryRoot
    $driverExe = Get-Phase0SFixtureDriverExecutable -RepositoryRoot $RepositoryRoot
    $productionOutputs = @{
        Bootstrap = Get-Phase0SProductionOutput -RepositoryRoot $RepositoryRoot -ProjectName 'JueMingR.Bootstrap' -FileName 'JueMingR.Bootstrap.dll'
        Host = Get-Phase0SProductionOutput -RepositoryRoot $RepositoryRoot -ProjectName 'JueMingR.TerrariaHost' -FileName 'JueMingR.TerrariaHost.dll'
        Platform = Get-Phase0SProductionOutput -RepositoryRoot $RepositoryRoot -ProjectName 'JueMingR.Platform' -FileName 'JueMingR.Platform.dll'
        Features = Get-Phase0SProductionOutput -RepositoryRoot $RepositoryRoot -ProjectName 'JueMingR.Features' -FileName 'JueMingR.Features.dll'
        Infrastructure = Get-Phase0SProductionOutput -RepositoryRoot $RepositoryRoot -ProjectName 'JueMingR.Infrastructure' -FileName 'JueMingR.Infrastructure.dll'
        Worker = Get-Phase0SProductionOutput -RepositoryRoot $RepositoryRoot -ProjectName 'JueMingR.PredictionWorker' -FileName 'JueMingR.PredictionWorker.exe'
        WorkerConfig = Get-Phase0SProductionOutput -RepositoryRoot $RepositoryRoot -ProjectName 'JueMingR.PredictionWorker' -FileName 'JueMingR.PredictionWorker.exe.config'
    }
    $harmonyPath = Join-Path $RepositoryRoot 'external\Harmony\0Harmony.dll'
    if (-not [System.IO.File]::Exists($harmonyPath)) {
        throw 'The prepared official Harmony 2.4.2 asset is unavailable.'
    }
    $reLogicPath = Join-Path $RepositoryRoot 'external\TerrariaRefs\ReLogic.dll'
    if (-not [System.IO.File]::Exists($reLogicPath)) {
        throw 'The fixed ReLogic test input is unavailable.'
    }

    $root = New-Phase0STestRoot
    try {
        $worldTargets = New-Phase0SFixtureRunDirectory -Root $root -Name 'world-targets-runtime' -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('world-targets-' + $sourceCommit) -SourceCommit $sourceCommit
        foreach ($mode in @('expect-world-targets-runtime', 'expect-world-targets-reload')) {
            $result = Invoke-Phase0SFixtureExe -FixtureExe $worldTargets.exePath -Mode $mode -EvidencePath $worldTargets.evidencePath -PackageId $worldTargets.packageId
            foreach ($line in $result.output) { Write-Host $line }
            if ($result.exitCode -ne 0 -and [IO.File]::Exists($worldTargets.evidencePath)) { Get-Content -LiteralPath $worldTargets.evidencePath | ForEach-Object { Write-Host $_ } }
            Assert-Phase0SCondition -Condition ($result.exitCode -eq 0) -Message ('Production world-target Host, twelve actions and lifecycle: ' + $mode)
        }
        $entities = New-Phase0SFixtureRunDirectory -Root $root -Name 'entity-runtime' -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('entity-labels-' + $sourceCommit) -SourceCommit $sourceCommit
        foreach ($mode in @('expect-entities-runtime', 'expect-entities-reload')) {
            $result = Invoke-Phase0SFixtureExe -FixtureExe $entities.exePath -Mode $mode -EvidencePath $entities.evidencePath -PackageId $entities.packageId
            foreach ($line in $result.output) { Write-Host $line }
            if ($result.exitCode -ne 0 -and [IO.File]::Exists($entities.evidencePath)) { Get-Content -LiteralPath $entities.evidencePath | ForEach-Object { Write-Host $_ } }
            Assert-Phase0SCondition -Condition ($result.exitCode -eq 0) -Message ('Production entity Host, seven actions and lifecycle: ' + $mode)
        }
        $hotkeys = New-Phase0SFixtureRunDirectory -Root $root -Name 'hotkeys-runtime' -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('unified-hotkeys-' + $sourceCommit) -SourceCommit $sourceCommit
        foreach ($mode in @('expect-hotkeys-runtime', 'expect-hotkeys-reload')) {
            $result = Invoke-Phase0SFixtureExe -FixtureExe $hotkeys.exePath -Mode $mode -EvidencePath $hotkeys.evidencePath -PackageId $hotkeys.packageId
            foreach ($line in $result.output) { Write-Host $line }
            Assert-Phase0SCondition -Condition ($result.exitCode -eq 0) -Message ('Production hotkey input/four commands/file: ' + $mode)
        }
        if (-not $DeferGraphics) {
            $edit = New-Phase0SFixtureRunDirectory -Root $root -Name 'hotkeys-ui' -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('unified-hotkeys-' + $sourceCommit) -SourceCommit $sourceCommit
            $result = Invoke-Phase0SFixtureExe -FixtureExe $edit.exePath -Mode 'expect-hotkeys-edit' -EvidencePath $edit.evidencePath -PackageId $edit.packageId
            foreach ($line in $result.output) { Write-Host $line }
            Assert-Phase0SCondition -Condition ($result.exitCode -eq 0) -Message 'Production hotkey double click/popup/file/four commands'
        } else { Write-Host 'DEFERRED: production hotkey F5 graphical popup and font/skin previews; non-graphical actual four commands and reload still ran.' }
        $items = New-Phase0SFixtureRunDirectory -Root $root -Name 'items-host-loaded' -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('item-automation-' + $sourceCommit) -SourceCommit $sourceCommit
        $itemsResult = Invoke-Phase0SFixtureExe -FixtureExe $items.exePath -Mode 'expect-items' -EvidencePath $items.evidencePath -PackageId $items.packageId
        foreach ($line in $itemsResult.output) { Write-Host $line }
        if ($itemsResult.exitCode -ne 0 -and [IO.File]::Exists($items.evidencePath)) { Get-Content -LiteralPath $items.evidencePath | ForEach-Object { Write-Host $_ } }
        Assert-Phase0SCondition -Condition ($itemsResult.exitCode -eq 0) -Message 'Separately compiled item Host must load its actual profile and remain healthy.'
        $earlyLayer = New-Phase0SFixtureRunDirectory -Root $root -Name 'items-layer-before-handoff' -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('item-automation-' + $sourceCommit) -SourceCommit $sourceCommit
        $earlyLayerResult = Invoke-Phase0SFixtureExe -FixtureExe $earlyLayer.exePath -Mode 'expect-items-layer-failure' -EvidencePath $earlyLayer.evidencePath -PackageId $earlyLayer.packageId
        foreach ($line in $earlyLayerResult.output) { Write-Host $line }
        Assert-Phase0SCondition -Condition ($earlyLayerResult.exitCode -eq 0) -Message 'A local layer failure before handoff must preserve startup and item composition.'
        Invoke-Phase0SSettingsHostFixtures -Root $root -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -SourceCommit $sourceCommit
        $success = New-Phase0SFixtureRunDirectory -Root $root -Name 'success' -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('phase0s-fixture-' + [Guid]::NewGuid().ToString('N')) -SourceCommit $sourceCommit
        $successResult = Invoke-Phase0SFixtureExe -FixtureExe $success.exePath -Mode 'expect-handoff' -EvidencePath $success.evidencePath -PackageId $success.packageId
        foreach ($line in $successResult.output) {
            Write-Host $line
        }
        if ($successResult.exitCode -ne 0 -and [System.IO.File]::Exists($success.evidencePath)) {
            foreach ($line in [System.IO.File]::ReadAllLines($success.evidencePath)) { Write-Host $line }
        }
        Assert-Phase0SCondition -Condition ($successResult.exitCode -eq 0) -Message "load-chain success fixture: expected exit 0, actual $($successResult.exitCode)."

        $firstEvidenceHash = Get-Phase0SFileSha256 -Path $success.evidencePath
        $secondLaunchResult = Invoke-Phase0SFixtureExe -FixtureExe $success.exePath -Mode 'expect-handoff' -EvidencePath $success.evidencePath -PackageId $success.packageId
        foreach ($line in $secondLaunchResult.output) {
            Write-Host $line
        }
        if ($secondLaunchResult.exitCode -ne 0 -and [System.IO.File]::Exists($success.evidencePath)) {
            Get-Content -LiteralPath $success.evidencePath | ForEach-Object { Write-Host ('FAILED_SECOND_LAUNCH_EVIDENCE: ' + $_) }
        }
        Assert-Phase0SCondition -Condition ($secondLaunchResult.exitCode -eq 0) -Message "second process in the same installed fixture: expected exit 0, actual $($secondLaunchResult.exitCode)."
        $secondEvidenceHash = Get-Phase0SFileSha256 -Path $success.evidencePath
        Assert-Phase0SCondition -Condition ($secondEvidenceHash -cne $firstEvidenceHash) -Message 'The second process reused stale first-process evidence instead of starting a fresh current run.'
        Write-Host 'PASS: one installed fixture completed two independent process launches with fresh evidence.'
        $biomeFailureResult = Invoke-Phase0SFixtureExe -FixtureExe $success.exePath -Mode 'expect-handoff-biome-failure' -EvidencePath $success.evidencePath -PackageId $success.packageId
        foreach ($line in $biomeFailureResult.output) { Write-Host $line }
        $biomeFailureMessage = if ($DeferGraphics) { 'Dedicated biome-failure process must pass its non-graphical checks; F5 enable scenario is deferred.' } else { 'Dedicated biome-failure process must preserve unavailable state after F5 enable.' }
        Assert-Phase0SCondition -Condition ($biomeFailureResult.exitCode -eq 0) -Message $biomeFailureMessage

        foreach ($staleKind in @('partial', 'zero')) {
            $staleRun = New-Phase0SFixtureRunDirectory -Root $root -Name ('stale-' + $staleKind) -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('phase0s-fixture-' + [Guid]::NewGuid().ToString('N')) -SourceCommit $sourceCommit
            Write-Phase0SStaleFixtureEvidence -EvidencePath $staleRun.evidencePath -PackageId $staleRun.packageId -Kind $staleKind
            $staleHash = Get-Phase0SFileSha256 -Path $staleRun.evidencePath
            $staleResult = Invoke-Phase0SFixtureExe -FixtureExe $staleRun.exePath -Mode 'expect-handoff' -EvidencePath $staleRun.evidencePath -PackageId $staleRun.packageId
            foreach ($line in $staleResult.output) {
                Write-Host $line
            }
            Assert-Phase0SCondition -Condition ($staleResult.exitCode -eq 0) -Message "pre-existing $staleKind evidence fixture: expected exit 0, actual $($staleResult.exitCode)."
            Assert-Phase0SCondition -Condition ((Get-Phase0SFileSha256 -Path $staleRun.evidencePath) -cne $staleHash) -Message "Pre-existing $staleKind evidence was not replaced by the current process run."
        }

        $evidenceInitFailure = New-Phase0SFixtureRunDirectory -Root $root -Name 'evidence-init-failure' -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('phase0s-fixture-' + [Guid]::NewGuid().ToString('N')) -SourceCommit $sourceCommit
        [System.IO.Directory]::CreateDirectory($evidenceInitFailure.evidencePath) | Out-Null
        $evidenceInitFailureResult = Invoke-Phase0SFixtureExe -FixtureExe $evidenceInitFailure.exePath -Mode 'expect-evidence-init-failure' -EvidencePath $evidenceInitFailure.evidencePath -PackageId $evidenceInitFailure.packageId
        foreach ($line in $evidenceInitFailureResult.output) {
            Write-Host $line
        }
        Assert-Phase0SCondition -Condition ($evidenceInitFailureResult.exitCode -eq 0) -Message "evidence initialization failure fixture: expected exit 0, actual $($evidenceInitFailureResult.exitCode)."

        $wrongPackageId = New-Phase0SFixtureRunDirectory -Root $root -Name 'wrong-package-id' -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('phase0s-fixture-' + [Guid]::NewGuid().ToString('N')) -SourceCommit $sourceCommit
        Set-Phase0SFixtureManifestValue -EvidencePath $wrongPackageId.evidencePath -Key 'packageId' -Value 'phase0s|invalid'
        $wrongPackageIdResult = Invoke-Phase0SFixtureExe -FixtureExe $wrongPackageId.exePath -Mode 'expect-no-handoff' -EvidencePath $wrongPackageId.evidencePath -PackageId $wrongPackageId.packageId
        foreach ($line in $wrongPackageIdResult.output) {
            Write-Host $line
        }
        Assert-Phase0SCondition -Condition ($wrongPackageIdResult.exitCode -eq 0) -Message "wrong package id fixture: expected fail-closed exit 0, actual $($wrongPackageIdResult.exitCode)."
        Assert-Phase0SNoSuccessEvents -EvidencePath $wrongPackageId.evidencePath

        $uncontrolledEvidencePath = New-Phase0SFixtureRunDirectory -Root $root -Name 'uncontrolled-evidence-path' -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('phase0s-fixture-' + [Guid]::NewGuid().ToString('N')) -SourceCommit $sourceCommit
        Set-Phase0SFixtureManifestValue -EvidencePath $uncontrolledEvidencePath.evidencePath -Key 'evidenceFileName' -Value '..\uncontrolled.log'
        $uncontrolledCandidate = Join-Path (Split-Path -Parent (Split-Path -Parent $uncontrolledEvidencePath.evidencePath)) 'uncontrolled.log'
        $uncontrolledResult = Invoke-Phase0SFixtureExe -FixtureExe $uncontrolledEvidencePath.exePath -Mode 'expect-no-handoff' -EvidencePath $uncontrolledEvidencePath.evidencePath -PackageId $uncontrolledEvidencePath.packageId
        foreach ($line in $uncontrolledResult.output) {
            Write-Host $line
        }
        Assert-Phase0SCondition -Condition ($uncontrolledResult.exitCode -eq 0) -Message "uncontrolled evidence path fixture: expected fail-closed exit 0, actual $($uncontrolledResult.exitCode)."
        Assert-Phase0SCondition -Condition (-not [System.IO.File]::Exists($uncontrolledCandidate) -and -not [System.IO.Directory]::Exists($uncontrolledCandidate)) -Message 'The invalid runtime manifest wrote evidence outside the fixed controlled path.'

        $fixedTerrariaInput = Join-Path $RepositoryRoot 'external\TerrariaRefs\Terraria.exe'
        Assert-Phase0SCondition -Condition ((Get-Phase0SFileSha256 -Path $fixedTerrariaInput) -ceq '960A03BFF6050CF7BE16DFC1A7B19E10FC2C4F8F835A6A3B135A50DD9E6BA2F3') -Message 'The TEMP install fixture requires the fixed Terraria baseline.'
        $tempPackage = New-Phase0STempInstallLaunchPackage -RepositoryRoot $RepositoryRoot -Root $root -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -SourceCommit $sourceCommit
        $tempTarget = Join-Path $root 'installed-launch-target'
        [System.IO.Directory]::CreateDirectory($tempTarget) | Out-Null
        Copy-Item -LiteralPath $fixedTerrariaInput -Destination (Join-Path $tempTarget 'Terraria.exe')
        $tempBaseline = @(Get-Phase0STreeSnapshot -Root $tempTarget)
        $tempInstall = Invoke-Phase0STempPackageScript -PackageRoot $tempPackage.root -ScriptName 'Install-Phase0S.ps1' -TerrariaDirectory $tempTarget
        Assert-Phase0STempPackageSuccess -Result $tempInstall -Operation 'install' -Code 'INSTALL_COMPLETE' -PackageId $tempPackage.packageId

        # This install scenario uses the fixed reference as its observed client. The executable is
        # substituted only inside this marked TEMP target so the two process launches remain a fixture.
        $tempTerrariaPath = Join-Path $tempTarget 'Terraria.exe'
        Copy-Item -LiteralPath $fixtureExe -Destination $tempTerrariaPath -Force
        Assert-Phase0SCondition -Condition ((Get-Phase0SFileSha256 -Path $tempTerrariaPath) -ceq (Get-Phase0SFileSha256 -Path $fixtureExe)) -Message 'The TEMP installed-launch target did not receive the fixture executable.'
        $tempEvidencePath = Join-Path $tempTarget 'JueMingR.Validation\phase-0-s-evidence.log'
        $tempFirstLaunch = Invoke-Phase0SFixtureExe -FixtureExe $tempTerrariaPath -Mode 'expect-handoff' -EvidencePath $tempEvidencePath -PackageId $tempPackage.packageId
        Assert-Phase0SCondition -Condition ($tempFirstLaunch.exitCode -eq 0) -Message "TEMP installed first process: expected exit 0, actual $($tempFirstLaunch.exitCode)."
        $tempFirstEvidenceHash = Get-Phase0SFileSha256 -Path $tempEvidencePath
        $tempSecondLaunch = Invoke-Phase0SFixtureExe -FixtureExe $tempTerrariaPath -Mode 'expect-handoff' -EvidencePath $tempEvidencePath -PackageId $tempPackage.packageId
        Assert-Phase0SCondition -Condition ($tempSecondLaunch.exitCode -eq 0) -Message "TEMP installed second process: expected exit 0, actual $($tempSecondLaunch.exitCode)."
        Assert-Phase0SCondition -Condition ((Get-Phase0SFileSha256 -Path $tempEvidencePath) -cne $tempFirstEvidenceHash) -Message 'The TEMP installed second process retained stale first-process evidence.'

        # Runtime preferences are user-owned, not install payload. Keep their exact post-launch
        # tree in the restore expectation; every other path must still match the initial baseline.
        $retainedUserData = @(Get-Phase0STreeSnapshot -Root $tempTarget | Where-Object {
            $_.path -ceq 'JueMingRData' -or $_.path.StartsWith('JueMingRData\', [System.StringComparison]::Ordinal)
        })
        Assert-Phase0SCondition -Condition (@($retainedUserData | Where-Object { $_.type -ceq 'file' }).Count -gt 0) -Message 'The TEMP launches did not exercise persistent user data.'
        $tempRestoreExpected = @((@($tempBaseline) + @($retainedUserData)) | Sort-Object path)

        Copy-Item -LiteralPath $fixedTerrariaInput -Destination $tempTerrariaPath -Force
        Assert-Phase0SCondition -Condition ((Get-Phase0SFileSha256 -Path $tempTerrariaPath) -ceq '960A03BFF6050CF7BE16DFC1A7B19E10FC2C4F8F835A6A3B135A50DD9E6BA2F3') -Message 'The TEMP Terraria baseline was not restored before the package restore test.'
        $tempRestore = Invoke-Phase0STempPackageScript -PackageRoot $tempPackage.root -ScriptName 'Restore-Phase0S.ps1' -TerrariaDirectory $tempTarget
        Assert-Phase0STempPackageSuccess -Result $tempRestore -Operation 'restore' -Code 'RESTORE_COMPLETE' -PackageId $tempPackage.packageId
        Assert-Phase0STreeSnapshotEqual -Expected $tempRestoreExpected -Actual (Get-Phase0STreeSnapshot -Root $tempTarget) -Context 'TEMP install, two launches, restore with exact user data preservation'
        Write-Host 'PASS: formal TEMP install, two independent launches, exact payload restore and unchanged runtime user data completed.'

        foreach ($driverMode in @(
            'driver-relogic-then-terraria',
            'driver-terraria-then-relogic',
            'driver-both-before-subscription',
            'driver-duplicate-scan',
            'driver-update-before-install',
            'driver-draw-before-install',
            'driver-handoff-error-fail-closed',
            'driver-worker-failure',
            'driver-wrong-relogic',
            'driver-two-relogic',
            'driver-relogic-never')) {
            $driverRun = New-Phase0SDriverRunDirectory -Root $root -Name $driverMode -FixtureExe $fixtureExe -DriverExe $driverExe -ReLogicPath $reLogicPath -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('phase0s-fixture-' + [Guid]::NewGuid().ToString('N')) -SourceCommit $sourceCommit
            $driverResult = Invoke-Phase0SFixtureExe -FixtureExe $driverRun.exePath -Mode $driverMode -EvidencePath $driverRun.evidencePath -PackageId $driverRun.packageId
            foreach ($line in $driverResult.output) {
                Write-Host $line
            }
            Assert-Phase0SCondition -Condition ($driverResult.exitCode -eq 0) -Message "$driverMode fixture: expected exit 0, actual $($driverResult.exitCode)."
        }

        $wrongHash = New-Phase0SFixtureRunDirectory -Root $root -Name 'wrong-target-hash' -FixtureExe $fixtureExe -ProductionOutputs $productionOutputs -HarmonyPath $harmonyPath -PackageId ('phase0s-fixture-' + [Guid]::NewGuid().ToString('N')) -SourceCommit $sourceCommit -UseWrongTargetHash
        # The manifest records build-baseline metadata; changing that informational
        # hash must not veto an otherwise valid current client and actual Hook ABI.
        $wrongHashResult = Invoke-Phase0SFixtureExe -FixtureExe $wrongHash.exePath -Mode 'expect-handoff' -EvidencePath $wrongHash.evidencePath -PackageId $wrongHash.packageId
        foreach ($line in $wrongHashResult.output) {
            Write-Host $line
        }
        Assert-Phase0SCondition -Condition ($wrongHashResult.exitCode -eq 0) -Message "different baseline target hash fixture: expected actual handoff exit 0, actual $($wrongHashResult.exitCode)."
    }
    finally {
        Remove-Phase0STestRoot -Root $root
    }
}

if ($Run) {
    Write-Output 'LEGACY SYNTHETIC RECEIVER: its partial game ABI does not certify current full-product loading; fixture failures remain failures.'
    if ([string]::IsNullOrWhiteSpace($RepositoryRoot)) {
        throw 'The -Run entry point requires -RepositoryRoot.'
    }
    Invoke-Phase0SLoadChainFixtureTests -RepositoryRoot $RepositoryRoot
}
