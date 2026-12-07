$ErrorActionPreference = 'Stop'
$root = "E:\下载\JueMingR-main"
$env:PATH = "C:\Program Files\dotnet;" + $env:PATH
. "$root\scripts\TwoFileBundle.Support.ps1"

$inDir   = "$root\artifacts\bundle-work\release-input"
$workDir = "$root\artifacts\bundle-work\release-work"
$outDir  = "$root\outputs\weapon-stats-release"
Remove-Item $inDir, $workDir, $outDir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $inDir -Force | Out-Null

$hostBin = "$root\src\JueMingR.TerrariaHost\bin\x86\Release\net472"
$workBin = "$root\src\JueMingR.PredictionWorker\bin\x86\Release\net472"
foreach ($f in @("JueMingR.Platform.dll","JueMingR.Features.dll","JueMingR.Infrastructure.dll","JueMingR.TerrariaHost.dll")) {
    Copy-Item "$hostBin\$f" "$inDir\$f" -Force
}
Copy-Item "$workBin\JueMingR.PredictionWorker.exe" "$inDir\" -Force
Copy-Item "$workBin\JueMingR.PredictionWorker.exe.config" "$inDir\" -Force
Copy-Item "$root\external\Harmony\0Harmony.dll" "$inDir\" -Force
Copy-Item "$root\licenses\Harmony-2.4.2-LICENSE.txt" "$inDir\" -Force
Copy-Item "$root\THIRD-PARTY-NOTICES.md" "$inDir\" -Force

function Get-AsmInfo($p) {
    $a = [Reflection.Assembly]::ReflectionOnlyLoadFrom($p)
    [pscustomobject]@{
        Version = $a.GetName().Version.ToString()
        Mvid    = $a.ManifestModule.ModuleVersionId.ToString("D").ToLowerInvariant()
        Sha256  = (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToUpperInvariant()
    }
}
$tInfo = Get-AsmInfo "$root\external\TerrariaRefs\Terraria.exe"
$rInfo = Get-AsmInfo "$root\external\TerrariaRefs\ReLogic.dll"
$hInfo = Get-AsmInfo "$inDir\JueMingR.TerrariaHost.dll"
$yInfo = Get-AsmInfo "$inDir\0Harmony.dll"
$reLogicRes = ([Reflection.Assembly]::ReflectionOnlyLoadFrom("$root\external\TerrariaRefs\Terraria.exe")).GetManifestResourceNames() | Where-Object { $_ -like '*ReLogic.dll' } | Select-Object -First 1

$manifest = @(
    "schemaVersion=2",
    "packageId=continuous-processing-weapon-stats",
    "sourceCommit=ad6ed2d000000000000000000000000000000000",
    "targetAssemblySimpleName=Terraria",
    "targetAssemblyVersion=$($tInfo.Version)",
    "targetAssemblyMvid=$($tInfo.Mvid)",
    "targetAssemblySha256=$($tInfo.Sha256)",
    "reLogicAssemblySimpleName=ReLogic",
    "reLogicAssemblyVersion=1.0.0.0",
    "reLogicAssemblyPublicKeyToken=null",
    "reLogicAssemblyMvid=$($rInfo.Mvid)",
    "reLogicResourceName=$reLogicRes",
    "reLogicResourceSha256=$($rInfo.Sha256)",
    "targetTypeName=Terraria.Main",
    "targetMethodName=Update",
    "targetMethodMetadataToken=0x06000D68",
    "targetMethodIsStatic=false",
    "targetMethodReturnType=System.Void",
    "targetMethodParameterCount=1",
    "targetMethodParameterType=Microsoft.Xna.Framework.GameTime",
    "hostAssemblySimpleName=JueMingR.TerrariaHost",
    "hostAssemblyVersion=0.0.0.0",
    "hostAssemblyMvid=$($hInfo.Mvid)",
    "hostAssemblySha256=$($hInfo.Sha256)",
    "harmonyAssemblySimpleName=0Harmony",
    "harmonyAssemblyVersion=2.4.2.0",
    "harmonyAssemblyMvid=$($yInfo.Mvid)",
    "harmonyAssemblySha256=$($yInfo.Sha256)",
    "patchOwner=JueMingR.Phase0S.MainUpdate",
    "evidenceFileName=phase-0-s-evidence.log"
)
[IO.File]::WriteAllText("$inDir\phase-0-s-runtime.manifest", (($manifest -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))

New-JmrTwoFileBundle -RepositoryRoot $root -InputDirectory $inDir -WorkDirectory $workDir -StandardDirectory $outDir -SourceCommit "ad6ed2d000000000000000000000000000000000" -Configuration "Release" | Out-Null
Write-Host "正式版双文件打包完成: $outDir"
Get-ChildItem $outDir | Select-Object Name, Length, LastWriteTime




