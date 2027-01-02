# Local evidence only: a bounded record for the current executable input set.
# No timestamps, Git labels or an old PASS alone establish applicability.
function Get-WorkloadHash {
    param([string[]] $Rows)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($Rows -join "`n")))).Replace('-', '') }
    finally { $sha.Dispose() }
}
function Get-WorkloadEvidenceInput {
    param([string] $Root, $Identity)
    # Keep exact source bytes, assertions, fixtures, recipes and build options.
    # Documentation is not compiled; package assets remain in the build identity.
    # This deliberately invalidates more than a semantic dependency analyser.
    $retained=if($null -ne $script:WorkloadRetainedAssets){@($script:WorkloadRetainedAssets.files | ForEach-Object {$_.path})}else{@()}
    $rows = @($Identity.inputs | Where-Object { $path=($_ -split ':',2)[0]; $path -cnotin $retained -and -not (Test-WorkloadNonExecutableInput $path) })
    foreach ($directory in @('external/TerrariaRefs','external/Harmony')) {
        $location = Join-Path $Root $directory
        if (-not [IO.Directory]::Exists($location)) { throw ('Missing evidence dependency: ' + $directory) }
        $files = @(Get-ChildItem -LiteralPath $location -File | Sort-Object Name)
        if ($files.Count -eq 0) { throw ('Empty evidence dependency: ' + $directory) }
        foreach ($file in $files) { $rows += $directory + '/' + $file.Name + ':' + (Get-WorkloadFileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash }
    }
    $framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319'
    foreach ($name in @('clr.dll','mscorlib.dll')) {
        $rows += 'framework-x86/' + $name + ':' + (Get-WorkloadFileHash -LiteralPath (Join-Path $framework $name) -Algorithm SHA256).Hash
    }
    $rows += 'sdk:10.0.203;target:net472;x86;detection:Debug'
    $rows += 'os:' + [Environment]::OSVersion.VersionString + ';powershell:' + $PSVersionTable.PSVersion.ToString()
    # Hash only relevant build overrides; do not log unrelated private variables.
    $rows+=@(Get-WorkloadCompilationEnvironmentRows $Root $rows)
    $rows+=@(Get-WorkloadNativeContentRows $Root)
    $compilation=@(Get-WorkloadArchitectureCompilationInputs $Root $rows)
    return [ordered]@{ fingerprint = Get-WorkloadHash $rows; inputs = $rows; compilationInputs = $compilation }
}
function Get-WorkloadCompileInputs {
    param($InputIdentity)
    # Build identity follows compilation inputs, not the recipe that later
    # consumes a historical behavior conclusion. Architecture assertions are
    # part of the solution; other fixture projects prepare their own inputs.
    $ordinary=@($InputIdentity.inputs | Where-Object {
        $_ -match '^(src/|tests/JueMingR.ArchitectureTests/|eng/|external/|framework-x86/|sdk:|os:|environment:|Directory\.Build\.|global\.json:|JueMingR\.sln:|NuGet\.Config:|scripts/build\.ps1:|scripts/workload/DevelopmentEnvironment\.ps1:)'
    })
    # Live evidence identities carry the real evaluated graph. Historical
    # records keep their original rows; they are never upgraded or re-signed.
    $property=if($InputIdentity -is [Collections.IDictionary]){$InputIdentity.Contains('compilationInputs')}else{$null -ne $InputIdentity.PSObject.Properties['compilationInputs']}
    if($property){$ordinary+=@($InputIdentity.compilationInputs)}
    return @($ordinary|Sort-Object -Unique)
}
function Get-WorkloadCompileFingerprint {
    param($InputIdentity)
    return Get-WorkloadHash @(Get-WorkloadCompileInputs $InputIdentity)
}
function Get-WorkloadFixtureRecipeFingerprint {
    param([string]$Root)
    # Preparation binds its actual call/validation owners. Plan explanations
    # and aggregate accounting cannot make an already prepared Probe stale.
    $path=Join-Path $Root 'scripts/workload/Workload.Evidence.ps1'
    $text=[IO.File]::ReadAllText($path);$tokens=$null;$errors=$null
    $ast=[Management.Automation.Language.Parser]::ParseInput($text,[ref]$tokens,[ref]$errors)
    if($errors.Count){throw 'Unparseable fixture preparation recipe.'}
    $names=@('Get-WorkloadCompileInputs','Get-WorkloadCompileFingerprint','Get-WorkloadFixtureInputFingerprint','Ensure-WorkloadFixture','Test-WorkloadEvidenceOutputs','Write-WorkloadJson')
    $functions=@($ast.FindAll({param($node)$node -is [Management.Automation.Language.FunctionDefinitionAst]},$true) | Where-Object {$names -ccontains $_.Name})
    # Tiny controlled fixtures used by the lightweight recipe tests contain
    # statements rather than these owners; keep their complete bytes bound.
    if($functions.Count -eq 0){return Get-WorkloadHash @($text)}
    if($functions.Count -ne $names.Count){throw 'Incomplete fixture preparation owners.'}
    return Get-WorkloadBehaviorRecipeProjection 'scripts/workload/Workload.Evidence.ps1' (($functions | ForEach-Object {$_.Extent.Text}) -join "`n")
}
function Test-WorkloadEvidence {
    param($Evidence, [string] $Fingerprint, [string] $Name, [string] $Signature)
    if ($null -eq $Evidence) { return $false }
    foreach ($key in @('schemaVersion','status','inputFingerprint','name','signature','executionId','sourceCommit','sourceFingerprint','milliseconds','outputs')) {
        if ($null -eq $Evidence.PSObject.Properties[$key]) { return $false }
    }
    return $Evidence.schemaVersion -eq 2 -and $Evidence.status -ceq 'PASS' -and
        $Evidence.inputFingerprint -ceq $Fingerprint -and $Evidence.name -ceq $Name -and
        $Evidence.signature -ceq $Signature -and $Evidence.executionId -match '^[0-9a-f]{32}$' -and
        $Evidence.sourceCommit -match '^[0-9a-f]{40}$' -and $Evidence.sourceFingerprint -match '^[0-9A-F]{64}$' -and @($Evidence.outputs).Count -gt 0
}
function Get-WorkloadCheckInputs {
    param($InputIdentity, [string] $Name)
    $groups=@(Get-WorkloadCheckGroups $Name)
    $key=(Get-WorkloadHash @($InputIdentity.inputs))+'|'+$Name+'|'+($groups -join ',')
    if($script:WorkloadCheckInputCache.ContainsKey($key)){return $script:WorkloadCheckInputCache[$key]}
    $rows=@($InputIdentity.inputs | Where-Object {
        $path=($_ -split ':',2)[0]
        if (Test-WorkloadNonExecutableInput $path) { return $false }
        if ($path.StartsWith('native-content/',[StringComparison]::Ordinal)) {return Test-WorkloadNativeContentRow $path $Name}
        $leaves=@(Get-WorkloadPathChecks $path)
        if ($leaves.Count -and $path -cne 'tests/NativeWorldTextProbe/NativeQuickItemChecks.cs') {$leaves -contains $Name}
        elseif ($path -ceq 'tests/Workload/BusinessAssertionProtocol.cs') {$Name -notlike 'fixture-*' -and $Name -notlike 'workload-*'}
        elseif ($path -match '^scripts/workload/|^scripts/(build|test-workload-regressions|test-world-object-text)\.ps1$|^tests/Workload/') {$Name.StartsWith('workload-')}
        elseif ($groups -contains '*' -or $path -notmatch '^(src/|tests/|scripts/)') {$true}
        else {
            if(-not $script:WorkloadPathGroupCache.ContainsKey($path)){$script:WorkloadPathGroupCache[$path]=Get-WorkloadRoute @($path)}
            $route=$script:WorkloadPathGroupCache[$path]
            # Shared providers can add named consumers alongside ordinary
            # groups. Match both edges exactly as the execution plan does.
            $route.unknown.Count -gt 0 -or $route.groups -contains ('check:'+$Name) -or
                @($route.groups | Where-Object {$_ -ne 'core' -and $groups -contains $_}).Count -gt 0
        }
    })
    $script:WorkloadCheckInputCache[$key]=$rows
    return $rows
}
$script:WorkloadCheckInputCache=@{}
function Get-WorkloadCheckFingerprint {
    param($InputIdentity,[string] $Name)
    $groups=@(Get-WorkloadCheckGroups $Name)
    $key=(Get-WorkloadHash @($InputIdentity.inputs))+'|'+$Name+'|'+($groups -join ',')
    if($script:WorkloadProjectionCache.ContainsKey($key)){return $script:WorkloadProjectionCache[$key]}
    $fingerprint=Get-WorkloadHash @(Get-WorkloadCheckInputs $InputIdentity $Name)
    $script:WorkloadProjectionCache[$key]=$fingerprint
    return $fingerprint
}
function Test-WorkloadOriginalProjection {
    param($Evidence,[string] $Name)
    # Compatibility checks original bytes/identity; never rewrite an old receipt.
    return $Evidence.inputFingerprint -ceq (Get-WorkloadCheckFingerprint $Evidence $Name) -or
        $Evidence.inputFingerprint -ceq (Get-WorkloadLegacyCheckFingerprint $Evidence $Name)
}
function Write-WorkloadJson {
    param([string] $Path, $Value)
    [IO.Directory]::CreateDirectory((Split-Path -Parent $Path)) | Out-Null
    # A cancelled writer must not leave a parseable partial PASS.
    $temporary = $Path + '.pending'
    Release-WorkloadReadPath $Path
    Release-WorkloadReadPath $temporary
    [IO.File]::WriteAllText($temporary, ($Value | ConvertTo-Json -Depth 12), (New-Object Text.UTF8Encoding($false)))
    Move-Item -LiteralPath $temporary -Destination $Path -Force
}
function Read-WorkloadJson {
    param([string] $Path)
    if (-not [IO.File]::Exists($Path)) { return $null }
    try {
        if($null -eq $script:WorkloadReadWindow){return Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json}
        $entry=Get-WorkloadReadEntry $Path
        if(-not $entry.parsed){
            $entry.stream.Position=0
            $reader=New-Object IO.StreamReader($entry.stream,[Text.Encoding]::UTF8,$true,1024,$true)
            try{$entry.json=$reader.ReadToEnd() | ConvertFrom-Json;$entry.parsed=$true}finally{$reader.Dispose()}
        }
        return $entry.json
    }
    catch { return $null }
}
function Get-WorkloadClearedEnvironment {
    # These are fixture selectors, never inherited proof of a full scope.
    $known=(Read-WorkloadNativeDispatch).selectors
    $selectors=@(Get-ChildItem Env: | Where-Object {$known.Contains($_.Name) -or $_.Name -match '^(JUEMINGR|JMR)_.*(ONLY|SCOPE|PHASES?|SINGLE|CANDIDATE)$'})
    foreach ($item in $selectors) { if (!$known.Contains($item.Name)) {throw ('Unknown inherited workload selector: '+$item.Name)} }
    if ($env:JMR_INPUT_DIAGNOSTIC -or $env:JMR_INPUT_DIAGNOSTIC_WINDOW) {throw 'Diagnostic process switches are not ordinary workload inputs.'}
    return $selectors
}
function Get-WorkloadFixtureInputFingerprint {
    param([string] $Root, [string] $Project, $InputIdentity)
    # The two existing SDK fixtures use default local .cs plus literal linked
    # files / single-directory globs. Unknown imports/property-based includes
    # require review, rather than pretending this is an MSBuild dependency graph.
    $relative='tests/'+$Project+'/'+$Project+'.csproj'
    $projectPath=Join-Path $Root $relative;$directory=Split-Path -Parent $projectPath
    [xml]$xml=Get-Content -LiteralPath $projectPath -Raw -Encoding UTF8
    if ($xml.SelectNodes('//Import|//ProjectReference').Count -gt 0) {throw 'Unreviewed fixture input propagation.'}
    $files=@($projectPath)
    $patterns=@(('^tests/'+[regex]::Escape($Project)+'/.*\.cs$'),('^'+[regex]::Escape($relative)+'$'))
    $files+=@(Get-ChildItem -LiteralPath $directory -Recurse -File -Filter '*.cs' | Where-Object {$_.FullName -notmatch '[\\/](bin|obj)[\\/]'} | ForEach-Object {$_.FullName})
    foreach ($node in $xml.SelectNodes('//Compile[@Include]|//EmbeddedResource[@Include]')) {
        $include=[string]$node.Include
        if ($include.Contains('$') -or $include.Contains('**')) {throw 'Unreviewed fixture input expression.'}
        $parent=Split-Path -Parent $include
        if ($parent.Contains('*') -or $include.Contains('?')) {throw 'Unreviewed fixture input glob.'}
        $resolvedParent=if ($parent) {[IO.Path]::GetFullPath((Join-Path $directory $parent))} else {$directory}
        $full=Join-Path $resolvedParent (Split-Path -Leaf $include)
        $base=[IO.Path]::GetFullPath($Root).TrimEnd('\')+'\'
        if (-not $full.StartsWith($base,[StringComparison]::OrdinalIgnoreCase)) {throw 'Fixture input escapes repository.'}
        $linked=$full.Substring($base.Length).Replace('\','/')
        $patterns+='^'+[regex]::Escape($linked).Replace('\*','[^/]*')+'$'
        $files+=@(Get-ChildItem -Path $full -File -ErrorAction Stop | ForEach-Object {$_.FullName})
    }
    foreach ($name in @('Directory.Build.props','Directory.Build.targets','global.json')) {
        if ([IO.File]::Exists((Join-Path $Root $name))) {$files+=Join-Path $Root $name;$patterns+='^'+[regex]::Escape($name)+'$'}
    }
    $rows=@($files | Sort-Object -Unique | ForEach-Object {([IO.Path]::GetFullPath($_).Substring([IO.Path]::GetFullPath($Root).TrimEnd('\').Length+1).Replace('\','/'))+':'+(Get-WorkloadFileHash -LiteralPath $_ -Algorithm SHA256).Hash})
    $expected=@($InputIdentity.inputs | Where-Object {($_ -split ':',2)[0] -match ($patterns -join '|')})
    if ((@($rows | Sort-Object) -join '|') -cne (@($expected | Sort-Object) -join '|')) {throw 'Fixture compile inputs differ from the locked batch.'}
    return Get-WorkloadHash @($rows | Sort-Object)
}
function Ensure-WorkloadFixture {
    param([string] $Root,[string] $Project,$InputIdentity)
    $checks=Join-Path $Root 'artifacts/build/Debug/checks'
    $name=if($Project -ceq 'Phase0SFixtureTerraria'){'Terraria.exe'}else{$Project+'.exe'}
    $exe=Join-Path $checks ('bin/'+$Project+'/x86/Debug/net472/'+$name)
    $path=Join-Path $checks ($Project+'-preparation.json')
    $before=Get-WorkloadFixtureInputFingerprint $Root $Project $InputIdentity
    $compile=Get-WorkloadCompileFingerprint $InputIdentity
    $recipe=Get-WorkloadFixtureRecipeFingerprint $Root
    $previous=Read-WorkloadJson $path
    if($null -ne $previous -and $null -ne $previous.PSObject.Properties['recipeFingerprint'] -and $previous.recipeFingerprint -ceq $recipe -and $previous.fixtureFingerprint -ceq $before -and $previous.compileFingerprint -ceq $compile -and
        (Test-WorkloadEvidenceOutputs $Root $previous.outputs) -and @((Get-ChildItem -LiteralPath (Split-Path -Parent $exe) -File)).Count -eq @($previous.outputs).Count){
        Write-Host ('PREPARED fixture reused: '+$Project+'; original source='+$previous.sourceCommit)
        return $exe
    }
    Invoke-JmrDevelopmentCommand -Action { & dotnet.exe build (Join-Path $Root ('tests/'+$Project+'/'+$Project+'.csproj')) --configuration Debug --nologo -p:Platform=x86 "-p:JueMingRBuildRoot=$checks" } | Out-Host
    if($LASTEXITCODE -ne 0){throw ('Workload fixture build failed: '+$Project)}
    if($before -cne (Get-WorkloadFixtureInputFingerprint $Root $Project $InputIdentity)){throw 'Fixture inputs changed during compilation.'}
    $outputs=@(Get-ChildItem -LiteralPath (Split-Path -Parent $exe) -File | ForEach-Object {[ordered]@{path=$_.FullName;length=$_.Length;sha256=(Get-WorkloadFileHash -LiteralPath $_.FullName).Hash}})
    if($recipe -cne (Get-WorkloadFixtureRecipeFingerprint $Root)){throw 'Fixture compile recipe changed during preparation.'}
    Write-WorkloadJson $path ([ordered]@{fixtureFingerprint=$before;compileFingerprint=$compile;recipeFingerprint=$recipe;sourceCommit=[string](Invoke-WorkloadGit $Root @('rev-parse','HEAD'));outputs=$outputs})
    return $exe
}
function Test-WorkloadDependencyLayout {
    param([string] $Root,[string] $ChecksRoot)
    # A reused Integration proof is not the shared files its private child
    # consumes. A deleted/stale layout must be produced again before that child.
    $layout=Join-Path $ChecksRoot 'prediction-worker-layout'
    if(-not [IO.Directory]::Exists((Join-Path $layout 'prediction-materials')) -or @(Get-ChildItem -LiteralPath (Join-Path $layout 'prediction-materials') -Filter '*.image' -File).Count -eq 0){return $false}
    foreach($name in @('JueMingR.PredictionWorker','JueMingR.TerrariaHost','JueMingR.Platform','JueMingR.Features','JueMingR.Infrastructure')){
        $suffix=if($name -ceq 'JueMingR.PredictionWorker'){'.exe'}else{'.dll'}
        foreach($extension in @($suffix)+$(if($suffix -ceq '.exe'){@('.exe.config')}else{@()})){
            $source=Join-Path $Root ('artifacts/build/Debug/work/bin/'+$name+'/x86/Debug/net472/'+$name+$extension)
            $target=Join-Path $layout ($name+$extension)
            if(-not [IO.File]::Exists($source) -or -not [IO.File]::Exists($target) -or (Get-WorkloadFileHash $source).Hash -cne (Get-WorkloadFileHash $target).Hash){return $false}
        }
    }
    $harmony=Join-Path $layout '0Harmony.dll'
    return [IO.File]::Exists($harmony) -and (Get-WorkloadFileHash $harmony).Hash -ceq (Get-WorkloadFileHash (Join-Path $Root 'external/Harmony/0Harmony.dll')).Hash
}
function New-WorkloadCheckpointBatch {
    param([string] $Root, $Identity, $InputIdentity, [string[]] $Required, $Applicability=$null)
    $id=[Guid]::NewGuid().ToString('N')
    $path=Join-Path $Root ('artifacts/build/workload-checkpoints/'+$id+'/batch.json')
    $value=[ordered]@{batchId=$id;startedUtc=[DateTime]::UtcNow.ToString('o');sourceCommit=$Identity.commit;sourceFingerprint=$Identity.fingerprint;inputFingerprint=$InputIdentity.fingerprint;inputs=$InputIdentity.inputs;required=$Required}
    if ($null -ne $Applicability) {$value.applicabilityRecord=$Applicability.path;$value.applicabilitySha256=$Applicability.sha256}
    Write-WorkloadJson $path $value
    return [pscustomobject]@{id=$id;path=$path;sha256=(Get-WorkloadFileHash -LiteralPath $path -Algorithm SHA256).Hash}
}
function Start-WorkloadCheckpoint {
    param([string] $Root, $Batch, $Check, [string] $Signature)
    if ($Check.name -notmatch '^[A-Za-z0-9_-]+$') {throw 'Invalid checkpoint check name.'}
    $cleared=@(Get-WorkloadClearedEnvironment)
    $environment=@(Get-ChildItem Env: | Where-Object {$_.Name -match '^(DOTNET_|MSBUILD|COMPlus_|JUEMINGR|Configuration$|Platform$|DefineConstants$|TargetFramework$)' -and $_.Name -cnotin @($cleared|ForEach-Object {$_.Name})} | Sort-Object Name | ForEach-Object {$_.Name+':'+(Get-WorkloadHash @($_.Value))})
    $id=[Guid]::NewGuid().ToString('N')
    $path=Join-Path (Split-Path -Parent $Batch.path) ($id+'.json')
    $attempt=[pscustomobject][ordered]@{executionId=$id;name=$Check.name;status='PREPARING';signature=$Signature;executable=$Check.executable;arguments=@($Check.arguments);effectiveEnvironment=$environment;clearedSelectors=@($cleared | ForEach-Object {$_.Name} | Sort-Object);batchPath=$Batch.path;batchSha256=$Batch.sha256;path=$path;startedUtc=$null;endedUtc=$null;exitCode=$null;outputPath=($path+'.log');outputSha256=$null;beforeOutputs=@();outputs=@();milliseconds=0}
    Write-WorkloadJson $path $attempt
    # A tiny per-name retirement marker, not a rewrite of all historical cache.
    # Publish before compilation/launch so cancellation cannot revive old PASS.
    Write-WorkloadJson (Join-Path $Root ('artifacts/build/workload-checkpoints/latest-'+$Check.name+'.json')) ([ordered]@{executionId=$id;path=$path})
    return $attempt
}
function Complete-WorkloadCheckpointQualification {
    param([string] $Root, $Completed, $Batch)
    # Caller must first perform the real batch source/build/live stability check.
    # The completion receipt remains AWAITING; qualification is separate evidence
    # of that later check, never an invented execution or an aggregate PASS.
    if ((Get-WorkloadFileHash -LiteralPath $Batch.path -Algorithm SHA256).Hash -cne $Batch.sha256) {throw 'Checkpoint batch changed.'}
    foreach ($item in $Completed) {
        $receipt=Read-WorkloadJson $item.path
        if ($null -eq $receipt -or $receipt.status -cne 'EXECUTED_AWAITING_STABILITY' -or $receipt.exitCode -ne 0 -or -not (Test-WorkloadEvidenceOutputs $Root $receipt.outputs) -or
            -not [IO.File]::Exists($receipt.outputPath) -or (Get-WorkloadFileHash -LiteralPath $receipt.outputPath -Algorithm SHA256).Hash -cne $receipt.outputSha256) {throw 'Incomplete checkpoint cannot qualify.'}
        Write-WorkloadJson ($item.path+'.qualification.json') ([ordered]@{status='STABLE';executionId=$item.executionId;receiptSha256=(Get-WorkloadFileHash -LiteralPath $item.path -Algorithm SHA256).Hash;batchSha256=$Batch.sha256;qualifiedUtc=[DateTime]::UtcNow.ToString('o')})
    }
}
function Test-WorkloadCheckpointQualified {
    param([string] $Root, $Receipt)
    try {
    if ($null -eq $Receipt -or $null -eq $Receipt.PSObject.Properties['path']) {return $false}
    $latest=Read-WorkloadJson (Join-Path $Root ('artifacts/build/workload-checkpoints/latest-'+$Receipt.name+'.json'))
    $qualified=Read-WorkloadJson ($Receipt.path+'.qualification.json')
    if ($null -eq $latest -or $null -eq $qualified -or $latest.executionId -cne $Receipt.executionId -or $latest.path -cne $Receipt.path -or
        $Receipt.status -cne 'EXECUTED_AWAITING_STABILITY' -or $Receipt.exitCode -ne 0 -or -not $Receipt.startedUtc -or -not $Receipt.endedUtc -or
        $qualified.status -cne 'STABLE' -or $qualified.executionId -cne $Receipt.executionId -or $qualified.batchSha256 -cne $Receipt.batchSha256 -or
        -not [IO.File]::Exists($Receipt.path) -or (Get-WorkloadFileHash -LiteralPath $Receipt.path -Algorithm SHA256).Hash -cne $qualified.receiptSha256 -or
        -not [IO.File]::Exists($Receipt.batchPath) -or (Get-WorkloadFileHash -LiteralPath $Receipt.batchPath -Algorithm SHA256).Hash -cne $Receipt.batchSha256 -or
        -not [IO.File]::Exists($Receipt.outputPath) -or (Get-WorkloadFileHash -LiteralPath $Receipt.outputPath -Algorithm SHA256).Hash -cne $Receipt.outputSha256) {return $false}
    return Test-WorkloadEvidenceOutputs $Root $Receipt.outputs
    } catch {return $false}
}
function Restore-WorkloadCheckpointEvidence {
    param([string] $Root, $Identity, $InputIdentity, [string] $Name, [string] $Signature, [string] $DetectionCommit)
    # The ordinary runner calls this only after its current source/build lock
    # check. A previous completed sibling can then gain a new qualification;
    # its original execution ID, command, times and receipt remain unchanged.
    try {
        $latest=Read-WorkloadJson (Join-Path $Root ('artifacts/build/workload-checkpoints/latest-'+$Name+'.json'))
        if ($null -eq $latest) {return $null}
        $receipt=Read-WorkloadJson $latest.path
        if ($null -eq $receipt -or $receipt.status -cne 'EXECUTED_AWAITING_STABILITY' -or $receipt.executionId -cne $latest.executionId -or
            $receipt.name -cne $Name -or $receipt.signature -cne $Signature -or $receipt.exitCode -ne 0 -or -not $receipt.startedUtc -or -not $receipt.endedUtc) {return $null}
        $originalBatch=Read-WorkloadJson $receipt.batchPath
        if ($null -eq $originalBatch -or $originalBatch.sourceCommit -cne $Identity.commit -or $originalBatch.sourceFingerprint -cne $Identity.fingerprint -or
            $originalBatch.inputFingerprint -cne $InputIdentity.fingerprint -or (Get-WorkloadHash @($originalBatch.inputs)) -cne $InputIdentity.fingerprint -or
            -not (Test-WorkloadLiveArtifacts $receipt.outputs $true) -or @($receipt.beforeOutputs).Count -ne @($receipt.outputs).Count) {return $null}
        foreach ($output in $receipt.outputs) {
            $before=@($receipt.beforeOutputs | Where-Object {$_.livePath -ceq $output.livePath -and $_.sha256 -ceq $output.sha256 -and $_.length -eq $output.length})
            if ($before.Count -ne 1) {return $null}
        }
        Complete-WorkloadCheckpointQualification $Root @($receipt) ([pscustomobject]@{path=$receipt.batchPath;sha256=$receipt.batchSha256})
        if (-not (Test-WorkloadCheckpointQualified $Root $receipt)) {return $null}
        return [pscustomobject][ordered]@{schemaVersion=2;name=$Name;status='PASS';inputFingerprint=(Get-WorkloadCheckFingerprint $InputIdentity $Name);signature=$Signature;allInputFingerprint=$InputIdentity.fingerprint;inputs=$originalBatch.inputs;executionId=$receipt.executionId;executedUtc=$receipt.endedUtc;startedUtc=$receipt.startedUtc;checkpointPath=$receipt.path;sourceCommit=$originalBatch.sourceCommit;sourceFingerprint=$originalBatch.sourceFingerprint;detectionCommit=$DetectionCommit;outputs=$receipt.outputs;milliseconds=$receipt.milliseconds}
    } catch {return $null}
}
function Test-WorkloadOutputs {
    param([string] $WorkRoot, $Outputs)
    if (@($Outputs).Count -eq 0) { return $false }
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($output in $Outputs) {
        $path = [IO.Path]::GetFullPath((Join-Path $WorkRoot $output.path))
        if (-not $path.StartsWith([IO.Path]::GetFullPath($WorkRoot).TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -or
            -not $seen.Add($path) -or -not [IO.File]::Exists($path) -or
            (Get-Item -LiteralPath $path).Length -ne $output.length -or
            (Get-WorkloadFileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $output.sha256) { return $false }
    }
    $actual = @(Get-ChildItem -LiteralPath (Join-Path $WorkRoot 'bin') -Recurse -File)
    return $actual.Count -eq $seen.Count
}
function Test-WorkloadCoverage {
    param($Workload, [string[]] $Required, [string] $Fingerprint)
    if ($null -eq $Workload) { return $false }
    foreach ($key in @('status','mode','inputFingerprint','requiredChecks','results','checkCount')) {
        if ($null -eq $Workload.PSObject.Properties[$key]) { return $false }
    }
    if ($Workload.status -cne 'PASS' -or $Workload.mode -ceq 'Feedback' -or $Workload.inputFingerprint -cne $Fingerprint) { return $false }
    $names = @($Workload.results | ForEach-Object { $_.name })
    if ($names.Count -ne @($names | Sort-Object -Unique).Count -or $Workload.checkCount -ne $names.Count) { return $false }
    if ((@($Required | Sort-Object) -join '|') -cne (@($Workload.requiredChecks | Sort-Object) -join '|')) { return $false }
    foreach ($name in $Required) {
        $found = @($Workload.results | Where-Object { $_.name -ceq $name -and $_.result -ceq 'PASS' -and $_.disposition -in @('EXECUTED','REUSED','QUALIFIED') })
        if ($found.Count -ne 1) { return $false }
        if ($found[0].disposition -ceq 'QUALIFIED' -and ($null -eq $found[0].PSObject.Properties['qualificationId'] -or $found[0].qualificationId -notmatch '^[0-9a-f]{32}$')) {return $false}
    }
    return $names.Count -eq $Required.Count
}
function Get-WorkloadInputDifferences {
    param($OldInputs, $NewInputs)
    $old=@{};$new=@{}
    foreach ($pair in @(@{rows=$OldInputs;map=$old},@{rows=$NewInputs;map=$new})) {
        foreach ($row in $pair.rows) {
            $index=if ($row.StartsWith('environment:')) {$row.LastIndexOf(':')} else {$row.IndexOf(':')}
            if ($index -le 0) {throw 'Malformed executable input row.'}
            $key=$row.Substring(0,$index)
            if ($pair.map.ContainsKey($key)) {throw 'Duplicate executable input key.'}
            $pair.map[$key]=$row.Substring($index+1)
        }
    }
    foreach ($key in @(@($old.Keys)+@($new.Keys) | Sort-Object -Unique)) {
        $before=if ($old.ContainsKey($key)) {$old[$key]} else {'<absent>'}
        $after=if ($new.ContainsKey($key)) {$new[$key]} else {'<absent>'}
        if ($before -cne $after) {$key+'|'+$before+'|'+$after}
    }
}
function Read-WorkloadApplicability {
    param([string] $Root, [string] $Path, $Identity, $InputIdentity, [string[]] $Required)
    $record=Read-WorkloadJson $Path
    if ($null -eq $record -or $record.schema -cne 'fixed-workload-applicability-1' -or $record.qualificationId -notmatch '^[0-9a-f]{32}$' -or
        $record.commit -cne $Identity.commit -or $record.sourceFingerprint -cne $Identity.fingerprint -or $record.inputFingerprint -cne $InputIdentity.fingerprint) {throw 'Applicability candidate/input lock mismatch.'}
    if ((@($record.requiredChecks | Sort-Object) -join '|') -cne (@($Required | Sort-Object) -join '|') -or
        (@($record.decisions.name | Sort-Object) -join '|') -cne (@($Required | Sort-Object) -join '|')) {throw 'Applicability does not cover the actual cumulative plan.'}
    if (-not [IO.File]::Exists($record.legacyCachePath) -or (Get-WorkloadFileHash -LiteralPath $record.legacyCachePath).Hash -cne $record.legacyCacheSha256) {throw 'Original applicability cache changed.'}
    $legacy=Read-WorkloadJson $record.legacyCachePath
    if ($null -eq $legacy -or $legacy.schemaVersion -ne 2) {throw 'Original applicability cache invalid.'}
    foreach ($set in $record.inputSets) {
        $sources=@($legacy.results | Where-Object {$_.allInputFingerprint -ceq $set.fingerprint})
        if ($sources.Count -eq 0 -or (Get-WorkloadHash @($sources[0].inputs)) -cne $set.fingerprint -or
            (@(Get-WorkloadInputDifferences $sources[0].inputs $InputIdentity.inputs) -join "`n") -cne (@($set.differences) -join "`n")) {throw 'Unexplained original-to-candidate input difference.'}
        if (@($set.differences | Where-Object {$_ -match '^(environment:|os\||sdk\||framework-x86/|external/)'}).Count -gt 0) {throw 'Changed environment/dependency/symbol inputs are outside fixed source qualification.'}
    }
    $additional=@()
    foreach ($decision in $record.decisions) {
        if ($decision.action -cnotin @('EXECUTE','QUALIFIED')) {throw 'Invalid fixed applicability action.'}
        if ($decision.action -ceq 'QUALIFIED' -and (-not $decision.reason -or $decision.originalExecutionId -notmatch '^[0-9a-f]{32}$')) {throw 'Qualification requires the original execution and reviewed reason.'}
    }
    foreach ($name in @($record.additionalChecks)) {
        $additional+=@(Get-WorkloadAdditionalCheck $Root $name)
    }
    $known=@($Required)+@($additional | ForEach-Object {$_.name})
    foreach ($decision in $record.decisions) {
        foreach ($dependency in $decision.requiresCurrent) {if ($known -notcontains $dependency -or $dependency -ceq $decision.name) {throw 'Unknown/circular current qualification proof.'}}
        if($decision.action -ceq 'QUALIFIED'){
            $original=@($legacy.results | Where-Object {$_.name -ceq $decision.name -and $_.executionId -ceq $decision.originalExecutionId})
            if($original.Count -ne 1){throw 'Qualification original execution is missing/ambiguous.'}
            if(-not (Test-WorkloadBehaviorRecipes $Root $original[0] $InputIdentity $decision.name)){throw ('Changed/unknown behavior recipe requires current validation: '+$decision.name)}
            $profile=if($record.PSObject.Properties['qualificationProfile']){[string]$record.qualificationProfile}else{''}
            # This task profile owns only Strategy's reviewed delta. Other
            # unchanged decisions retain ordinary projection qualification.
            if(($profile -ceq 'issue112-lifetime-delta-20261008' -and $decision.name -ceq 'native-NpcStrategy') -or
                (Get-WorkloadCheckFingerprint $original[0] $decision.name) -cne (Get-WorkloadCheckFingerprint $InputIdentity $decision.name)){
                $policy=Get-WorkloadQualificationPolicy $profile $decision.name @(Get-WorkloadInputDifferences $original[0].inputs $InputIdentity.inputs)
                if($null -eq $policy){throw ('Changed related inputs require execution or an explicit reviewed task proof: '+$decision.name)}
                foreach($proof in $policy.requiresCurrent){if($decision.requiresCurrent -cnotcontains $proof -or $known -cnotcontains $proof){throw 'Task delta proof is incomplete.'}}
            }
        }
    }
    return [pscustomobject]@{record=$record;path=[IO.Path]::GetFullPath($Path);sha256=(Get-WorkloadFileHash -LiteralPath $Path).Hash;legacy=$legacy;additional=$additional}
}
# A single pointer preserves an explicitly adopted finite lock outside the
# Debug root that build owns and replaces. It is not historical qualification.
function Read-WorkloadApplicabilityPointer {
    param([string] $Root,$Identity,$InputIdentity)
    $path=Join-Path $Root 'artifacts/build/workload-checkpoints/current-applicability.json'
    if (-not [IO.File]::Exists($path)) {return $null}
    $value=Read-WorkloadJson $path
    if ($null -eq $value -or -not [IO.File]::Exists($value.path) -or
        (Get-WorkloadFileHash -LiteralPath $value.path).Hash -cne $value.sha256) {throw 'Saved finite applicability pointer is damaged/changed; review bounded obligations.'}
    $original=Read-WorkloadJson $value.path
    if($null -eq $original -or $original.schema -cne 'fixed-workload-applicability-1'){throw 'Saved finite applicability original is damaged.'}
    # Ordinary edits expire a candidate lock; they do not corrupt its original
    # evidence. Never adopt or rewrite that lock for the new candidate.
    if ($value.commit -cne $Identity.commit -or $value.sourceFingerprint -cne $Identity.fingerprint -or $value.inputFingerprint -cne $InputIdentity.fingerprint) {
        Write-Host ('STALE applicability: '+$value.path+'; preserved, not used for this candidate. New feedback has no delivery qualification.')
        return $null
    }
    return $value.path
}
function Save-WorkloadApplicabilityPointer {
    param([string] $Root,$Identity,$InputIdentity,[string] $Path)
    Write-WorkloadJson (Join-Path $Root 'artifacts/build/workload-checkpoints/current-applicability.json') ([ordered]@{
        path=[IO.Path]::GetFullPath($Path);sha256=(Get-WorkloadFileHash -LiteralPath $Path).Hash;commit=$Identity.commit;sourceFingerprint=$Identity.fingerprint;inputFingerprint=$InputIdentity.fingerprint
    })
}
function Get-WorkloadQualifiedOriginal {
    param([string] $Root, $Applicability, $Check, $InputIdentity)
    try {
        $decision=@($Applicability.record.decisions | Where-Object {$_.name -ceq $Check.name -and $_.action -ceq 'QUALIFIED'})
        if ($decision.Count -ne 1) {return $null}
        $found=@($Applicability.legacy.results | Where-Object {$_.name -ceq $Check.name -and $_.executionId -ceq $decision[0].originalExecutionId})
        if ($found.Count -ne 1) {return $null};$original=$found[0]
        $signature=Get-WorkloadHash (@($Check.executable)+@($Check.arguments))
        if (-not (Test-WorkloadEvidence $original $original.inputFingerprint $Check.name $signature) -or
            -not (Test-WorkloadOriginalProjection $original $Check.name) -or
            -not (Test-WorkloadBehaviorRecipes $Root $original $InputIdentity $Check.name) -or
            @($Applicability.record.inputSets | Where-Object {$_.fingerprint -ceq $original.allInputFingerprint}).Count -ne 1 -or
            -not (Test-WorkloadLatestAttempt $Root $original $Check.name $signature) -or
            -not (Test-WorkloadEvidenceOutputs $Root $original.outputs)) {return $null}
        $absent=@($original.outputs | ForEach-Object {Split-Path -Parent $_.livePath} | Sort-Object -Unique | Where-Object {-not [IO.Directory]::Exists($_)})
        if (-not (Test-WorkloadLiveArtifacts $original.outputs $false $absent)) {return $null}
        return $original
    } catch {return $null}
}
function Test-WorkloadLatestAttempt {
    param([string] $Root,$Evidence,[string] $Name,[string] $Signature)
    # Both direct reuse and cross-candidate qualification honor the same
    # retirement marker. A matching stable success is not a blanket veto;
    # later incomplete/failed/corrupt/different attempts still retire old PASS.
    try {
        $latestPath=Join-Path $Root ('artifacts/build/workload-checkpoints/latest-'+$Name+'.json')
        $hasCheckpoint=$null -ne $Evidence.PSObject.Properties['checkpointPath']
        if (-not [IO.File]::Exists($latestPath)) {return -not $hasCheckpoint}
        $latest=Read-WorkloadJson $latestPath
        if ($null -eq $latest -or $null -eq $latest.PSObject.Properties['path'] -or $null -eq $latest.PSObject.Properties['executionId']) {return $false}
        if ($hasCheckpoint -and $latest.path -cne $Evidence.checkpointPath) {return $false}
        $receipt=Read-WorkloadJson $latest.path
        return $latest.executionId -ceq $Evidence.executionId -and (Test-WorkloadCheckpointQualified $Root $receipt) -and
            $receipt.name -ceq $Name -and $receipt.signature -ceq $Signature
    } catch {return $false}
}
function Get-WorkloadAssertionHost {
    param([string] $Name)
    if($Name -cin @('native-CombatExperimentsCpu','native-SocialEquipmentCpu','native-ExplorationCpu')){return 'NativeWorldTextProbe.exe'}
    # Only these current scopes have typed assertions and audited scene
    # aggregation. Legacy string/catch-all adapters remain unknown on failure.
    # This is an actual launch/protocol owner, so it stays in the bound recipe.
    if($Name -cin @('native-RuntimeFailureBuildCpu','native-RuntimeFailureBuildManualCpu','native-RuntimeFailureBuildWorldCpu','native-RuntimeFailureBuildReceiptCpu')){return 'NativeWorldTextProbe.exe'}
    if($Name -cin @('native-CombatEffectsBetsyFlameCpu','native-CombatEffectsArcSwingCpu','native-CombatEffectsHomingEffectCpu','native-CombatEffectsJoustingLanceCpu','native-CombatEffectsWhipStarCpu','native-CombatEffectsThornCpu')){return 'NativeWorldTextProbe.exe'}
    if($Name -cin @('native-DirectionalControl','native-NpcSelectedContinuation','native-TerrainLine')){return 'NativeWorldTextProbe.exe'}
    if($Name -cin @('native-MovementJumpCpu','native-MovementSmartFallCpu','native-MovementDashCpu','native-MovementTeleportCpu','native-NpcEyeBoss','native-NpcSnowman','native-RuntimeFailureCpu','native-RuntimeFailureActiveCpu','native-JourneyCloseCpu','native-RuntimeFailureToolsCpu','native-RuntimeFailureQuickCpu','native-RuntimeFailureLoansCpu','native-RuntimeFailureWorldCpu','native-CombatTerrainKnowledgeCpu','native-CombatShotFacingCpu','native-CombatShotBirthOrderCpu','native-CombatNailDetachCpu','native-NpcReviewedStool','native-NpcReviewedParticle','native-CombatEffectsNailCpu','native-CombatEffectsPiranhaCpu','native-CombatEffectsPhoenixCpu','native-CombatEffectsSpecialArrowCpu','native-CombatEffectsAttachedShotCpu','native-CombatEffectsPhantasmEchoCpu')){return 'NativeWorldTextProbe.exe'}
    return $null
}
function Invoke-WorkloadProcess {
    param([string] $Name, [string] $Executable, [string[]] $Arguments, $Checkpoint=$null)
    if (-not [IO.File]::Exists($Executable)) { throw ('Missing check executable: ' + $Name) }
    $previousPreference = $ErrorActionPreference
    $exitCode = $null
    $onlyVariables = @(Get-WorkloadClearedEnvironment)
    $writer=$null
    $assertionContext=[Environment]::GetEnvironmentVariable('JUEMINGR_WORKLOAD_ASSERTION_CONTEXT')
    $scopeContext=[Environment]::GetEnvironmentVariable('JUEMINGR_WORKLOAD_SCOPE_CONTEXT')
    $protocolLines=New-Object 'System.Collections.Generic.List[string]'
    $leafLines=New-Object 'System.Collections.Generic.List[string]'
    $hostName=[IO.Path]::GetFileName($Executable)
    $nativeHost=$hostName -ceq 'NativeWorldTextProbe.exe'
    $expectedLeaf=if($nativeHost){Get-WorkloadExpectedNativeLeaf $Name}else{$null}
    $leafContext=if($nativeHost){$Name+'|'+$(if($null -ne $Checkpoint){$Checkpoint.executionId}else{[Guid]::NewGuid().ToString('N')})+'|'+(Get-WorkloadFileHash $Executable).Hash+'|'+(Get-WorkloadHash (@($Executable)+@($Arguments)))}else{$null}
    $supportsAssertion=$null -ne $Checkpoint -and $hostName -ceq (Get-WorkloadAssertionHost $Name)
    $expectedContext=if($supportsAssertion){$Name+'|'+$Checkpoint.executionId+'|'+(Get-WorkloadFileHash $Executable).Hash+'|'+(Get-WorkloadHash (@($Executable)+@($Arguments)))}else{$null}
    if ($null -ne $Checkpoint) {
        $Checkpoint.clearedSelectors=@($onlyVariables | ForEach-Object {$_.Name} | Sort-Object)
        $Checkpoint.effectiveEnvironment=@(Get-ChildItem Env: | Where-Object {$_.Name -match '^(DOTNET_|MSBUILD|COMPlus_|JUEMINGR|Configuration$|Platform$|DefineConstants$|TargetFramework$)' -and $_.Name -cnotin @($onlyVariables|ForEach-Object {$_.Name})} | Sort-Object Name | ForEach-Object {$_.Name+':'+(Get-WorkloadHash @($_.Value))})
        $Checkpoint.status='RUNNING';$Checkpoint.startedUtc=[DateTime]::UtcNow.ToString('o')
        Write-WorkloadJson $Checkpoint.path $Checkpoint
        $writer=New-Object IO.StreamWriter($Checkpoint.outputPath,$false,(New-Object Text.UTF8Encoding($false)))
    }
    try {
        [Environment]::SetEnvironmentVariable('JUEMINGR_WORKLOAD_ASSERTION_CONTEXT',$expectedContext)
        [Environment]::SetEnvironmentVariable('JUEMINGR_WORKLOAD_SCOPE_CONTEXT',$leafContext)
        foreach ($variable in $onlyVariables) { Remove-Item -LiteralPath ('Env:'+$variable.Name) }
        # Windows PowerShell can promote ordinary native stderr to an error
        # under the package entry's 2>&1 capture. Keep that output, but decide
        # success only from this invocation's exit, never a stale prior value.
        $ErrorActionPreference = 'Continue'
        $global:LASTEXITCODE = $null
        & $Executable @Arguments 2>&1 | ForEach-Object {
            if ([string]$_ -match '^JMR-(ASSERTION|FAULT)-') {$protocolLines.Add([string]$_)}
            if ([string]$_ -match '^JMR-LEAF-') {$leafLines.Add([string]$_)}
            if ($null -ne $writer) {$writer.WriteLine([string]$_);$writer.Flush()}
            if ($_ -is [Management.Automation.ErrorRecord]) {Write-Error -ErrorRecord $_ -ErrorAction Continue} else {$_ | Out-Host}
        }
        $exitCode = $global:LASTEXITCODE
    } finally { if ($null -ne $writer) {$writer.Dispose()};[Environment]::SetEnvironmentVariable('JUEMINGR_WORKLOAD_ASSERTION_CONTEXT',$assertionContext);[Environment]::SetEnvironmentVariable('JUEMINGR_WORKLOAD_SCOPE_CONTEXT',$scopeContext);foreach ($variable in $onlyVariables) { Set-Item -LiteralPath ('Env:'+$variable.Name) -Value $variable.Value }; $ErrorActionPreference = $previousPreference }
    $leafValid=if($expectedLeaf){$leafLines.Count -eq 1 -and $leafLines[0] -ceq ('JMR-LEAF-V1|'+$leafContext+'|'+$expectedLeaf) -and (Get-WorkloadFileHash $Executable).Hash -ceq ($leafContext -split '\|')[2]}else{$leafLines.Count -eq 0}
    $faultPrefix='JMR-FAULT-V1|'+$expectedContext+'|'
    $hostExceptionType=if($supportsAssertion -and $exitCode -eq 1 -and $protocolLines.Count -eq 1 -and $protocolLines[0].StartsWith($faultPrefix,[StringComparison]::Ordinal)){$protocolLines[0].Substring($faultPrefix.Length)}else{$null}
    $hostStable=$supportsAssertion -and (Get-WorkloadFileHash $Executable).Hash -ceq ($expectedContext -split '\|')[2]
    $failureKind=if($exitCode -eq 3 -and $hostStable -and $protocolLines.Count -eq 1 -and $protocolLines[0] -ceq ('JMR-ASSERTION-V1|'+$expectedContext)){'BusinessAssertion'}elseif($hostStable -and $hostExceptionType -cmatch '^[A-Za-z0-9_.+`]+$'){'HostException'}elseif($protocolLines.Count){'ProtocolFailure'}elseif($null -eq $exitCode){'MissingExit'}else{'UnknownExit'}
    if($exitCode -eq 0 -and !$leafValid){$failureKind='ProtocolFailure'}
    if ($null -ne $Checkpoint) {
        $Checkpoint.endedUtc=[DateTime]::UtcNow.ToString('o');$Checkpoint.exitCode=$exitCode
        $Checkpoint.status=if ($null -ne $exitCode -and $exitCode -eq 0 -and $leafValid) {'EXECUTED_AWAITING_STABILITY'} else {'FAILED'}
        $Checkpoint.outputSha256=(Get-WorkloadFileHash -LiteralPath $Checkpoint.outputPath -Algorithm SHA256).Hash
        $Checkpoint | Add-Member -MemberType NoteProperty -Name failureKind -Value $(if($exitCode -eq 0 -and $protocolLines.Count -eq 0 -and $leafValid){$null}else{$failureKind}) -Force
        $Checkpoint | Add-Member -MemberType NoteProperty -Name actualLeaf -Value $(if($leafValid){$expectedLeaf}else{$null}) -Force
        $Checkpoint | Add-Member -MemberType NoteProperty -Name hostExceptionType -Value $(if($failureKind -ceq 'HostException'){$hostExceptionType}else{$null}) -Force
        Write-WorkloadJson $Checkpoint.path $Checkpoint
    }
    if ($null -eq $exitCode) { throw ("Workload check $Name did not produce a process exit code.") }
    if ($exitCode -ne 0 -or $protocolLines.Count -or !$leafValid) {
        $failure=New-Object InvalidOperationException("Workload check $Name failed with exit $exitCode ($failureKind).")
        $failure.Data['WorkloadFailureKind']=$failureKind
        throw $failure
    }
}
function Get-WorkloadEvidenceOutputs {
    param([string] $Root, $Record, [string] $Executable, [string[]] $Arguments=@())
    $paths = @($Record.outputs | ForEach-Object { Join-Path (Join-Path $Root 'artifacts/build/Debug/work') $_.path })
    $paths += $Executable
    $paths += @($Arguments | Where-Object {[IO.File]::Exists($_)})
    if ($Executable.StartsWith((Join-Path $Root 'artifacts/build/Debug/checks'), [StringComparison]::OrdinalIgnoreCase)) {
        $paths += @(Get-ChildItem -LiteralPath (Split-Path -Parent $Executable) -File | ForEach-Object {$_.FullName})
    }
    foreach ($path in @($paths | Sort-Object -Unique)) {
        [ordered]@{path=$path; length=(Get-Item -LiteralPath $path).Length; sha256=(Get-WorkloadFileHash -LiteralPath $path -Algorithm SHA256).Hash}
    }
}
function Save-WorkloadArtifacts {
    param([string] $Root, $Outputs)
    # Content-addressed snapshots preserve the actual original execution bytes
    # when a later compile changes only an unrelated leaf test or Git metadata.
    # No old binary is relabelled as the current build or shipped in a package.
    $key = Get-WorkloadHash @($Outputs | ForEach-Object {$_.path+':'+$_.sha256})
    $directory = Join-Path $Root ('artifacts/build/evidence-artifacts/'+$key)
    $probeIndex=0
    foreach($output in $Outputs){
        $oldPath=Join-Path $directory ([string]$probeIndex+'-'+[IO.Path]::GetFileName($output.path));$probeIndex++
        if([IO.File]::Exists($oldPath) -and (Get-WorkloadFileHash $oldPath).Hash -cne $output.sha256){
            # Preserve the damaged original. A new successful execution gets
            # a distinct owned archive, never repairs/relabels old evidence.
            $directory=Join-Path $Root ('artifacts/build/evidence-artifacts/'+(Get-WorkloadHash @($key,[Guid]::NewGuid().ToString('N'))))
            break
        }
    }
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $index=0
    foreach ($output in $Outputs) {
        $path=Join-Path $directory ([string]$index+'-'+[IO.Path]::GetFileName($output.path)); $index++
        if (-not [IO.File]::Exists($path) -or (Get-WorkloadFileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $output.sha256) {
            $temporary=$path+'.pending.'+[Guid]::NewGuid().ToString('N')
            [IO.File]::Copy($output.path,$temporary,$false)
            if ((Get-WorkloadFileHash -LiteralPath $temporary -Algorithm SHA256).Hash -cne $output.sha256) {throw 'Execution artifact changed while archiving.'}
            # End the temporary's read lease before promoting that owned file.
            # Source and original archive leases remain protected for the phase.
            Release-WorkloadReadPath $temporary
            Move-Item -LiteralPath $temporary -Destination $path
        }
        [ordered]@{path=$path;livePath=$output.path;length=$output.length;sha256=$output.sha256}
    }
}
function Remove-UnusedWorkloadArtifacts {
    param([string] $Root, $Entries, [switch] $Collect, [AllowEmptyCollection()][string[]] $RetainedRecords=@())
    # A regular build lacks the external task-retention list. It neither
    # deletes archives nor scans all historical recovery records each time.
    if(-not $Collect){return}
    if(-not $PSBoundParameters.ContainsKey('RetainedRecords')){throw 'Explicit collection requires a declared retention list (including an explicitly empty list).'}
    $repository=[IO.Path]::GetFullPath($Root).TrimEnd('\')+'\'
    $base=[IO.Path]::GetFullPath((Join-Path $Root 'artifacts/build/evidence-artifacts')).TrimEnd('\')+'\'
    if (-not [IO.Directory]::Exists($base)) { return }
    # FullName is lexical on Windows: a junction above a hash directory can
    # otherwise make an apparently local deletion affect external files.
    $rootPath=$repository.TrimEnd('\')
    for($ancestor=Get-Item -LiteralPath $base;$null -ne $ancestor -and $ancestor.FullName.Length -ge $rootPath.Length;$ancestor=$ancestor.Parent){
        if($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint){return}
    }
    foreach($record in $RetainedRecords){
        if(-not $record){throw 'Empty retention record path.'}
        $path=[IO.Path]::GetFullPath($record)
        if(-not $path.StartsWith($repository,[StringComparison]::OrdinalIgnoreCase) -or -not [IO.File]::Exists($path)){throw ('Missing/outside retention record: '+$record)}
        $file=Get-Item -LiteralPath $path
        for($ancestor=$file;$null -ne $ancestor -and $ancestor.FullName.Length -ge $rootPath.Length;$ancestor=$(if($ancestor -is [IO.FileInfo]){$ancestor.Directory}else{$ancestor.Parent})){
            if($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint){throw ('Reparse retention record: '+$record)}
        }
        # Prove readability before any deletion, even if JSON is incomplete.
        $null=[IO.File]::ReadAllText($path)
    }
    $used=New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach($entry in $Entries){foreach($output in $entry.outputs){[void]$used.Add([IO.Path]::GetFullPath((Split-Path -Parent $output.path)))}}
    $queue=New-Object 'System.Collections.Generic.Queue[object]'
    $seen=New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $recordHashes=@{}
    $records=@($RetainedRecords)+@(Join-Path $Root 'artifacts/build/workload-evidence.json')+@(Join-Path $Root 'artifacts/build/Debug/build-record.json')+@(Join-Path $Root 'artifacts/build/Release/build-record.json')
    $checkpoints=Join-Path $Root 'artifacts/build/workload-checkpoints'
    if([IO.Directory]::Exists($checkpoints)){
        $records+=@(Get-ChildItem -LiteralPath $checkpoints -Recurse -File | Where-Object {$_.Extension -eq '.json' -or $_.Name -like '*.pending'} | ForEach-Object {$_.FullName})
    }
    # The three conventional roots are optional only when never created.
    # Explicit retention/checkpoint roots and declared record edges are required.
    foreach($record in $records){if([IO.File]::Exists($record) -or $RetainedRecords -contains $record){$queue.Enqueue([pscustomobject]@{path=$record;sha256=$null})}}
    $locks=New-Object 'System.Collections.Generic.List[object]'
    try {
    Initialize-WorkloadCleanupLease
    # Hold each archive ancestor before traversing any record/deletion target.
    # OPEN_REPARSE_POINT validates the actual leased object, even after a swap.
    for($ancestor=Get-Item -LiteralPath $base;$null -ne $ancestor -and $ancestor.FullName.Length -ge $rootPath.Length;$ancestor=$ancestor.Parent){
        $locks.Add([JueMingR.WorkloadDeleteLease]::new($ancestor.FullName,$true,$false))
    }
    while($queue.Count){
        $edge=$queue.Dequeue();$path=[IO.Path]::GetFullPath($edge.path)
        if(-not $seen.Add($path)){
            # Every declared edge keeps its integrity obligation, including
            # a cycle or a second incoming edge to an already parsed record.
            if($edge.sha256 -and $recordHashes[$path] -cne $edge.sha256){throw ('Required retention edge digest mismatch: '+$path)}
            continue
        }
        if(-not $path.StartsWith($repository,[StringComparison]::OrdinalIgnoreCase) -or -not [IO.File]::Exists($path)){throw ('Required retention edge missing/outside: '+$path)}
        $file=Get-Item -LiteralPath $path
        for($ancestor=$file;$null -ne $ancestor -and $ancestor.FullName.Length -ge $rootPath.Length;$ancestor=$(if($ancestor -is [IO.FileInfo]){$ancestor.Directory}else{$ancestor.Parent})){
            if($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint){throw ('Reparse retention edge: '+$path)}
        }
        # Keep the record bytes read-only through deletion. A required index
        # cannot disappear or be rewritten between preflight and collection.
        $lease=[IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
        $locks.Add($lease)
        $sha=[Security.Cryptography.SHA256]::Create()
        try{$recordHashes[$path]=[BitConverter]::ToString($sha.ComputeHash($lease)).Replace('-','')}finally{$sha.Dispose()}
        if($edge.sha256 -and $recordHashes[$path] -cne $edge.sha256){throw ('Required retention edge digest mismatch: '+$path)}
        $lease.Position=0
        $reader=New-Object IO.StreamReader($lease,[Text.Encoding]::UTF8,$true,1024,$true)
        try{$raw=$reader.ReadToEnd()}finally{$reader.Dispose()}
        # Corrupt/incomplete recovery records still protect each named archive.
        # Unknown associations protect that object, not every archive forever.
        foreach($match in [regex]::Matches($raw,'(?i)evidence-artifacts[\\/]+([0-9a-f]{64})')){[void]$used.Add((Join-Path $base $match.Groups[1].Value))}
        try{$value=$raw | ConvertFrom-Json}catch{throw ('Damaged required retention record: '+$path)}
        if($null -eq $value){throw ('Empty required retention record: '+$path)}
        $nodes=New-Object 'System.Collections.Generic.Queue[object]';$nodes.Enqueue($value)
        while($nodes.Count){
            $node=$nodes.Dequeue()
            if($node -is [System.Collections.IEnumerable] -and $node -isnot [pscustomobject] -and $node -isnot [string]){
                foreach($item in $node){if($null -ne $item){$nodes.Enqueue($item)}}
            } elseif($node -is [pscustomobject]) {foreach($property in $node.PSObject.Properties){
                # These are the existing evidence graph's record references.
                # Prose and output/livePath strings are not recursive edges.
                $recordEdge=$property.Name -cin @('applicabilityRecord','legacyCachePath','checkpointPath','batchPath','retainedRecords') -or
                    ($property.Name -ceq 'path' -and $null -eq $node.PSObject.Properties['length'] -and
                    ($null -ne $node.PSObject.Properties['executionId'] -or
                    @('sha256','commit','sourceFingerprint','inputFingerprint'|Where-Object {$null -eq $node.PSObject.Properties[$_]}).Count -eq 0))
                if($recordEdge){
                    if($null -eq $property.Value -or @($property.Value).Count -eq 0){throw 'Empty required retention edge.'}
                    # The declaration belongs to this incoming edge, never the
                    # deduplicated target. Absent old-format fields remain legal;
                    # declared null/empty/bad digests must fail before deletion.
                    $digestName=switch -CaseSensitive ($property.Name) {
                        'legacyCachePath' {'legacyCacheSha256'}
                        'applicabilityRecord' {'applicabilitySha256'}
                        'batchPath' {'batchSha256'}
                        'path' {'sha256'}
                    }
                    $digestProperty=if($digestName){$node.PSObject.Properties[$digestName]}else{$null}
                    $digest=$null
                    if($null -ne $digestProperty){
                        if($digestProperty.Value -isnot [string] -or $digestProperty.Value -cnotmatch '^[0-9A-Fa-f]{64}$'){throw 'Invalid required retention edge digest.'}
                        $digest=$digestProperty.Value.ToUpperInvariant()
                    }
                    foreach($edge in @($property.Value)){
                        if($edge -is [string] -and -not [string]::IsNullOrWhiteSpace($edge) -and $edge -match '\.json(?:\.pending)?$'){
                            $next=if([IO.Path]::IsPathRooted($edge)){$edge}else{Join-Path (Split-Path -Parent $path) $edge}
                            $queue.Enqueue([pscustomobject]@{path=$next;sha256=$digest})
                        }else{throw 'Invalid required retention edge type/path.'}
                    }
                }
                if($null -ne $property.Value -and $property.Value -isnot [string]){$nodes.Enqueue($property.Value)}
            }}
        }
    }
    foreach ($directory in @(Get-ChildItem -LiteralPath $base -Directory)) {
        if ($directory.Name -notmatch '^[0-9A-F]{64}$' -or -not $directory.FullName.StartsWith($base,[StringComparison]::OrdinalIgnoreCase) -or
            $directory.Attributes -band [IO.FileAttributes]::ReparsePoint) {continue}
        # Normal build does not own private retained task records. Explicit
        # collection supplies those references; no automatic historical purge.
        if (-not $used.Contains($directory.FullName)) {
            # Owned snapshots are flat files. Unknown nested/reparse content
            # is not ours to follow or recursively delete.
            $members=@(Get-ChildItem -LiteralPath $directory.FullName -Force)
            if(@($members | Where-Object {$_.PSIsContainer -or $_.Attributes -band [IO.FileAttributes]::ReparsePoint -or $_.Name -notmatch '^\d+-.+'}).Count){continue}
            $target=[JueMingR.WorkloadDeleteLease]::new($directory.FullName,$true,$true)
            $memberLeases=New-Object 'System.Collections.Generic.List[object]'
            try {
                $members=@(Get-ChildItem -LiteralPath $directory.FullName -Force)
                if(@($members | Where-Object {$_.PSIsContainer -or $_.Attributes -band [IO.FileAttributes]::ReparsePoint -or $_.Name -notmatch '^\d+-.+'}).Count){continue}
                foreach($member in $members){$memberLeases.Add([JueMingR.WorkloadDeleteLease]::new($member.FullName,$false,$true))}
                $after=@(Get-ChildItem -LiteralPath $directory.FullName -Force)
                if((@($after.Name | Sort-Object)-join '|') -cne (@($members.Name | Sort-Object)-join '|')){throw 'Archive membership changed during collection.'}
                foreach($lease in $memberLeases){$lease.DeleteOwnedObject();$lease.Dispose()}
                # A late new file makes non-recursive directory disposition
                # fail; it is never followed or deleted as part of an old list.
                $target.DeleteOwnedObject()
            } finally {foreach($lease in $memberLeases){$lease.Dispose()};$target.Dispose()}
        }
    }
    } finally {foreach($lease in $locks){$lease.Dispose()}}
}
function Test-WorkloadLiveArtifacts {
    param($Outputs, [bool] $SameInputs, [string[]] $MayBeAbsent = @())
    $directories=@($Outputs | ForEach-Object {Split-Path -Parent $_.livePath} | Sort-Object -Unique)
    foreach ($directory in $directories) {
        # A fresh compile can remove an unneeded fixture directory. Its original
        # archived execution remains evidence; it is not a current executable.
        if (-not [IO.Directory]::Exists($directory)) { if ($MayBeAbsent -notcontains $directory) {return $false}; continue }
        $expected=@($Outputs | Where-Object {(Split-Path -Parent $_.livePath) -ceq $directory})
        # System executables are individual environment inputs, not an owned
        # fixture directory whose entire OS file set belongs to this check.
        if ($directory -notmatch '[\\/]artifacts[\\/]build[\\/]Debug[\\/]') {
            foreach ($output in $expected) { if ((Get-WorkloadFileHash -LiteralPath $output.livePath -Algorithm SHA256).Hash -cne $output.sha256) {return $false} }
            continue
        }
        $actual=@(Get-ChildItem -LiteralPath $directory -File)
        if ((@($actual.Name | Sort-Object) -join '|') -cne (@($expected | ForEach-Object {[IO.Path]::GetFileName($_.livePath)} | Sort-Object) -join '|')) {return $false}
        foreach ($output in $expected) {
            # Cross-input reuse is a source proof for the archived run, not a
            # claim that rebuilt assemblies have identical metadata. Runtime
            # configuration is never exempted from live validation.
            if ($SameInputs -or [IO.Path]::GetExtension($output.livePath) -notin @('.dll','.exe','.pdb')) {
                if ((Get-WorkloadFileHash -LiteralPath $output.livePath -Algorithm SHA256).Hash -cne $output.sha256) {return $false}
            }
        }
    }
    return $true
}
function Test-WorkloadReusable {
    param([string] $Root, $Evidence, $InputIdentity, [string] $Name, [string] $Signature)
    if($null -eq $Evidence){return $false}
    foreach($key in @('inputFingerprint','allInputFingerprint','inputs','detectionCommit','outputs')){
        if($null -eq $Evidence.PSObject.Properties[$key]){return $false}
    }
    if (-not (Test-WorkloadEvidence $Evidence $Evidence.inputFingerprint $Name $Signature) -or
        -not (Test-WorkloadBehaviorRecipes $Root $Evidence $InputIdentity $Name) -or
        -not (Test-WorkloadOriginalProjection $Evidence $Name) -or
        (Get-WorkloadCheckFingerprint $Evidence $Name) -cne (Get-WorkloadCheckFingerprint $InputIdentity $Name)) {return $false}
    if (-not (Test-WorkloadLatestAttempt $Root $Evidence $Name $Signature)) {return $false}
    if ($null -eq $Evidence.PSObject.Properties['allInputFingerprint'] -or $null -eq $Evidence.PSObject.Properties['inputs'] -or
        (Get-WorkloadHash @($Evidence.inputs)) -cne $Evidence.allInputFingerprint -or
        -not (Test-WorkloadOriginalProjection $Evidence $Name)) {return $false}
    $debug=Read-WorkloadJson (Join-Path $Root 'artifacts/build/Debug/build-record.json')
    $sameBuild=$null -ne $debug -and $Evidence.detectionCommit -ceq $debug.commit -and $Evidence.allInputFingerprint -ceq $InputIdentity.fingerprint
    $absent=@($Evidence.outputs | ForEach-Object {Split-Path -Parent $_.livePath} | Sort-Object -Unique | Where-Object {-not [IO.Directory]::Exists($_)})
    return (Test-WorkloadEvidenceOutputs $Root $Evidence.outputs) -and (Test-WorkloadLiveArtifacts $Evidence.outputs $sameBuild $absent)
}
function Test-WorkloadEvidenceOutputs {
    param([string] $Root, $Outputs)
    if (@($Outputs).Count -eq 0) { return $false }
    foreach ($output in $Outputs) {
        if (-not [IO.File]::Exists($output.path) -or (Get-Item -LiteralPath $output.path).Length -ne $output.length -or
            (Get-WorkloadFileHash -LiteralPath $output.path -Algorithm SHA256).Hash -cne $output.sha256) { return $false }
    }
    return $true
}
function Get-WorkloadPlan {
    param([string] $Root, [string] $ChecksRoot, [string] $Architecture, [string[]] $Catalog, [string[]] $Groups)
    # Git and native Windows callers spell the same repository root differently.
    # Give every caller the same actual child argv before its exact signature is
    # calculated; never normalize a retained signature or execution receipt.
    $Root = [IO.Path]::GetFullPath($Root).Replace([char]'\',[char]'/')
    $plan = New-Object 'System.Collections.Generic.List[object]'
    foreach ($line in $Catalog) {
        $parts = $line.Split('|')
        if ($parts.Count -ne 2) { throw 'Invalid business catalogue row.' }
        $script:WorkloadCheckGroups[$parts[0]]=@($parts[1])
        if ($Groups -contains $parts[1] -or $Groups -contains ('check:'+$parts[0])) { $plan.Add(@{name=$parts[0]; executable=$Architecture; arguments=@('--check',$parts[0],$Root); project=''}) }
    }
    $fixture = Join-Path $ChecksRoot 'bin/Phase0SFixtureTerraria/x86/Debug/net472/Terraria.exe'
    $native = Join-Path $ChecksRoot 'bin/NativeWorldTextProbe/x86/Debug/net472/NativeWorldTextProbe.exe'
    $modes = [ordered]@{
        'notes-input'=@('notes-host'); 'entity-style'=@('style-host'); 'world-targets-style'=@('style-host');
        'focus-input'=@('notes-host','shared-host','pages-host'); 'hotkeys-popup'=@('notes-host','shared-host','pages-host');
        'f5-cpu'=@('about-host','shared-host','pages-host'); 'death-popup'=@('death-host');
        'movement-layout'=@('movement-host');
        'footprints-popup'=@('footprints-host'); 'map-popup'=@('map-host');
        'world-targets-observation'=@('world-host','shared-host'); 'world-targets-projection'=@('world-host','shared-host');
        'entity-observation'=@('world-host','shared-host'); 'entity-projection'=@('shared-host');
        'entity-preferences'=@('shared-host'); 'entity-controls'=@('shared-host');
        'items-safety'=@('shared-host'); 'items-storage'=@('shared-host'); 'information-defaults'=@('shared-host')
    }
    foreach ($mode in $modes.Keys) {
        $script:WorkloadCheckGroups['fixture-'+$mode]=@($modes[$mode])
        if ($Groups -contains ('check:fixture-'+$mode) -or @($modes[$mode] | Where-Object {$Groups -contains $_}).Count -gt 0) { $plan.Add(@{name='fixture-'+$mode; executable=$fixture; arguments=@($mode); project='Phase0SFixtureTerraria'}) }
    }
    $scopes=Get-WorkloadNativeScopes
    foreach ($scope in $scopes.Keys) {
        if ($Groups -contains ('check:native-'+$scope) -or @($scopes[$scope] | Where-Object {$Groups -contains $_}).Count -gt 0) { $plan.Add(@{name='native-'+$scope; executable=$native; arguments=@($Root,(Get-WorkloadNativeContentArgument $Root $scope),(Join-Path $ChecksRoot $scope),$scope); project='NativeWorldTextProbe'}) }
    }
    if($Groups -contains 'check:native-NpcStrategy-rollchoice'){$plan.Add((Get-WorkloadAdditionalCheck $Root 'native-NpcStrategy-rollchoice'))}
    if ($Groups -contains 'legacy-worker') {
        # Integration above creates and authenticates this exact shared layout.
        # The separate process binds the private image before native fixture JIT.
        $plan.Add(@{name='native-NpcPrivateSafety'; executable=$native; arguments=@($Root,(Join-Path $ChecksRoot 'prediction-worker-layout'),(Join-Path $ChecksRoot 'NpcPrivateSafety'),'NpcPrivateSafety'); project='NativeWorldTextProbe'})
    }
    if (@($Groups | Where-Object {$_ -in @('check:workload-Routing','check:workload-Evidence','check:workload-Failure','check:workload-DevelopmentCandidate','workload-tools','shared-host','storage-host')}).Count) {
        foreach ($name in @('Routing','Evidence','Failure','DevelopmentCandidate')) {
            if ($Groups -notcontains 'workload-tools' -and $Groups -notcontains 'shared-host' -and $Groups -notcontains 'storage-host' -and $Groups -notcontains ('check:workload-'+$name)) {continue}
            $scriptName=if($name -ceq 'DevelopmentCandidate'){'Invoke-DevelopmentCandidateChecks.ps1'}else{'Invoke-Workload'+$name+'Checks.ps1'}
            $plan.Add(@{name='workload-'+$name; executable=(Get-Command powershell.exe).Source; arguments=@('-NoProfile','-ExecutionPolicy','Bypass','-File',(Join-Path $Root ('tests/Workload/'+$scriptName))); project=''})
        }
    }
    if ($Groups -contains 'check:workload-PackageVerification' -or $Groups -contains 'package-tools' -or $Groups -contains 'shared-host' -or $Groups -contains 'storage-host') {
        $plan.Add(@{name='workload-PackageVerification'; executable=(Get-Command powershell.exe).Source; arguments=@('-NoProfile','-ExecutionPolicy','Bypass','-File',(Join-Path $Root 'tests/Phase0S/Invoke-PackageVerificationChecks.ps1')); project=''})
    }
    return $plan.ToArray()
}
function Test-WorkloadDelivery {
    param([string] $Root, $Record,[string] $RequestedBaseline,$RetainedAssets=$null)
    try {
        if ($null -eq $Record -or $Record.schemaVersion -ne 4 -or (-not $Record.clean -and -not (Test-WorkloadRestrictedRecord $Record $RetainedAssets)) -or $Record.configuration -cne 'Release' -or $Record.sdk -cne '10.0.203') { return $false }
        $identity = Get-WorkloadIdentity $Root
        $inputIdentity = Get-WorkloadEvidenceInput $Root $identity
        if ($Record.commit -cne $identity.commit -or $Record.sourceFingerprint -cne $identity.fingerprint -or $Record.inputFingerprint -cne $inputIdentity.fingerprint -or
            -not (Test-WorkloadOutputs (Join-Path $Root 'artifacts/build/Release/work') $Record.outputs)) { return $false }
        $changes = Get-WorkloadChanges $Root ''
        if ($Record.workload.requestedBaseline) {
            $extra = Get-WorkloadChanges $Root $Record.workload.requestedBaseline
            if ($extra.reason) { return $false }
            $changes.paths = @($changes.paths + $extra.paths | Sort-Object -Unique)
        }
        if($RequestedBaseline){
            $extra=Get-WorkloadChanges $Root $RequestedBaseline
            if($extra.reason){return $false}
            $changes.paths=@($changes.paths+$extra.paths | Sort-Object -Unique)
        }
        if($null -ne $RetainedAssets){$changes.paths=@($changes.paths | Where-Object {$_ -cnotin @($RetainedAssets.files | ForEach-Object {$_.path})})}
        $route = Get-WorkloadRoute $changes.paths
        if ($changes.reason -or $route.unknown.Count -gt 0) { return $false }
        if ($Record.workload.mode -ceq 'Full') { $route = Get-WorkloadRoute @('@full') }
        $debug = Read-WorkloadJson (Join-Path $Root 'artifacts/build/Debug/build-record.json')
        if (-not (Test-WorkloadBuildMatch $Root $debug $identity)) { return $false }
        $architecture = Join-Path $Root 'artifacts/build/Debug/work/bin/JueMingR.ArchitectureTests/x86/Debug/net472/JueMingR.ArchitectureTests.exe'
        $catalog = @(& $architecture --list-checks)
        if ($LASTEXITCODE -ne 0 -or $catalog.Count -eq 0) { return $false }
        $plan = @(Get-WorkloadPlan $Root (Join-Path $Root 'artifacts/build/Debug/checks') $architecture $catalog $route.groups)
        $applicability=$null
        if ($Record.workload.PSObject.Properties.Name -contains 'applicabilityRecord') {
            if (-not [IO.File]::Exists($Record.workload.applicabilityRecord) -or (Get-WorkloadFileHash -LiteralPath $Record.workload.applicabilityRecord).Hash -cne $Record.workload.applicabilitySha256) {return $false}
            $applicability=Read-WorkloadApplicability $Root $Record.workload.applicabilityRecord $identity $inputIdentity @($plan | ForEach-Object {$_.name})
            $plan+=@($applicability.additional)
        } elseif (@($Record.workload.results | Where-Object {$_.disposition -ceq 'QUALIFIED'}).Count -gt 0) {return $false}
        $required = @($plan | ForEach-Object {$_.name})
        if (-not (Test-WorkloadCoverage $Record.workload $required $inputIdentity.fingerprint)) { return $false }
        $cache = Read-WorkloadJson (Join-Path $Root 'artifacts/build/workload-evidence.json')
        if ($null -eq $cache -or $cache.schemaVersion -ne 2) { return $false }
        foreach ($check in $plan) {
            $found = @($cache.results | Where-Object {$_.name -ceq $check.name})
            $receipt = @($Record.workload.results | Where-Object {$_.name -ceq $check.name})
            if ($receipt.Count -eq 1 -and $receipt[0].disposition -ceq 'QUALIFIED') {
                if ($null -eq $applicability -or $receipt[0].qualificationId -cne $applicability.record.qualificationId) {return $false}
                $original=Get-WorkloadQualifiedOriginal $Root $applicability $check $inputIdentity
                if ($null -eq $original -or $found.Count -ne 1 -or $receipt[0].executionId -cne $original.executionId -or $found[0].executionId -cne $original.executionId -or
                    $receipt[0].sourceCommit -cne $original.sourceCommit -or $found[0].sourceCommit -cne $original.sourceCommit -or
                    $found[0].sourceFingerprint -cne $original.sourceFingerprint -or $found[0].status -cne $original.status -or
                    (Get-WorkloadHash @($found[0].inputs)) -cne $original.allInputFingerprint -or
                    $found[0].inputFingerprint -cne $original.inputFingerprint -or $found[0].allInputFingerprint -cne $original.allInputFingerprint -or
                    $found[0].signature -cne $original.signature -or $found[0].executedUtc -cne $original.executedUtc -or
                    ($found[0].outputs | ConvertTo-Json -Depth 5 -Compress) -cne ($original.outputs | ConvertTo-Json -Depth 5 -Compress)) {return $false}
                $decision=@($applicability.record.decisions | Where-Object {$_.name -ceq $check.name})[0]
                foreach ($dependency in $decision.requiresCurrent) {
                    if (@($Record.workload.results | Where-Object {$_.name -ceq $dependency -and $_.result -ceq 'PASS' -and $_.disposition -in @('EXECUTED','REUSED')}).Count -ne 1) {return $false}
                }
                continue
            }
            if ($found.Count -ne 1 -or $receipt.Count -ne 1 -or $receipt[0].executionId -cne $found[0].executionId -or
                -not (Test-WorkloadReusable $Root $found[0] $inputIdentity $check.name (Get-WorkloadHash (@($check.executable)+@($check.arguments))))) { return $false }
        }
        return $true
    } catch {
        if ($_.Exception.Data['WorkloadFailureKind'] -ceq 'DevelopmentEnvironment') { throw }
        return $false
    }
}
