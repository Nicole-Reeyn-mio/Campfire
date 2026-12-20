param([switch]$Offline)
$ErrorActionPreference = 'Stop'
$ProgressPreference='SilentlyContinue'
$root = Split-Path -Parent $PSScriptRoot
$cache = Join-Path $root 'artifacts\asr-cache'
$target = Join-Path $root 'runtime\speech'
[void][IO.Directory]::CreateDirectory($cache)
[void][IO.Directory]::CreateDirectory($target)
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Get-CampfireDependency($name,$url,$sha) {
    $path=Join-Path $cache $name
    if (!(Test-Path -LiteralPath $path)) {
        if ($Offline){throw "Not cached: $name"}
        Invoke-WebRequest -Uri $url -OutFile $path -UseBasicParsing -TimeoutSec 360
    }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $sha) { throw "SHA256 mismatch: $name" }
    return $path
}
function Expand-CampfireLib($id,$ver,$hash,$prefix,$names) {
    $pkg="$id.$ver.nupkg"
    $file=Get-CampfireDependency $pkg "https://api.nuget.org/v3-flatcontainer/$id/$ver/$pkg" $hash
    $zip=[IO.Compression.ZipFile]::OpenRead($file)
    try {
        foreach ($name in $names) {
            $item=$zip.GetEntry("$prefix/$name")
            if (!$item){ throw "Missing $name" }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($item,(Join-Path $target $name),$true)
        }
    }finally{$zip.Dispose()}
}
Expand-CampfireLib 'org.k2fsa.sherpa.onnx' '1.12.31' 'F5E2D6201559714E995858F43EB8755AC7EBE9A079CB9DCDA31472BA5D0BF755' 'lib/net45' @('sherpa-onnx.dll')
Expand-CampfireLib 'org.k2fsa.sherpa.onnx.runtime.win-x64' '1.12.31' 'A93CA326D33372EDBE3F60E9B07CE3ADBEC1A10D696E4D6237285E922A579902' 'runtimes/win-x64/native' @('sherpa-onnx-c-api.dll','onnxruntime.dll')
Expand-CampfireLib 'naudio' '1.10.0' 'E4A80EED41DAD794695F9C114432DE4667D20BDFA80825AA94D159708CF29217' 'lib/net35' @('NAudio.dll')
$model='sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17'
$archive=Get-CampfireDependency 'sense.tar.bz2' "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/$model.tar.bz2" '7D1EFA2138A65B0B488DF37F8B89E3D91A60676E416F515B952358D83DFD347E'
& tar.exe -xf $archive -C $target --strip-components 1 "$model/model.int8.onnx" "$model/tokens.txt" "$model/LICENSE"
if ($LASTEXITCODE -ne 0){ throw 'Model extraction failed' }
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
& (Join-Path $fx 'csc.exe') /nologo /codepage:65001 /optimize+ /platform:x64 "/r:$target\NAudio.dll" "/r:$target\sherpa-onnx.dll" "/out:$target\CampfireSpeech.exe" "$PSScriptRoot\Engine.cs"
if($LASTEXITCODE -ne 0){throw 'Speech extension build failed'}
Write-Output 'Campfire offline speech extension built.'
