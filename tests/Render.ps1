param([switch]$Refresh)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
 $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
 $refs = @('PresentationCore','WindowsBase','PresentationFramework') | ForEach-Object { '/r:'+(Join-Path $fx "WPF\$_.dll") }
 [void][IO.Directory]::CreateDirectory((Join-Path (Get-Location) 'artifacts\tests'))
 & (Join-Path $fx 'csc.exe') /nologo /codepage:65001 /platform:x64 @refs /r:System.Xaml.dll /resource:src\Familiar.xaml,Familiar /resource:src\Camp.xaml,Camp /out:artifacts\tests\Render.exe tests\Render.cs src\Artwork.cs
 if ($LASTEXITCODE -ne 0) { throw 'Renderer build failed.' }
 Push-Location -LiteralPath '.\artifacts\tests'
 try {
   & '.\Render.exe'
   if ($LASTEXITCODE -ne 0) { throw 'Preview failed.' }
 } finally { Pop-Location }
 if ($Refresh) {
   foreach ($file in 'cat.png','bubble.png','chat.png') {
     Copy-Item -LiteralPath "artifacts\tests\preview\$file" -Destination "preview\$file" -Force
   }
   Copy-Item -LiteralPath 'artifacts\tests\preview\Campfire.ico' -Destination 'src\Campfire.ico' -Force
 }
} finally { Pop-Location }
