# Requires the isolated Check.exe and the lab's CheckChannel.exe.
param(
    [string]$Bundle='source',
    [switch]$Record,
    [ValidateSet('straight','side','bend','rotated','release','override','focus','cancel','freeze','switch','obstacle','hostile','lost','stuck','combat','prekey','preclick','otherpad','preheld','early','crossing','drift','inspect','badcamera','inspectpad')]
    [string[]]$Scenes=@('straight','side','bend','rotated','release','override','focus','cancel','freeze','switch','obstacle','hostile','lost','stuck','combat')
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$build=Join-Path $root 'artifacts/tests'
$channel=(Resolve-Path -LiteralPath (Join-Path $build 'walk-lab/CheckChannel.exe')).Path
$desktop=(Resolve-Path -LiteralPath (Join-Path $build 'Check.exe')).Path
if ($Bundle -ne 'source') {
    $resolved=(Resolve-Path -LiteralPath $Bundle).Path
    if(!$resolved.StartsWith($root+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Expected a locally extracted lab bundle' }
    $Bundle=$resolved.Substring($root.Length+1).Replace('\','/').TrimEnd('/')+'/'
    if($Bundle -notmatch '^artifacts/[a-zA-Z0-9_./-]+/Lua/$') {throw 'Unexpected fixture path'}
}
function Start-WalkTestProcess([string]$File,[string]$Argument,[string]$Folder) {
    $info=[Diagnostics.ProcessStartInfo]::new()
    $info.FileName=$File
    $info.WorkingDirectory=$Folder
    $info.Arguments=$Argument
    $info.CreateNoWindow=$true
    $info.UseShellExecute=$false
    $info.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
    $info.RedirectStandardOutput=$true
    $info.RedirectStandardError=$true
    $info.StandardOutputEncoding=[Text.Encoding]::UTF8
    $info.StandardErrorEncoding=[Text.Encoding]::UTF8
    $info.EnvironmentVariables['CAMPFIRE_TEST_CHANNEL']=$tag
    $info.EnvironmentVariables['CAMPFIRE_TEST_WALK']=$scene
    if ($Record) { $info.EnvironmentVariables['CAMPFIRE_WALK_RECORD']='1' }
    return [Diagnostics.Process]::Start($info)
}
if ($Record) {
    if ($Scenes | Where-Object { $_ -in 'prekey','preclick','otherpad','preheld','early','inspect','badcamera','inspectpad' }) {
        throw 'A trial with no movement has no trace. Run the guard suite separately.'
    }
    $tracks=Join-Path $build ('walk-lab/tracks-'+[guid]::NewGuid().ToString('N')+'.txt')
    Write-Output ('Synthetic samples '+[IO.Path]::GetFileName($tracks))
}
foreach ($scene in $Scenes) {
    $tag=[guid]::NewGuid().ToString('N')
    $folder=Join-Path $build "link-$tag"
    if(Test-Path -LiteralPath $folder){ throw 'Duplicate test lease' }
    [void][IO.Directory]::CreateDirectory($folder)
    $game=$client=$null
    try {
        $game=Start-WalkTestProcess $channel $Bundle $root
        $timer=[Diagnostics.Stopwatch]::StartNew()
        $state=Join-Path $folder 'state.json'
        while (!(Test-Path -LiteralPath $state)) {
            if ($game.HasExited) {throw "Fixture stopped $scene $($game.StandardError.ReadToEnd())"}
            if ($timer.ElapsedMilliseconds -gt 5000) { throw "No test state for $scene" }
            Start-Sleep -Milliseconds 20
        }
        $client=Start-WalkTestProcess $desktop '--replay-journey' $folder
        while (!$game.HasExited -or !$client.HasExited) {
            if ($timer.ElapsedMilliseconds -gt 31000) {throw "Loop timeout $scene"}
            if ($game.HasExited -and $game.ExitCode -ne 0 -and !$client.HasExited) {
                [void]$client.WaitForExit(1500);break
            }
            if ($client.HasExited -and $client.ExitCode -ne 0 -and !$game.HasExited) {
                [void]$game.WaitForExit(900);break
            }
            Start-Sleep -Milliseconds 50
        }
        $out=if ($game.HasExited) { $game.StandardOutput.ReadToEnd().Trim() } else {'pending'}
        $ui=if ($client.HasExited) { $client.StandardOutput.ReadToEnd().Trim() } else {'pending'}
        $err=if ($game.HasExited) { $game.StandardError.ReadToEnd() }
        $why=if ($client.HasExited) { $client.StandardError.ReadToEnd() }
        if (!$game.HasExited -or !$client.HasExited -or $game.ExitCode -or $client.ExitCode -or $why -or $err -or
            $ui -cne 'PASS offline WPF and Lua round trip' -or $out -notlike "mock $scene phase=*") {
            throw "Loop failed $scene $out $ui $err $why"
        }
        if ($Record) {
            $data=[IO.File]::ReadAllText((Join-Path $folder 'synthetic.trace'))
            if (!$data -or $data -match '[^0-9 \n-]') { throw 'Invalid synthetic recording' }
            [IO.File]::AppendAllText($tracks,("@"+$scene+[char]10+$data),[Text.Encoding]::ASCII)
        }
        Write-Output "PASS $out"
    } finally {
        foreach ($process in @($client,$game)) {
            if ($process) {
                if (!$process.HasExited) { $process.Kill(); [void]$process.WaitForExit(2000) }
                $process.Dispose()
            }
        }
    }
}
