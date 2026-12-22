# Source-only preview. Never traverse the workspace to decide what to publish.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$items = @(
    '.gitignore','build.ps1','package.ps1','README.md','README.en.md','CONTRIBUTING.md','使用说明.md',
    'docs/开发指南.md','docs/路线图.md','docs/验证记录.md',
    'preview/bubble.png','preview/cat.png','preview/chat.png',
    'speech/Engine.cs','speech/README.md','speech/Setup.ps1',
    'src/Artwork.cs','src/Astra.cs','src/Camp.xaml','src/Campfire.ico','src/Companion.cs',
    'src/Familiar.xaml','src/Journal.cs','src/Listen.cs','src/Signals.cs',
    'tests/Check.cs','tests/Live.cs','tests/Probe.cs','tests/Render.cs','tests/Render.ps1',
    'tests/Run.ps1','tests/Speech.cs',
    'build-mod.ps1','src/Pulse.cs','src/Party.cs','src/BattleLog.cs','tests/Observer.lua','docs/安装只读Mod.md',
    'mod/Mods/CampfireObserver/meta.lsx','mod/Mods/CampfireObserver/ScriptExtender/Config.json',
    'mod/Mods/CampfireObserver/ScriptExtender/Lua/BootstrapServer.lua',
    'mod/Mods/CampfireObserver/ScriptExtender/Lua/BootstrapClient.lua','src/GameLog.cs','tests/GameLog.lua'
)
$root = $PSScriptRoot
$dest = Join-Path $root 'artifacts'
[void][IO.Directory]::CreateDirectory($dest)
$name = 'Campfire-v0.4.3-preview-source-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '.zip'
$out = Join-Path $dest $name
foreach ($entry in $items) {
    $file = Get-Item -LiteralPath (Join-Path $root $entry) -Force
    if($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw "Expected plain file: $entry"}
    if($file.Extension -eq '.md'){
        $md=Get-Content -LiteralPath $file.FullName -Encoding utf8 -Raw
        foreach($link in [regex]::Matches($md,'\]\(([^)]+)\)')){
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
