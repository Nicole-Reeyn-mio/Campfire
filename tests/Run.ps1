param([switch]$Probe, [switch]$Live, [switch]$CompareSpeech)
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs = @('PresentationCore','WindowsBase','PresentationFramework','System.Speech') | ForEach-Object { '/r:'+(Join-Path $fx "WPF\$_.dll") }
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
  & .\tests\Render.ps1
  & .\build.ps1 -TestBuild
  $flags = @('/nologo','/platform:x64','/codepage:65001','/r:System.Xaml.dll','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/resource:src\Familiar.xaml,Familiar','/resource:src\Camp.xaml,Camp')
  $targets = @('Check','Speech')
  if($Probe){ $targets += 'Probe' }
  if($Live){ $targets += 'Live' }
  foreach ($name in $targets) {
    $main = if ($name -eq 'Speech') { 'SpeechTest' } else { $name }
    & (Join-Path $fx 'csc.exe') @flags @refs "/main:Campfire.$main" "/out:artifacts\tests\$name.exe" "tests\$name.cs" src\*.cs
    if ($LASTEXITCODE -ne 0) { throw 'test compile failed' }
    Push-Location -LiteralPath '.\artifacts\tests'
    try {
      if ($name -eq 'Speech' -and $CompareSpeech) {
        & '.\Speech.exe' (Resolve-Path -LiteralPath '..\..\runtime\speech\CampfireSpeech.exe').Path
      } else { & ".\$name.exe" }
      if ($LASTEXITCODE -ne 0) { throw "failed $name" }
    } finally { Pop-Location }
  }
} finally { Pop-Location }
