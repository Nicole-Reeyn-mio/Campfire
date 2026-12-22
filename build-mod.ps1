param([Parameter(Mandatory=$true)][string]$Divine)
$ErrorActionPreference = 'Stop'
$tool = (Resolve-Path -LiteralPath $Divine).Path
$files = 'meta.lsx','ScriptExtender/Config.json','ScriptExtender/Lua/BootstrapServer.lua','ScriptExtender/Lua/BootstrapClient.lua'
$dest = Join-Path $PSScriptRoot 'artifacts/V0.4.3'
$work = Join-Path $PSScriptRoot ('artifacts/mod-build/' + [guid]::NewGuid().ToString('N'))
$stage = Join-Path $work 'stage'
$verify = Join-Path $work 'verify'
$pak = Join-Path $work 'CampfireObserver.pak'
$folder = 'Mods/CampfireObserver'
foreach ($file in $files) {
    $target = Join-Path $stage "$folder/$file"
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "mod/$folder/$file") -Destination $target
}
[xml]$meta = Get-Content -Raw -Encoding UTF8 (Join-Path $stage "$folder/meta.lsx")
$config = Get-Content -Raw -Encoding UTF8 (Join-Path $stage "$folder/ScriptExtender/Config.json") | ConvertFrom-Json
$info = $meta.SelectSingleNode("//node[@id='ModuleInfo']")
if ($info.SelectSingleNode("attribute[@id='Folder']").value -ne 'CampfireObserver' -or
    $info.SelectSingleNode("attribute[@id='UUID' and @type='FixedString']").value -ne '01a29301-323e-7c56-9633-e9408ce1d9c4' -or
    $info.SelectSingleNode("attribute[@id='Type']").value -ne 'Add-on' -or
    !$info.SelectSingleNode("children/node[@id='TargetModes']/children/node[@id='Target']/attribute[@id='Object' and @value='Story']") -or
    !$info.SelectSingleNode("attribute[@id='Version64' and @type='int64']") -or
    $info.SelectSingleNode("attribute[@id='Version64']").value -ne $info.SelectSingleNode("children/node[@id='PublishVersion']/attribute[@id='Version64']").value -or
    $config.ModTable -ne 'CampfireObserver' -or $config.FeatureFlags -notcontains 'Lua') { throw 'Invalid mod metadata' }
& $tool -g bg3 -a create-package -s $stage -d $pak
if ($LASTEXITCODE) { throw 'Could not build mod' }
& $tool -g bg3 -a extract-package -s $pak -d $verify
if ($LASTEXITCODE -or @(Get-ChildItem $verify -File -Recurse -Force).Count -ne $files.Count) { throw 'Unexpected package contents' }
foreach ($file in $files) {
    if ((Get-FileHash -LiteralPath (Join-Path $stage "$folder/$file")).Hash -ne
        (Get-FileHash -LiteralPath (Join-Path $verify "$folder/$file")).Hash) { throw "Mismatch: $file" }
}
[void][IO.Directory]::CreateDirectory($dest)
Copy-Item -LiteralPath $pak -Destination $dest -Force
Get-FileHash -LiteralPath (Join-Path $dest 'CampfireObserver.pak')
