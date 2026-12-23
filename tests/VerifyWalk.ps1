# Build the optional pilot in a local staging area. No launch or game install.
param(
    [Parameter(Mandatory=$true)][string]$Zig,
    [Parameter(Mandatory=$true)][string]$Sdl,
    [Parameter(Mandatory=$true)][string]$LuaSource,
    [Parameter(Mandatory=$true)][string]$Divine,
    [switch]$Record
)
$ErrorActionPreference='Stop'
$Zig=(Resolve-Path -LiteralPath $Zig).Path
$Sdl=(Resolve-Path -LiteralPath $Sdl).Path
$LuaSource=(Resolve-Path -LiteralPath $LuaSource).Path
$Divine=(Resolve-Path -LiteralPath $Divine).Path
$root=Split-Path -Parent $PSScriptRoot
$oldGlobal=$env:ZIG_GLOBAL_CACHE_DIR
$oldLocal=$env:ZIG_LOCAL_CACHE_DIR
Push-Location -LiteralPath $root
try {
    $env:ZIG_GLOBAL_CACHE_DIR=Join-Path $root 'artifacts/tools/walk/cache'
    $env:ZIG_LOCAL_CACHE_DIR=Join-Path $root 'artifacts/tools/walk/local'
    $sdk=Join-Path $Sdl 'include'
    $lib=Join-Path $Sdl 'lib/x64/SDL2.lib'
    $dll=Join-Path $Sdl 'lib/x64/SDL2.dll'
    if ((Get-FileHash -LiteralPath $dll).Hash -ne '2CC8F55E614A24EB3B42413668D82F34526D8B2AA3682F075A975D94ED7A55AD' -or
        (Get-FileHash -LiteralPath $lib).Hash -ne '593661DF214C94252F73E6C2F226102D7A6D2CDE36D7EDFE7BCA385C812C2AFE') {
        throw 'Expected the upstream SDL2-devel-2.30.6-VC x64 SDK'
    }
    $stage=Join-Path $root 'artifacts/tests/walk-lab'
    [void][IO.Directory]::CreateDirectory($stage)
    Copy-Item -LiteralPath $dll -Destination (Join-Path $stage 'SDL2.dll') -Force
    $units='lapi,lauxlib,lbaselib,lcode,lcorolib,lctype,ldblib,ldebug,ldo,ldump,lfunc,lgc,linit,liolib,llex,lmathlib,lmem,loadlib,lobject,lopcodes,loslib,lparser,lstate,lstring,lstrlib,ltable,ltablib,ltm,lundump,lutf8lib,lvm,lzio'
    $sources=$units.Split(',') | ForEach-Object { (Resolve-Path -LiteralPath (Join-Path $LuaSource "$_.c")).Path }
    $flags=@('cc','-std=c11','-Wall','-Wextra','-Werror','-O2','-s','-I',$sdk)
    & $Zig @flags 'lab/walk/CheckWalk.c' $lib -o "$stage/CheckWalk.exe"
    if ($LASTEXITCODE) {throw 'CheckWalk build failed'}
    & $Zig @flags -shared 'lab/walk/Walk.c' $lib -luser32 -o "$stage/CampfireWalk.dll"
    if ($LASTEXITCODE) {throw 'Pilot build failed'}
    & "$stage/CheckWalk.exe"
    if ($LASTEXITCODE) {throw 'Isolated SDL test failed'}
    & $Zig cc -std=gnu11 -O1 -s -I $sdk -I $LuaSource 'lab/walk/CheckChannel.c' @sources $lib -luser32 -o "$stage/CheckChannel.exe"
    if ($LASTEXITCODE) {throw 'Offline test host build failed'}
    & $Zig cc -std=gnu11 -O1 -s "$LuaSource/lua.c" @sources -o "$stage/lua.exe"
    if ($LASTEXITCODE) {throw 'Lua test runtime build failed'}
    # The ordinary suite compiles the WPF test app and checks the default
    # observer. The dedicated host only uses the test app's private channel.
    & .\tests\Run.ps1 -Lua "$stage/lua.exe" | ForEach-Object {if ($_ -notmatch '^(PASS  |blocked:)') {$_}}
    $version=(Get-Item -LiteralPath 'artifacts/tests/Campfire.exe').VersionInfo.ProductVersion -replace '-preview$',''
    if ($version -notmatch '^\d+\.\d+\.\d+$') {throw 'Unexpected lab version'}
    $lab=Join-Path $root "artifacts/V$version/WalkLab"
    & .\build-mod.ps1 -Divine $Divine -WalkLab | Out-Host
    $pak=Join-Path $lab 'CampfireObserver.pak'
    $target=Join-Path $stage ('extract-'+[guid]::NewGuid().ToString('N'))
    & $Divine -g bg3 -a extract-package -s $pak -d $target | Out-Host
    if ($LASTEXITCODE -or @(Get-ChildItem -LiteralPath $target -File -Recurse -Force).Count -ne 12) {throw 'Unexpected lab archive'}
    $base=Join-Path $target 'Mods/CampfireObserver/ScriptExtender/Lua'
    foreach ($file in 'WalkClient.lua','WalkServer.lua') {
        if ((Get-FileHash -LiteralPath (Join-Path $base $file)).Hash -ne
            (Get-FileHash -LiteralPath (Join-Path $root "lab/walk/$file")).Hash) {throw "Pilot module mismatch $file"}
    }
    & "$stage/lua.exe" tests/WalkLab.lua --bundle "$base/"
    if ($LASTEXITCODE) {throw 'Failed observer lab simulation'}
    & .\tests\WalkReplay.ps1 -Bundle $base -Scenes inspect,badcamera,inspectpad,prekey,preclick,otherpad,preheld,early,crossing,drift
    & .\tests\WalkReplay.ps1 -Bundle $base -Record:$Record
    $destination=Join-Path $lab 'CampfireWalk.dll'
    Copy-Item -LiteralPath (Join-Path $stage 'CampfireWalk.dll') -Destination $destination -Force
    Get-FileHash -LiteralPath $pak,$destination | ForEach-Object { $_.Hash+'  '+[IO.Path]::GetFileName($_.Path) }
} finally {
    $env:ZIG_GLOBAL_CACHE_DIR=$oldGlobal
    $env:ZIG_LOCAL_CACHE_DIR=$oldLocal
    Pop-Location
}
