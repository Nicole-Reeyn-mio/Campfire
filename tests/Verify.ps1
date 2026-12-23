# Build a source-only archive, then test a fresh extraction with no game, login or microphone.
# Optional tool paths are resolved before switching directories. Nothing is installed or uploaded.
param([string]$Lua, [string]$Divine)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$arguments = @{}
$comparison = $null
if ($Lua) { $arguments.Lua = (Resolve-Path -LiteralPath $Lua).Path }
if ($Divine) { $Divine = (Resolve-Path -LiteralPath $Divine).Path }
$previous = $env:CAMPFIRE_TEST_PREVIEW
Push-Location -LiteralPath $root
try {
    $archive = & .\package.ps1
    $target = Join-Path $root ('artifacts/verify-' + [guid]::NewGuid().ToString('N'))
    [IO.Compression.ZipFile]::ExtractToDirectory($archive.FullName, $target)
    $copy = Join-Path $target 'Campfire'
    $env:CAMPFIRE_TEST_PREVIEW = '1'
    Push-Location -LiteralPath $copy
    try {
        & .\build.ps1 | Out-Host
        $desktop = Get-Item -LiteralPath .\Campfire.exe
        $version = $desktop.VersionInfo.ProductVersion -replace '-preview$',''
        if ($version -notmatch '^\d+\.\d+\.\d+$' -or !$archive.Name.StartsWith("Campfire-v$version-preview-source-")) {
            throw 'Desktop version does not match source archive'
        }
        $resources = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($desktop.FullName))
        foreach ($name in @('Adventure','Sight','Familiar','Camp','Practice','Survey','Guide','Journey','Company','WalkReplay')) {
            if ($resources.GetManifestResourceNames() -cnotcontains $name) { throw "Missing desktop resource: $name" }
            $stream = $resources.GetManifestResourceStream($name)
            try {
                if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath "src/$name.xaml").Hash) {
                    throw "Desktop markup mismatch: $name"
                }
            } finally { $stream.Dispose() }
        }
        $stream=$resources.GetManifestResourceStream('WalkSamples')
        try {
            if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath 'src/WalkSamples.txt').Hash) {
                throw 'Embedded trial data mismatch'
            }
        } finally { $stream.Dispose() }
        $hidden = [Reflection.BindingFlags]'NonPublic,Static'
        if ($resources.GetType('Campfire.Signals').GetMethod('TestTag',$hidden)) {
            throw 'Offline test binary cannot be distributed as the desktop app'
        }
        & .\tests\Run.ps1 @arguments | Out-Host
        $testFile = Join-Path $copy 'artifacts/tests/Campfire.exe'
        $testApp = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($testFile))
        if (!$testApp.GetType('Campfire.Signals').GetMethod('TestTag',$hidden)) {
            throw 'The isolated test build is missing its private channel'
        }
        $built = Get-FileHash -LiteralPath $desktop.FullName
        $pak = $null
        if ($Divine) {
            & .\build-mod.ps1 -Divine $Divine | Out-Null
            $pak = Get-FileHash -LiteralPath "artifacts/V$version/CampfireObserver.pak"
            if ($Lua) {
                # Exercise the exact release binaries together. Only the game
                # is simulated. Keep the product and test builds separate.
                $stage = Join-Path $target 'packaged'
                $tests = Join-Path $stage 'tests'
                $bin = Join-Path $stage 'artifacts/tests'
                [void][IO.Directory]::CreateDirectory($tests)
                [void][IO.Directory]::CreateDirectory($bin)
                foreach ($name in 'TurnWatch.lua','TrailGuide.lua','TrailHint.lua','StepWatch.lua','Roam.lua','Replay.ps1') {
                    Copy-Item -LiteralPath (Join-Path $copy "tests/$name") -Destination $tests
                }
                & $Divine -g bg3 -a extract-package -s $pak.Path -d (Join-Path $stage 'mod') | Out-Host
                if ($LASTEXITCODE) { throw 'Could not extract packaged mod for replay' }
                Push-Location -LiteralPath $stage
                try {
                    foreach ($suite in 'Roam','StepWatch','TurnWatch') {
                        $result = @(& $arguments.Lua "tests/$suite.lua")
                        if ($LASTEXITCODE -or $result.Count -ne 1 -or $result[0] -notmatch '^PASS [a-z ]+simulation$') {
                            throw "Packaged mod failed $suite simulation"
                        }
                        Write-Host "PASS packaged $suite"
                    }
                } finally { Pop-Location }
                $program = Join-Path $bin 'Campfire.exe'
                Copy-Item -LiteralPath $desktop.FullName -Destination $program
                if ((Get-FileHash -LiteralPath $program).Hash -ne $built.Hash) { throw 'Unexpected desktop for replay' }
                $fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
                $refs = 'PresentationCore','WindowsBase','PresentationFramework' | ForEach-Object { '/r:'+(Join-Path $fx "WPF/$_.dll") }
                & (Join-Path $fx 'csc.exe') /nologo /codepage:65001 /platform:x64 /r:System.Xaml.dll @refs "/out:$bin/Check.exe" .\tests\Packaged.cs | Out-Host
                if ($LASTEXITCODE) { throw 'Packaged replay compile failed' }
                $oldChannel = $env:CAMPFIRE_TEST_CHANNEL
                try {
                    $env:CAMPFIRE_TEST_CHANNEL = [guid]::NewGuid().ToString('N')
                    & (Join-Path $tests 'Replay.ps1') -Lua $arguments.Lua -Route | Out-Host
                    $env:CAMPFIRE_TEST_CHANNEL = [guid]::NewGuid().ToString('N')
                    & (Join-Path $tests 'Replay.ps1') -Lua $arguments.Lua -Journey | Out-Host
                    Write-Host 'PASS release desktop and extracted PAK against simulated game'
                } finally { $env:CAMPFIRE_TEST_CHANNEL = $oldChannel }
            }
        }
    } finally { Pop-Location }
    if ($Divine) {
        & .\build-mod.ps1 -Divine $Divine | Out-Null
        $comparison = Get-FileHash -LiteralPath "artifacts/V$version/CampfireObserver.pak"
        if ($comparison.Hash -cne $pak.Hash) { throw 'Mod rebuild mismatch' }
    }
    [pscustomobject]@{
        Version = $version
        Archive = $archive.FullName
        ArchiveSHA256 = (Get-FileHash -LiteralPath $archive.FullName).Hash
        Program = $built.Path
        ProgramSHA256 = $built.Hash
        Mod = $(if ($comparison) { $comparison.Path })
        ModSHA256 = $(if ($comparison) { $comparison.Hash })
    }
} finally {
    $env:CAMPFIRE_TEST_PREVIEW = $previous
    Pop-Location
}
