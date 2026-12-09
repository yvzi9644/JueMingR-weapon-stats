[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string] $ZipPath,
    [Parameter(Mandatory=$true)][string] $BuildRecordPath,
    [Parameter(Mandatory=$true)][ValidatePattern('^[0-9a-f]{40}$')][string] $ExpectedSourceCommit,
    [Parameter(Mandatory=$true)][ValidatePattern('^[0-9A-Fa-f]{64}$')][string] $ExpectedZipSha256,
    [string] $ApprovedRetainedAssets,
    [string] $SetupPath,
    [ValidatePattern('\A[0-9]+(?:\.[0-9]+){2,3}\z')][string] $ExpectedProductVersion
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version 2.0
$watch=[Diagnostics.Stopwatch]::StartNew()
$temporary=$null
try {
    . (Join-Path $PSScriptRoot 'phase0s/PackageVerification.Support.ps1')
    # Use repository validation code, never dot-source code supplied by a ZIP.
    . (Join-Path $PSScriptRoot 'phase0s/Phase0S.ScriptSupport.ps1')
    . (Join-Path $PSScriptRoot 'workload/Workload.Support.ps1')
    $repositoryRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    Start-WorkloadReadWindow
    $zip=[IO.Path]::GetFullPath($ZipPath); $recordPath=[IO.Path]::GetFullPath($BuildRecordPath)
    $zipHash=(Get-WorkloadFileHash -LiteralPath $zip -Algorithm SHA256).Hash
    if ($zipHash -cne $ExpectedZipSha256.ToUpperInvariant()) {throw 'ZIP_IDENTITY_MISMATCH'}
    $recordHash=(Get-WorkloadFileHash -LiteralPath $recordPath -Algorithm SHA256).Hash
    $record=Read-WorkloadJson $recordPath
    if($null -eq $record){throw 'BUILD_RECORD_DAMAGED'}
    $manual=$null -ne $record.PSObject.Properties['packageMode'] -and $record.packageMode -ceq 'MANUAL_TEST'
    $manualId=$null -ne $record.PSObject.Properties['packageId'] -and $record.packageId -clike 'continuous-processing-m-*'
    $stage=$null -ne $record.PSObject.Properties['workload'] -and $record.workload.status -ceq 'STAGE_DEVELOPMENT'
    if($stage -and ($record.workload.fullQualification -cne 'INCOMPLETE' -or $record.workload.releaseEligible -ne $false -or $record.releaseEligible -ne $false)){throw 'STAGE_QUALIFICATION_MISMATCH'}
    if($manual -or $manualId){
        # The runtime package ID and receipt must agree even for a clean tree.
        # A manual artifact has no retained-assets or workload admission.
        if(-not ($manual -and $manualId) -or $record.distributionFormat -cne 'two-file-1' -or
            $record.releaseEligible -isnot [bool] -or $record.releaseEligible -or
            $record.workload.status -cne 'MANUAL_TEST' -or $record.workload.fullQualification -cne 'INCOMPLETE' -or
            $record.workload.releaseEligible -isnot [bool] -or $record.workload.releaseEligible -or
            $record.workload.productChecks -cne 'NOT_EXECUTED' -or
            $record.sourceFingerprint -cnotmatch '^[0-9A-F]{64}$' -or
            (Get-WorkloadHash @($record.packageInputs)) -cne $record.sourceFingerprint){throw 'MANUAL_TEST_QUALIFICATION_MISMATCH'}
        $workspaceValid=$record.clean -is [bool] -and $record.workspaceDirty -is [bool] -and $record.clean -ne $record.workspaceDirty
    } else {
        $retained=Initialize-WorkloadWorkspace $repositoryRoot $ApprovedRetainedAssets
        $workspaceValid=$record.clean -eq $true
        if(-not $workspaceValid -and $null -ne $retained){$workspaceValid=(Test-WorkloadHistoricalPackageWorkspace $record $retained) -or
            ($record.committedProductSourceClean -eq $true -and $record.workspaceDirty -eq $true -and $record.releaseEligible -eq $false -and (Test-WorkloadRestrictedRecord $record $retained))}
    }
    if ($record.schemaVersion -ne 1 -or -not $workspaceValid -or $record.sourceCommit -cne $ExpectedSourceCommit -or
        $record.configuration -cne 'Release' -or $record.targetFramework -cne 'net472' -or $record.platformTarget -cne 'x86' -or
        $record.archive.sha256 -cne $zipHash -or $record.archive.length -ne (Get-Item -LiteralPath $zip).Length) {throw 'BUILD_RECORD_IDENTITY_MISMATCH'}
    $count=Test-RecordedPackageArchive $zip $record
    $temporary=Join-Path ([IO.Path]::GetTempPath()) ('JueMingR-verify-package-'+[Guid]::NewGuid().ToString('N'))
    [IO.Compression.ZipFile]::ExtractToDirectory($zip,$temporary)
    $twoFile=$null -ne $record.PSObject.Properties['distributionFormat'] -and $record.distributionFormat -ceq 'two-file-1'
    if($twoFile){
        $packageRoot=$temporary
        if(-not $SetupPath){$SetupPath=Join-Path ([IO.Path]::GetDirectoryName($recordPath)) $record.setup.fileName}
        $package=Read-TwoFilePackage -PackageRoot $packageRoot -Record $record -SetupPath $SetupPath -ExpectedProductVersion $ExpectedProductVersion
    } else {
        if($ExpectedProductVersion){throw 'Expected product version requires the ordinary ContinuousProcessing package contract.'}
        # Historical archives remain readable; no installer or old package code
        # is executed. New builds can only emit the standard two-file format.
        $packageRoot=Join-Path $temporary $record.packageDirectory.name
        $package=Read-Phase0SPackage -PackageRoot $packageRoot
    }
    if ($package.sourceCommit -cne $ExpectedSourceCommit -or $package.packageId -cne $record.packageId) {throw 'PACKAGE_IDENTITY_MISMATCH'}
    # Guard the evidence window; metadata-only checks never turn this into a
    # current-HEAD build, a synthetic load PASS or an owner gameplay result.
    if ((Get-WorkloadFileHash -LiteralPath $zip).Hash -cne $zipHash -or (Get-WorkloadFileHash -LiteralPath $recordPath).Hash -cne $recordHash) {throw 'INPUT_CHANGED_DURING_VERIFICATION'}
    if($twoFile -and (Get-WorkloadFileHash -LiteralPath $SetupPath).Hash -cne $record.setup.sha256){throw 'SETUP_CHANGED_DURING_VERIFICATION'}
    $tools=@('verify-existing-package.ps1','phase0s/PackageVerification.Support.ps1','phase0s/Phase0S.ScriptSupport.ps1','workload/Workload.Support.ps1','workload/Workload.Evidence.ps1','workload/Workload.Definitions.ps1','workload/Workload.NativeContent.ps1','workload/Workload.ReadWindow.ps1','workload/Workload.Workspace.ps1','workload/Workload.Cleanup.ps1','workload/AimStage.Development.ps1','workload/DevelopmentCandidate.ps1','workload/Workload.Planning.ps1') | ForEach-Object {
        [ordered]@{path=$_;sha256=(Get-WorkloadFileHash -LiteralPath (Join-Path $PSScriptRoot $_)).Hash}
    }
    [ordered]@{status='PASS';scope='archive-and-package-identity';sourceCommit=$package.sourceCommit;packageId=$package.packageId;
        zipSha256=$zipHash;zipBytes=(Get-Item -LiteralPath $zip).Length;buildRecordSha256=$recordHash;fileCount=$count;
        payloadCount=@($package.payload).Count;tools=@($tools);milliseconds=$watch.ElapsedMilliseconds;
        clean=$record.clean;releaseEligible=($record.clean -eq $true -and -not $stage -and -not $manual);workspace=$(if($manual){'manual-test-artifact'}elseif($stage){'explicit-stage-development-artifact'}elseif($record.clean){'clean-source-artifact'}else{'explicit-restricted-development-artifact'});
        fullQualification=$(if($stage -or $manual){'INCOMPLETE'}else{'UNCHANGED_ORIGINAL_RECORD'});
        taskAcceptance=$(if($stage -and $null -ne $record.workload.PSObject.Properties['taskAcceptance']){$record.workload.taskAcceptance}else{$null});
        regressionObservations=$(if($stage -and $null -ne $record.workload.PSObject.Properties['regressionObservations']){@($record.workload.regressionObservations)}else{@()});
        distributionFormat=$(if($twoFile){'two-file-1'}else{'historical-phase0s'});
        productVersion=$(if($twoFile){$package.productVersion});setupVerified=$twoFile;realGameLoad='NOT_EXECUTED';productChecks=$(if($manual){'NOT_EXECUTED'}else{'NOT_RERUN'})} | ConvertTo-Json -Depth 5
} catch {
    [Console]::Out.WriteLine(([ordered]@{status='FAIL';scope='archive-and-package-identity';error=$_.Exception.Message;milliseconds=$watch.ElapsedMilliseconds}|ConvertTo-Json -Compress))
    exit 1
} finally {
    if(Get-Command Stop-WorkloadReadWindow -ErrorAction SilentlyContinue){Stop-WorkloadReadWindow}
    if ($temporary -and [IO.Directory]::Exists($temporary)) {
        $absolute=[IO.Path]::GetFullPath($temporary);$temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')+'\'
        if (-not $absolute.StartsWith($temp,[StringComparison]::OrdinalIgnoreCase) -or -not [IO.Path]::GetFileName($absolute).StartsWith('JueMingR-verify-package-')) {throw 'Unsafe verification cleanup.'}
        Remove-Item -LiteralPath $absolute -Recurse -Force
    }
}
