param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'))

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    throw 'The 64-bit .NET Framework 4.x compiler is required.'
}

$source = Join-Path $PSScriptRoot 'src'
$output = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $output -Force | Out-Null
$executable = Join-Path $output 'Zero2FirmwareMapper.exe'
$references = @(
    'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll',
    'System.Xaml.dll', 'System.IO.Compression.dll'
) | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$files = (Get-ChildItem -LiteralPath $source -Filter '*.cs').FullName
$layout = Join-Path $source 'MainWindow.xaml'
$artwork = Join-Path $source 'assets\zero2-pink.png'

& $compiler /nologo /optimize+ /warnaserror+ /platform:x86 /target:winexe "/out:$executable" @references "/resource:$layout,MainWindow.xaml" "/resource:$artwork,Zero2Controller.png" @files
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
Write-Output $executable
