param([Parameter(Mandatory=$true)][string]$Divine, [switch]$WalkLab)
$ErrorActionPreference = 'Stop'
$tool = (Resolve-Path -LiteralPath $Divine).Path
$files = 'meta.lsx','ScriptExtender/Config.json','ScriptExtender/Lua/BootstrapServer.lua','ScriptExtender/Lua/BootstrapClient.lua','ScriptExtender/Lua/Perspective.lua','ScriptExtender/Lua/TurnWatch.lua'
$files += 'ScriptExtender/Lua/TrailGuide.lua','ScriptExtender/Lua/TrailHint.lua','ScriptExtender/Lua/Roam.lua','ScriptExtender/Lua/StepWatch.lua'
$dest = Join-Path $PSScriptRoot 'artifacts/V0.10.0'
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
if ($WalkLab) {
    $dest = Join-Path $dest 'WalkLab'
    foreach ($item in 'WalkServer.lua','WalkClient.lua') {
        $file = "ScriptExtender/Lua/$item"
        $files += $file
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "lab/walk/$item") -Destination (Join-Path $stage "$folder/$file")
    }
    $utf8 = [Text.UTF8Encoding]::new($false)
    $server = Join-Path $stage "$folder/ScriptExtender/Lua/BootstrapServer.lua"
    $body = [IO.File]::ReadAllText($server)
    $needle = '-- CAMPFIRE_WALK_SERVER (only the separate lab build adds the experiment)'
    if (!$body.Contains($needle)) {throw 'Walk lab entry point missing'}
    [IO.File]::WriteAllText($server,$body.Replace($needle,'if hasView and view.Guide and view.Guide.Step and view.Guide.Hints then view.Guide.Pilot=Ext.Require("WalkServer.lua") end'),$utf8)
    $client = Join-Path $stage "$folder/ScriptExtender/Lua/BootstrapClient.lua"
    [IO.File]::AppendAllText($client,([Environment]::NewLine+'Ext.Require("WalkClient.lua")'+[Environment]::NewLine),$utf8)
    $metadata = Join-Path $stage "$folder/meta.lsx"
    $body = [IO.File]::ReadAllText($metadata).Replace('value="Campfire Observer"','value="Campfire Walk Lab"')
    $body = $body.Replace('Read-only party and battle observer','Experimental opt-in walking laboratory')
    [IO.File]::WriteAllText($metadata,$body,$utf8)
}
[xml]$meta = Get-Content -Raw -Encoding UTF8 (Join-Path $stage "$folder/meta.lsx")
$config = Get-Content -Raw -Encoding UTF8 (Join-Path $stage "$folder/ScriptExtender/Config.json") | ConvertFrom-Json
$info = $meta.SelectSingleNode("//node[@id='ModuleInfo']")
if ($info.SelectSingleNode("attribute[@id='Folder']").value -ne 'CampfireObserver' -or
    $info.SelectSingleNode("attribute[@id='UUID' and @type='FixedString']").value -ne '01a29301-323e-7c56-9633-e9408ce1d9c4' -or
    $info.SelectSingleNode("attribute[@id='Type']").value -ne 'Add-on' -or
    !$info.SelectSingleNode("children/node[@id='TargetModes']/children/node[@id='Target']/attribute[@id='Object' and @value='Story']") -or
    !$info.SelectSingleNode("attribute[@id='Version64' and @type='int64']") -or
    $info.SelectSingleNode("attribute[@id='Version64']").value -ne '36028797018963977' -or
    $info.SelectSingleNode("attribute[@id='Version64']").value -ne $info.SelectSingleNode("children/node[@id='PublishVersion']/attribute[@id='Version64']").value -or
    $config.ModTable -ne 'CampfireObserver' -or $config.RequiredVersion -ne 33 -or
    $config.FeatureFlags -notcontains 'Lua') { throw 'Invalid mod metadata' }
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
