[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',
    [switch] $RequireClean,
    [string] $WorkloadBaseline,
    [ValidateSet('Related','Full','Feedback')][string] $WorkloadMode = 'Related',
    [switch] $RerunChecks,
    [string] $ApplicabilityRecord,
    [switch] $PrepareOnly,
    [string] $ApprovedRetainedAssets,
    [string] $StageDevelopmentRecord,
    [switch] $BlueprintDiagnostic,
    [switch] $TargetGestureDiagnostic
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
. (Join-Path $PSScriptRoot 'workload/Workload.Support.ps1')
$solutionPath = Join-Path $repositoryRoot 'JueMingR.sln'
$baselinePath = Join-Path $repositoryRoot 'eng\TerrariaReferences.baseline.json'
$harmonyBaselinePath = Join-Path $repositoryRoot 'eng\Harmony.baseline.json'
$referencesDirectory = Join-Path $repositoryRoot 'external\TerrariaRefs'
$harmonyReferencesDirectory = Join-Path $repositoryRoot 'external\Harmony'
$buildRoot = Join-Path $repositoryRoot ("artifacts\build\$Configuration")
$workRoot = Join-Path $buildRoot 'work'
$recordPath = Join-Path $buildRoot 'build-record.json'
if($BlueprintDiagnostic -and ($Configuration -cne 'Release' -or -not $StageDevelopmentRecord)){
    throw 'BlueprintDiagnostic is an explicit Release owner-test candidate; its existing StageDevelopmentRecord is required.'
}

if($TargetGestureDiagnostic -and ($Configuration -cne 'Release' -or -not $StageDevelopmentRecord -or $BlueprintDiagnostic)){
    throw 'TargetGestureDiagnostic is a separate explicit Release owner-test candidate and requires StageDevelopmentRecord.'
}

function Invoke-Git {
    param([string[]] $Arguments)

    $output = @(& git -C $repositoryRoot @Arguments 2>&1)
    if ($LASTEXITCODE -ne 0) {
        throw ('Git command failed: ' + ($output -join [Environment]::NewLine))
    }
    return $output
}

function Get-RelativePath {
    param([string] $BasePath, [string] $Path)

    $baseUri = New-Object System.Uri(($BasePath.TrimEnd('\') + '\'))
    $pathUri = New-Object System.Uri($Path)
    return [System.Uri]::UnescapeDataString($baseUri.MakeRelativeUri($pathUri).ToString()).Replace('/', '\')
}

function Get-AssemblyMvid {
    param([string] $Path)

    if ($null -ne ('System.Reflection.PortableExecutable.PEReader' -as [type])) {
        $stream = [System.IO.File]::OpenRead($Path)
        try {
            $reader = [System.Reflection.PortableExecutable.PEReader]::new($stream)
            try {
                $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($reader)
                return $metadata.GetGuid($metadata.GetModuleDefinition().Mvid).ToString('D')
            }
            finally {
                $reader.Dispose()
            }
        }
        finally {
            $stream.Dispose()
        }
    }

    return [Reflection.Assembly]::ReflectionOnlyLoadFrom($Path).ManifestModule.ModuleVersionId.ToString('D')
}

function Get-CompileInputRecord {
    param([string] $LogicalName, [string] $Path)

    $assemblyName = [System.Reflection.AssemblyName]::GetAssemblyName($Path)
    return [ordered]@{
        logicalName = $LogicalName
        assemblySimpleName = $assemblyName.Name
        assemblyVersion = $assemblyName.Version.ToString()
        assemblyFullName = $assemblyName.FullName
        mvid = Get-AssemblyMvid -Path $Path
        sha256 = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToUpperInvariant()
    }
}

if (-not [System.IO.File]::Exists($solutionPath)) {
    throw 'JueMingR.sln is missing.'
}

$dotnetCommand = Get-Command dotnet.exe -ErrorAction Stop
$sdkVersionOutput = @(Invoke-JmrDevelopmentCommand -Action {
    & $dotnetCommand.Source --version
    $sdkCommandSucceeded = $?
    if (-not $sdkCommandSucceeded -or $LASTEXITCODE -ne 0) { throw 'The locked SDK version query failed.' }
})
$sdkVersion = [string] ($sdkVersionOutput | Select-Object -First 1)
if ($sdkVersion.Trim() -cne '10.0.203') {
    throw "The locked .NET SDK 10.0.203 is unavailable; actual: $sdkVersion."
}

& (Join-Path $PSScriptRoot 'prepare-terraria-references.ps1') -VerifyOnly
if (-not $?) {
    throw 'The fixed local Terraria reference set is not valid.'
}
& (Join-Path $PSScriptRoot 'prepare-harmony.ps1') -VerifyOnly
if (-not $?) {
    throw 'The fixed local Harmony input is not valid.'
}

$statusLines = @(Invoke-Git -Arguments @('status', '--porcelain=v1', '--untracked-files=all'))
$isClean = $statusLines.Count -eq 0
if ($RequireClean -and -not $isClean) {
    throw 'RequireClean was specified, but the repository has tracked or untracked changes.'
}

$commit = [string] (Invoke-Git -Arguments @('rev-parse', 'HEAD') | Select-Object -First 1)
$commit = $commit.Trim()
$sourceIdentity = Get-WorkloadIdentity $repositoryRoot
$admission=Initialize-WorkloadWorkspace $repositoryRoot $ApprovedRetainedAssets -RequireCommitted:([bool]$StageDevelopmentRecord)
$inputIdentity = Get-WorkloadEvidenceInput $repositoryRoot $sourceIdentity
if($StageDevelopmentRecord -and ($Configuration -cne 'Release' -or $PrepareOnly -or $ApplicabilityRecord -or $RerunChecks -or $WorkloadMode -cne 'Related' -or $WorkloadBaseline)){throw 'Explicit stage admission is Release-only and cannot be combined with formal workload selectors.'}
if($StageDevelopmentRecord){$stageAdmission=Read-AimStageDevelopment $repositoryRoot $StageDevelopmentRecord $sourceIdentity $inputIdentity}
if($PrepareOnly -and ($WorkloadBaseline -or $ApplicabilityRecord -or $RerunChecks -or $WorkloadMode -cne 'Related')){throw 'PrepareOnly prepares compile/structure only; workload arguments belong to the runner.'}
$existing=Read-WorkloadJson $recordPath
if($PrepareOnly -and $Configuration -ceq 'Debug' -and (Test-WorkloadBuildMatch $repositoryRoot $existing $sourceIdentity $inputIdentity)){
    Write-Output ('PREPARED: reused matching Debug compilation/structure from '+$existing.commit+'; product checks NOT_EXECUTED; no delivery qualification.')
    return
}
# Read a saved finite lock before the owned build-root cleanup. In-progress or
# failed validation retains this identity too; no default full-plan fallback.
if (-not $StageDevelopmentRecord -and -not $PrepareOnly -and -not $ApplicabilityRecord) {$ApplicabilityRecord=Read-WorkloadApplicabilityPointer $repositoryRoot $sourceIdentity $inputIdentity}
if (-not $StageDevelopmentRecord -and -not $PrepareOnly -and -not $ApplicabilityRecord) {
    $previousDebug=Read-WorkloadJson (Join-Path $repositoryRoot 'artifacts/build/Debug/build-record.json')
    if ($null -ne $previousDebug -and $previousDebug.workload.PSObject.Properties.Name -contains 'applicabilityRecord') {
        $previousPath=$previousDebug.workload.applicabilityRecord
        if (-not [IO.File]::Exists($previousPath) -or (Get-FileHash -LiteralPath $previousPath).Hash -cne $previousDebug.workload.applicabilitySha256) {throw 'Saved finite applicability identity is missing/changed.'}
        $old=Read-WorkloadJson $previousPath
        if($null -eq $old){throw 'Saved finite applicability record damaged.'}
        if($old.commit -ceq $sourceIdentity.commit -and $old.sourceFingerprint -ceq $sourceIdentity.fingerprint -and $old.inputFingerprint -ceq $inputIdentity.fingerprint){$ApplicabilityRecord=$previousPath}
        else {Write-Host ('STALE build qualification preserved: '+$previousPath+'; not used for current candidate.')}
    }
}
$applicabilityHash=$null
if ($ApplicabilityRecord) {
    $savedLock=Read-WorkloadJson $ApplicabilityRecord
    if ($null -eq $savedLock -or $savedLock.commit -cne $sourceIdentity.commit -or $savedLock.sourceFingerprint -cne $sourceIdentity.fingerprint -or $savedLock.inputFingerprint -cne $inputIdentity.fingerprint) {throw 'Saved finite applicability candidate changed; review the bounded obligations.'}
    $applicabilityHash=(Get-FileHash -LiteralPath $ApplicabilityRecord).Hash
    Save-WorkloadApplicabilityPointer $repositoryRoot $sourceIdentity $inputIdentity $ApplicabilityRecord
}

if ([System.IO.Directory]::Exists($buildRoot)) {
    if (-not [IO.Path]::GetFullPath($buildRoot).StartsWith($repositoryRoot.TrimEnd('\') + '\artifacts\build\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Build cleanup escaped its workspace output root.' }
    Remove-Item -LiteralPath $buildRoot -Recurse -Force
}
[System.IO.Directory]::CreateDirectory($workRoot) | Out-Null

$buildArguments = @(
    'build',
    $solutionPath,
    '--configuration', $Configuration,
    '--no-incremental',
    '--nologo',
    '-p:Platform=x86',
    '-p:JueMingRBundleLogicOnly=true',
    '-p:JueMingRSetupLogicOnly=true',
    "-p:JueMingRBuildRoot=$workRoot",
    "-p:TerrariaReferencesDirectory=$referencesDirectory",
    "-p:HarmonyReferencesDirectory=$harmonyReferencesDirectory",
    "-p:SourceRevisionId=$commit"
    ('-p:JueMingRBlueprintDiagnostic='+([bool]$BlueprintDiagnostic).ToString().ToLowerInvariant())
    ('-p:JueMingRTargetGestureDiagnostic='+([bool]$TargetGestureDiagnostic).ToString().ToLowerInvariant())
)
Invoke-JmrDevelopmentCommand -Action { & $dotnetCommand.Source @buildArguments }
if ($LASTEXITCODE -ne 0) {
    throw "The $Configuration solution build failed."
}

# The formal build includes architecture checks; compilation alone is not this entry's success gate.
$architectureTests = Join-Path $workRoot "bin\JueMingR.ArchitectureTests\x86\$Configuration\net472\JueMingR.ArchitectureTests.exe"
if (-not [System.IO.File]::Exists($architectureTests)) {
    throw 'The ArchitectureTests executable was not produced.'
}

& $architectureTests --structure $repositoryRoot
if ($LASTEXITCODE -ne 0) {
    throw 'ArchitectureTests failed.'
}

$declaredFiles = @(Get-ChildItem -LiteralPath (Join-Path $workRoot 'bin') -Recurse -File | Sort-Object FullName)
if ($declaredFiles.Count -eq 0) {
    throw 'The build produced no declared DLL, EXE, or PDB outputs.'
}

$forbiddenNames = @(
    'Terraria.exe',
    'ReLogic.dll',
    'Microsoft.Xna.Framework.Game.dll',
    'Microsoft.Xna.Framework.dll',
    'Microsoft.Xna.Framework.Graphics.dll',
    '0Harmony.dll'
)
foreach ($file in $declaredFiles) {
    if ($forbiddenNames -icontains $file.Name -or
        $file.Name.StartsWith('JueMingZ', [StringComparison]::OrdinalIgnoreCase) -or
        $file.Name.StartsWith('TerrariaHelper', [StringComparison]::OrdinalIgnoreCase)) {
        throw "A forbidden file entered the declared build outputs: $($file.Name)."
    }
}

$baseline = Get-Content -LiteralPath $baselinePath -Raw | ConvertFrom-Json
$harmonyBaseline = Get-Content -LiteralPath $harmonyBaselinePath -Raw | ConvertFrom-Json
$harmonyAssembly = @($harmonyBaseline.entries | Where-Object { [string] $_.role -ceq 'assembly' })
if ($harmonyAssembly.Count -ne 1) {
    throw 'Harmony baseline must contain exactly one assembly entry.'
}
$referenceRecords = @($baseline.files | ForEach-Object {
    $referencePath = Join-Path $referencesDirectory ([string] $_.logicalName)
    Get-CompileInputRecord -LogicalName ([string] $_.logicalName) -Path $referencePath
})
$harmonyReferencePath = Join-Path $harmonyReferencesDirectory ([string] $harmonyAssembly[0].preparedFileName)
$referenceRecords += Get-CompileInputRecord -LogicalName ([string] $harmonyAssembly[0].preparedFileName) -Path $harmonyReferencePath
$outputRecords = @($declaredFiles | ForEach-Object {
    [ordered]@{
        path = Get-RelativePath -BasePath $workRoot -Path $_.FullName
        length = $_.Length
        sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToUpperInvariant()
    }
})
$record = [ordered]@{
    schemaVersion = 4
    commit = $commit
    clean = $isClean
    sdk = $sdkVersion.Trim()
    configuration = $Configuration
    blueprintDiagnostic = [bool]$BlueprintDiagnostic
    targetGestureDiagnostic = [bool]$TargetGestureDiagnostic
    sourceFingerprint = $sourceIdentity.fingerprint
    inputFingerprint = $inputIdentity.fingerprint
    compileFingerprint = Get-WorkloadCompileFingerprint $inputIdentity
    compileInputs = @(Get-WorkloadCompileInputs $inputIdentity)
    baselineSha256 = (Get-FileHash -LiteralPath $baselinePath -Algorithm SHA256).Hash.ToUpperInvariant()
    harmonyBaselineSha256 = (Get-FileHash -LiteralPath $harmonyBaselinePath -Algorithm SHA256).Hash.ToUpperInvariant()
    references = $referenceRecords
    outputs = $outputRecords
    workload = [ordered]@{ status = 'PENDING' }
}
if($null -ne $admission){$record.workspace=$admission}
if ($ApplicabilityRecord) {$record.workload.applicabilityRecord=[IO.Path]::GetFullPath($ApplicabilityRecord);$record.workload.applicabilitySha256=$applicabilityHash}
# A Release package needs observable Debug assertions from exactly this source.
# Reuse only hash-matching outputs; otherwise compile that variant once here.
# The thin runner never calls back into this build entry.
$debugRecordPath = Join-Path $repositoryRoot 'artifacts/build/Debug/build-record.json'
if ($Configuration -ceq 'Release') {
    $debugRecord = if ([IO.File]::Exists($debugRecordPath)) { Get-Content -LiteralPath $debugRecordPath -Raw | ConvertFrom-Json } else { $null }
    if (-not (Test-WorkloadBuildMatch $repositoryRoot $debugRecord $sourceIdentity)) {
        $debugRoot = [IO.Path]::GetFullPath((Join-Path $repositoryRoot 'artifacts/build/Debug'))
        if (-not $debugRoot.StartsWith($repositoryRoot.TrimEnd('\') + '\artifacts\build\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Detection cleanup escaped its workspace output root.' }
        if ([IO.Directory]::Exists($debugRoot)) { Remove-Item -LiteralPath $debugRoot -Recurse -Force }
        $debugWork = Join-Path $debugRoot 'work'; [IO.Directory]::CreateDirectory($debugWork) | Out-Null
        Invoke-JmrDevelopmentCommand -Action { & $dotnetCommand.Source build $solutionPath --configuration Debug --no-incremental --nologo -p:Platform=x86 -p:JueMingRBundleLogicOnly=true -p:JueMingRSetupLogicOnly=true "-p:JueMingRBuildRoot=$debugWork" "-p:TerrariaReferencesDirectory=$referencesDirectory" "-p:HarmonyReferencesDirectory=$harmonyReferencesDirectory" "-p:SourceRevisionId=$commit" -p:JueMingRBlueprintDiagnostic=false -p:JueMingRTargetGestureDiagnostic=false }
        if ($LASTEXITCODE -ne 0) { throw 'Same-source Debug detection build failed.' }
        $debugRecord = [ordered]@{}
        foreach ($key in $record.Keys) { $debugRecord[$key] = $record[$key] }
        $debugRecord.configuration = 'Debug'
        $debugRecord.blueprintDiagnostic = $false
        $debugRecord.targetGestureDiagnostic = $false
        $debugRecord.outputs = @(Get-ChildItem -LiteralPath (Join-Path $debugWork 'bin') -Recurse -File | Sort-Object FullName | ForEach-Object {
            if ($forbiddenNames -icontains $_.Name -or $_.Name.StartsWith('JueMingZ', [StringComparison]::OrdinalIgnoreCase) -or $_.Name.StartsWith('TerrariaHelper', [StringComparison]::OrdinalIgnoreCase)) { throw 'Forbidden detection output.' }
            [ordered]@{ path = Get-RelativePath $debugWork $_.FullName; length = $_.Length; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
        })
        [IO.File]::WriteAllText($debugRecordPath, ($debugRecord | ConvertTo-Json -Depth 8), (New-Object Text.UTF8Encoding($false)))
        Write-Output 'Built same-source Debug detection variant.'
    } else { Write-Output ('Reused verified Debug detection outputs from ' + $debugRecord.commit + '; applicable check evidence will be verified separately.') }
}
$json = ($record | ConvertTo-Json -Depth 8) + [Environment]::NewLine
[IO.File]::WriteAllText($recordPath, $json, (New-Object Text.UTF8Encoding($false)))
if($PrepareOnly){
    if($sourceIdentity.fingerprint -cne (Get-WorkloadIdentity $repositoryRoot).fingerprint -or -not (Test-WorkloadOutputs $workRoot $record.outputs)){throw 'Preparation inputs/outputs changed.'}
    $record.workload=[ordered]@{status='PREPARED';mode='PrepareOnly';productChecks='NOT_EXECUTED';deliveryEligible=$false}
    Write-WorkloadJson $recordPath $record
    Write-Output ('PREPARED: '+$Configuration+' compilation + structure only; product checks NOT_EXECUTED; no delivery qualification.')
    return
}
if($StageDevelopmentRecord){
    $stageAfter=Read-AimStageDevelopment $repositoryRoot $StageDevelopmentRecord (Get-WorkloadIdentity $repositoryRoot) (Get-WorkloadEvidenceInput $repositoryRoot (Get-WorkloadIdentity $repositoryRoot))
    if(($stageAdmission | ConvertTo-Json -Depth 6 -Compress) -cne ($stageAfter | ConvertTo-Json -Depth 6 -Compress) -or
        $sourceIdentity.fingerprint -cne (Get-WorkloadIdentity $repositoryRoot).fingerprint -or
        -not (Test-WorkloadOutputs $workRoot $record.outputs)){throw 'Stage source, outputs or evidence changed during Release build.'}
    $record.workload=$stageAfter
    Write-WorkloadJson $recordPath $record
    Write-Output ('STAGE_DEVELOPMENT: ordinary Release + structure + explicit scoped evidence; full qualification INCOMPLETE; releaseEligible=false. Build record: '+$recordPath)
    return
}
try { $workload = & (Join-Path $PSScriptRoot 'test-workload-regressions.ps1') -Baseline $WorkloadBaseline -Mode $WorkloadMode -Rerun:$RerunChecks -ApplicabilityRecord $ApplicabilityRecord -ApprovedRetainedAssets $ApprovedRetainedAssets }
catch {
    $failure = $_.Exception.Data['workload']
    if ($null -eq $failure) { $failure = [ordered]@{ status = 'FAILED'; failedCheck = 'workload-entry'; reason = $_.Exception.Message; checkCount = 0 } }
    if ($ApplicabilityRecord) {
        if ($failure -is [Collections.IDictionary]) {$failure.applicabilityRecord=[IO.Path]::GetFullPath($ApplicabilityRecord);$failure.applicabilitySha256=$applicabilityHash}
        else {$failure | Add-Member -MemberType NoteProperty -Name applicabilityRecord -Value ([IO.Path]::GetFullPath($ApplicabilityRecord)) -Force;$failure | Add-Member -MemberType NoteProperty -Name applicabilitySha256 -Value $applicabilityHash -Force}
    }
    $record.workload = $failure
    [IO.File]::WriteAllText($recordPath, ($record | ConvertTo-Json -Depth 8), (New-Object Text.UTF8Encoding($false)))
    throw
}
if ($null -eq $workload -or ($workload.status -cne 'PASS' -and -not ($WorkloadMode -ceq 'Feedback' -and $workload.status -ceq 'FEEDBACK'))) { throw 'Workload gate did not complete.' }
if ($sourceIdentity.fingerprint -cne (Get-WorkloadIdentity $repositoryRoot).fingerprint -or $commit -cne [string](Invoke-Git -Arguments @('rev-parse', 'HEAD')) -or
    $inputIdentity.fingerprint -cne (Get-WorkloadEvidenceInput $repositoryRoot (Get-WorkloadIdentity $repositoryRoot)).fingerprint -or
    -not (Test-WorkloadOutputs $workRoot $record.outputs)) { throw 'Build inputs or outputs changed during validation.' }
$record.workload = $workload
$json = ($record | ConvertTo-Json -Depth 8) + [Environment]::NewLine
[System.IO.File]::WriteAllText($recordPath, $json, (New-Object System.Text.UTF8Encoding($false)))

Write-Output ("{0}: {1} compilation + structure; required coverage={2}; declared outputs={3}. Feedback is never delivery approval." -f $workload.status, $Configuration, $workload.checkCount, $declaredFiles.Count)
Write-Output ("Build record: {0}" -f $recordPath)
