param([switch]$Probe, [switch]$Live, [switch]$CompareSpeech, [string]$Lua, [switch]$FullWatch)
$ErrorActionPreference = 'Stop'
$previousFixtures = $env:CAMPFIRE_TEST_VIEWS
$previousActions = $env:CAMPFIRE_TEST_TURNS
$previousRoam = $env:CAMPFIRE_TEST_ROAM
$previousFullWatch = $env:CAMPFIRE_TEST_FULL_WATCH
$previousChannel = $env:CAMPFIRE_TEST_CHANNEL
if ($Lua) { $Lua = (Resolve-Path -LiteralPath $Lua).Path }
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs = @('PresentationCore','WindowsBase','PresentationFramework','System.Speech') | ForEach-Object { '/r:'+(Join-Path $fx "WPF\$_.dll") }
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
  $env:CAMPFIRE_TEST_VIEWS=$null
  $env:CAMPFIRE_TEST_TURNS=$null
  $env:CAMPFIRE_TEST_ROAM=$null
  $env:CAMPFIRE_TEST_FULL_WATCH=if($FullWatch){'1'}else{$null}
  $env:CAMPFIRE_TEST_CHANNEL=[guid]::NewGuid().ToString('N')
  if ($Lua) {
    foreach ($case in @('Observer','GameLog','Perspective','TurnWatch','TrailGuide','TrailHint','Roam','StepWatch','WalkLab')) {
      $options = @()
      if ($case -in 'Perspective','TurnWatch','Roam') { $options += '--fixtures' }
      $report = @(& $Lua "tests/$case.lua" @options)
      if ($LASTEXITCODE -ne 0 -or $report.Count -ne (1 + $options.Count) -or $report[-1] -notmatch '^PASS [a-z ]+simulation$') {
        throw "Failed Lua simulation: $case"
      }
      Write-Output $report[-1]
      if ($case -eq 'Perspective') { $env:CAMPFIRE_TEST_VIEWS = $report[0] }
      if ($case -eq 'TurnWatch') { $env:CAMPFIRE_TEST_TURNS = $report[0] }
      if ($case -eq 'Roam') { $env:CAMPFIRE_TEST_ROAM = $report[0] }
    }
  }
  & .\tests\Render.ps1
  & .\build.ps1 -TestBuild
  $flags = @('/nologo','/platform:x64','/codepage:65001','/r:System.Xaml.dll','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/resource:src\Familiar.xaml,Familiar','/resource:src\Camp.xaml,Camp')
  $targets = @('Check','Speech')
  if($Probe){ $targets += 'Probe' }
  if($Live){ $targets += 'Live' }
  foreach ($name in $targets) {
    $main = if ($name -eq 'Speech') { 'SpeechTest' } else { $name }
    $defines = @()
    if ($name -in 'Check','Speech') { $defines += '/define:OFFLINE_CHECKS' }
    $sources = @("tests\$name.cs", 'src\*.cs')
    if ($name -eq 'Check') { $sources += @('tests\SightChecks.cs','tests\ReminderChecks.cs','tests\PracticeChecks.cs','tests\SurveyChecks.cs','tests\ScoutChecks.cs','tests\GuideChecks.cs','tests\JourneyChecks.cs','tests\CompanyChecks.cs','tests\WalkChecks.cs') }
    & (Join-Path $fx 'csc.exe') @flags @refs @defines '/resource:src\Adventure.xaml,Adventure' '/resource:src\Sight.xaml,Sight' '/resource:src\Practice.xaml,Practice' '/resource:src\Survey.xaml,Survey' '/resource:src\Guide.xaml,Guide' '/resource:src\Journey.xaml,Journey' '/resource:src\Company.xaml,Company' '/resource:src\WalkReplay.xaml,WalkReplay' '/resource:src\WalkSamples.txt,WalkSamples' "/main:Campfire.$main" "/out:artifacts\tests\$name.exe" @sources
    if ($LASTEXITCODE -ne 0) { throw 'test compile failed' }
    if ($Lua -and $name -eq 'Check') {
        & .\tests\Replay.ps1 -Lua $Lua
        & .\tests\Replay.ps1 -Lua $Lua -Route
        & .\tests\Replay.ps1 -Lua $Lua -Journey
    }
    Push-Location -LiteralPath '.\artifacts\tests'
    try {
      if ($name -eq 'Speech' -and $CompareSpeech) {
        & '.\Speech.exe' (Resolve-Path -LiteralPath '..\..\runtime\speech\CampfireSpeech.exe').Path
      } else { & ".\$name.exe" }
      if ($LASTEXITCODE -ne 0) { throw "failed $name" }
    } finally { Pop-Location }
  }
} finally {
  $env:CAMPFIRE_TEST_VIEWS = $previousFixtures
  $env:CAMPFIRE_TEST_TURNS = $previousActions
  $env:CAMPFIRE_TEST_ROAM = $previousRoam
  $env:CAMPFIRE_TEST_FULL_WATCH = $previousFullWatch
  $env:CAMPFIRE_TEST_CHANNEL = $previousChannel
  Pop-Location
}
