param([switch]$TestBuild)
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs = @('PresentationCore','WindowsBase','PresentationFramework','System.Speech') | ForEach-Object { '/r:'+(Join-Path $fx "WPF\$_.dll") }
Push-Location -LiteralPath $PSScriptRoot
try {
    $flags = @('/nologo','/platform:x64','/codepage:65001','/optimize+','/r:System.Xaml.dll','/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/resource:src\Familiar.xaml,Familiar','/resource:src\Camp.xaml,Camp','/target:winexe')
    if (Test-Path -LiteralPath 'src\Campfire.ico') { $flags += '/win32icon:src\Campfire.ico' }
    $target = 'Campfire.exe'
    if ($TestBuild) {
        [void][IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'artifacts\tests'))
        $target = 'artifacts\tests\Campfire.exe'
    }
    & (Join-Path $fx 'csc.exe') @flags @refs "/out:$target" src\*.cs
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
} finally { Pop-Location }
