# Builds WindowFall Pilot with the C# compiler that is part of Windows.
# Nothing is downloaded. -Test builds and runs the tests instead.
param([string]$OutDir = (Join-Path $PSScriptRoot 'bin'), [switch]$Test, [switch]$NoRun)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw "The Windows C# compiler was not found at $compiler. Pilot needs 64-bit Windows 10 or 11." }

$src = Join-Path $PSScriptRoot 'src'
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$references = 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', 'System.Security.dll', 'System.Management.dll', 'Microsoft.CSharp.dll', 'System.Xaml.dll',
    'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll', 'WPF\UIAutomationClient.dll', 'WPF\UIAutomationTypes.dll' |
    ForEach-Object { "/reference:$(Join-Path $framework $_)" }
$common = @('/nologo', '/optimize+', '/platform:x64', '/warnaserror+', '/codepage:65001', "/win32manifest:$src\app.manifest", "/resource:$src\prompt.txt,prompt.txt") + $references
$engine = 'Native.cs', 'Desktop.cs', 'Apps.cs', 'Policy.cs', 'Commands.cs', 'Store.cs', 'Quick.cs', 'Files.cs', 'Claude.cs', 'Dial.cs', 'Agent.cs', 'Ears.cs', 'AssemblyInfo.cs' | ForEach-Object { Join-Path $src $_ }

if ($Test) {
    $exe = Join-Path $OutDir 'PilotTests.exe'
    & $compiler @common /target:exe "/out:$exe" @engine (Join-Path $PSScriptRoot 'tests\PilotTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'The test build failed.' }
    if ($NoRun) { return }
    & $exe
    exit $LASTEXITCODE
}

$icon = Join-Path $src 'pilot.ico'
$exe = Join-Path $OutDir 'WindowFall Pilot.exe'
$speech = "/reference:$(Join-Path $framework 'WPF\System.Speech.dll')"
$layouts = 'Theme.xaml', 'Main.xaml', 'Overlay.xaml' | ForEach-Object { "/resource:$src\$_,$_" }
$views = 'App.cs', 'MainView.cs', 'OverlayView.cs', 'Look.cs', 'Mic.cs', 'Voice.cs' | ForEach-Object { Join-Path $src $_ }
& $compiler @common /target:winexe "/out:$exe" "/win32icon:$icon" @layouts $speech @engine @views
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
Write-Output $exe
