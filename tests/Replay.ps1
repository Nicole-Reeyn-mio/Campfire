# Called by Run.ps1. Exchange actual desktop marker files with a simulated
# observer. Only synthetic state is written, under the isolated test build.
param([Parameter(Mandatory=$true)][string]$Lua,[switch]$Route,[switch]$Journey)
$ErrorActionPreference = 'Stop'
if ($Route -and $Journey) { throw 'Select one replay' }
$Lua = (Resolve-Path -LiteralPath $Lua).Path
$tag = $env:CAMPFIRE_TEST_CHANNEL
if ($tag -cnotmatch '^[0-9a-f]{32}$') { throw 'Replay requires a fresh offline test scope' }
$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root 'artifacts/tests'
$link = Join-Path $build "link-$tag"
if (Test-Path -LiteralPath $link) { throw 'Replay directory already exists' }
$state = Join-Path $link 'state.json'
$request = Join-Path $link 'read-sight.txt'
$receipt = Join-Path $link 'sight.json'
$temp = Join-Path $link 'pending.tmp'
$prior = Join-Path $link 'previous.tmp'
function Write-SyntheticReceipt([string]$Path, [string]$Body) {
    [IO.File]::WriteAllText($temp, $Body)
    # The desktop can have a short read lock on the previous heartbeat.
    for ($retry = 0; ; $retry++) {
        try {
            if ([IO.File]::Exists($Path)) {
                [IO.File]::Replace($temp, $Path, $prior)
                [IO.File]::Delete($prior)
            } else { [IO.File]::Move($temp, $Path) }
            return
        } catch [IO.IOException] {
            if ($retry -ge 5 -or ![IO.File]::Exists($temp)) { throw }
            Start-Sleep -Milliseconds 15
        }
    }
}
$info = New-Object System.Diagnostics.ProcessStartInfo
$info.FileName = Join-Path $build 'Check.exe'
$info.WorkingDirectory = $link
$driver = if ($Journey) { '--replay-journey' } elseif ($Route) { '--replay-route' } else { '--replay' }
$info.Arguments = $driver
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
$info.RedirectStandardOutput = $true
$info.RedirectStandardError = $true
$info.StandardErrorEncoding = [Text.Encoding]::UTF8
$info.StandardOutputEncoding = [Text.Encoding]::UTF8
$proc = $null
$created = $false
$markers = @()
$tickets = @()
$modes = @('r','t','u','u','u','u','u','u','u')
if ($Route) { $modes = @('r','t','c','q','q','q','q') }
if ($Journey) { $modes = @('r','v','s','i','y','j','j','j','f','i','x','j','j','j','f','i') }
$runs = @()
Push-Location -LiteralPath $root
try {
    [void](New-Item -ItemType Directory -Path $link)
    $created = $true
    $initial = @(& $Lua 'tests/TurnWatch.lua' $driver)
    if ($LASTEXITCODE -ne 0 -or $initial.Count -ne 1) { throw 'No initial mock heartbeat' }
    Write-SyntheticReceipt $state $initial[0]
    $proc = [Diagnostics.Process]::Start($info)
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while (!$proc.HasExited -and $clock.Elapsed.TotalSeconds -lt 48) {
        Start-Sleep -Milliseconds 25
        if (![IO.File]::Exists($request)) { continue }
        try { $marker = [IO.File]::ReadAllText($request) } catch [IO.IOException] { continue }
        if (!$marker -or $markers -ccontains $marker) { continue }
        if ($marker.Length -gt 224 -or $marker -cnotmatch '\A[0-9a-f:rtuqvsixyj-]+\z') { throw 'Unexpected replay marker' }
        $parts = $marker.Split(':')
        $i = $markers.Count
        $size = if ($i -lt 2) { 8 } else { 9 }
        if ($parts[5] -cin 'j','q') {
            if ($parts[9] -cne '2') { throw 'Missing fast step check' }
            $size++
        }
        if ($i -ge $modes.Count -or $parts.Count -ne $size -or
            $parts[5] -cne $modes[$i] -or $tickets -ccontains $parts[1]) {
            throw "Unexpected replay sequence at request $i"
        }
        if ($i -eq 2 -or ($Journey -and $parts[5] -ceq 'f')) {
            $run = $parts[8]
            if ($runs -ccontains $run) { throw 'A leg reused a former offer' }
            $runs += $run
        }
        if ($i -ge 2 -and $run -cne $parts[8]) { throw 'Replayed action check was silently restarted' }
        $markers += $marker
        $tickets += $parts[1]
        $frames = @(& $Lua 'tests/TurnWatch.lua' $driver @markers)
        if ($LASTEXITCODE -ne 0 -or $frames.Count -ne 2) { throw "Missing simulated response to request $i" }
        Write-SyntheticReceipt $state $frames[0]
        Write-SyntheticReceipt $receipt $frames[1]
    }
    if (!$proc.WaitForExit(8000)) { throw 'Mock observer test did not finish' }
    $output = $proc.StandardOutput.ReadToEnd().Trim()
    $errors = $proc.StandardError.ReadToEnd()
    if ($proc.ExitCode -ne 0 -or $errors -or $output -cne 'PASS offline WPF and Lua round trip' -or
        $markers.Count -ne $modes.Count -or [IO.File]::Exists($request) -or [IO.File]::Exists($receipt)) {
        throw "Observer replay failed after $($markers.Count) markers in $($clock.Elapsed.TotalSeconds)s. $output $errors"
    }
    Write-Output "$output ($($modes.Count) requests)"
} finally {
    Pop-Location
    if ($proc) {
        if (!$proc.HasExited) { [void]$proc.WaitForExit(8000) }
        $proc.Dispose()
    }
    if ($created -and [IO.Directory]::Exists($link) -and
        !([IO.File]::GetAttributes($link) -band [IO.FileAttributes]::ReparsePoint)) {
        foreach ($path in @($state,$request,$receipt,$temp,$prior)) { [IO.File]::Delete($path) }
        [IO.Directory]::Delete($link, $false)
    }
}
