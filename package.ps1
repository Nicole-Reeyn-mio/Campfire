# Source-only preview. Never traverse the workspace to decide what to publish.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$items = @(
    '.gitignore','build.ps1','package.ps1','README.md','README.en.md','CONTRIBUTING.md','使用说明.md',
    'docs/开发指南.md','docs/路线图.md','docs/验证记录.md',
    'preview/bubble.png','preview/cat.png','preview/chat.png','preview/sight.png','preview/practice.png','preview/scout.png','preview/guide.png','preview/journey.png','preview/company.png',
    'speech/Engine.cs','speech/README.md','speech/Setup.ps1',
    'src/Artwork.cs','src/Astra.cs','src/BuildInfo.cs','src/Camp.xaml','src/Campfire.ico','src/Companion.cs',
    'src/Familiar.xaml','src/Journal.cs','src/Listen.cs','src/Reminder.cs','src/Signals.cs',
    'src/Adventure.cs','src/Adventure.xaml','src/AdventureWindow.cs','src/Exploration.cs',
    'src/Sight.cs','src/Sight.xaml','src/SightBridge.cs','src/SightWindow.cs',
    'src/Practice.cs','src/PracticeBoard.cs','src/PracticeWindow.cs','src/Practice.xaml',
    'src/BoardRound.cs','src/ScoutTrip.cs','tests/ScoutChecks.cs',
    'src/TurnSurvey.cs','src/SurveyWindow.cs','src/Survey.xaml',
    'src/RouteGuide.cs','src/GuideWindow.cs','src/Guide.xaml',
    'src/TrailChoice.cs','src/Expedition.cs','src/JourneyWindow.cs','src/Journey.xaml','tests/JourneyChecks.cs',
    'src/Companionship.cs','src/Company.cs','src/CompanyWindow.cs','src/Company.xaml','src/Wander.cs',
    'tests/CompanyChecks.cs','tests/Roam.lua','mod/Mods/CampfireObserver/ScriptExtender/Lua/Roam.lua',
    'docs/单步行走实验.md','preview/walk.png',
    'src/WalkAlbum.cs','src/WalkLease.cs','src/WalkMap.cs','src/WalkReplay.cs','src/WalkReplay.xaml','src/WalkSamples.txt',
    'tests/VerifyWalk.ps1','tests/WalkChecks.cs','tests/WalkLab.lua','tests/WalkLoop.lua','tests/WalkReplay.ps1',
    'lab/walk/CheckChannel.c','lab/walk/CheckWalk.c','lab/walk/Stick.h','lab/walk/Walk.c',
    'lab/walk/WalkClient.lua','lab/walk/WalkGate.h','lab/walk/WalkServer.lua',
    'tests/StepWatch.lua','mod/Mods/CampfireObserver/ScriptExtender/Lua/StepWatch.lua',
    'tests/GuideChecks.cs','tests/TrailGuide.lua','tests/TrailHint.lua','tests/Packaged.cs',
    'tests/Check.cs','tests/Live.cs','tests/Probe.cs','tests/Render.cs','tests/Render.ps1',
    'tests/Run.ps1','tests/Speech.cs','tests/SightChecks.cs','tests/ReminderChecks.cs','tests/Verify.ps1',
    'tests/PracticeChecks.cs','tests/SurveyChecks.cs','tests/TurnWatch.lua','tests/Replay.ps1',
    'build-mod.ps1','src/Pulse.cs','src/Party.cs','src/BattleLog.cs','tests/Observer.lua','docs/安装只读Mod.md',
    'mod/Mods/CampfireObserver/meta.lsx','mod/Mods/CampfireObserver/ScriptExtender/Config.json',
    'mod/Mods/CampfireObserver/ScriptExtender/Lua/BootstrapServer.lua',
    'mod/Mods/CampfireObserver/ScriptExtender/Lua/Perspective.lua','tests/Perspective.lua',
    'mod/Mods/CampfireObserver/ScriptExtender/Lua/TurnWatch.lua',
    'mod/Mods/CampfireObserver/ScriptExtender/Lua/TrailGuide.lua',
    'mod/Mods/CampfireObserver/ScriptExtender/Lua/TrailHint.lua',
    'mod/Mods/CampfireObserver/ScriptExtender/Lua/BootstrapClient.lua','src/GameLog.cs','tests/GameLog.lua'
)
$root = $PSScriptRoot
$dest = Join-Path $root 'artifacts'
[void][IO.Directory]::CreateDirectory($dest)
$name = 'Campfire-v0.10.0-preview-source-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '.zip'
$out = Join-Path $dest $name
$utf8 = [Text.UTF8Encoding]::new($false,$true)
foreach ($entry in $items) {
    $file = Get-Item -LiteralPath (Join-Path $root $entry) -Force
    if($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw "Expected plain file: $entry"}
    if ($file.Extension -notin '.png','.ico') {
        $contents = [IO.File]::ReadAllText($file.FullName,$utf8)
        $normalized = $contents -replace '[\\/]+','/'
        if ($normalized -match '(?i)[a-z]:/Users/[^/\s]+' -or
            $normalized.IndexOf(($root.Replace('\','/')+'/'),[StringComparison]::OrdinalIgnoreCase) -ge 0 -or
            $contents -match '-----BEGIN ([A-Z0-9]+ )*PRIVATE KEY-----|\bsk-[A-Za-z0-9_-]{32,}') {
            throw "Review possible local path or secret in $entry before packaging"
        }
    }
    if($file.Extension -eq '.md'){
        foreach($link in [regex]::Matches($contents,'\]\(([^)]+)\)')){
            $href=$link.Groups[1].Value
            if ($href -match '^https?://') {continue}
            $target=[IO.Path]::GetFullPath((Join-Path $file.DirectoryName $href))
            if (!$target.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase) -or
                $target.Substring($root.Length+1).Replace('\','/') -cnotin $items){throw "Link not in archive: $href"}
        }
    }
}
$zip=[IO.Compression.ZipFile]::Open($out,'Create')
try{
    foreach($entry in $items){
        $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $root $entry),"Campfire/$entry")
    }
}finally{$zip.Dispose()}
$zip=[IO.Compression.ZipFile]::OpenRead($out)
try{
    if($zip.Entries.Count -ne $items.Count){throw 'Unexpected file count'}
    foreach($entry in $items){
        $stream=$zip.GetEntry("Campfire/$entry").Open()
        try{
            if((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath (Join-Path $root $entry)).Hash){
                throw "Archive mismatch: $entry"
            }
        }finally{$stream.Dispose()}
    }
}finally{$zip.Dispose()}
Write-Host "Verified $($items.Count) source files."
Get-Item -LiteralPath $out
