# Installs WindowFall Pilot for the current Windows user. No administrator rights and no downloads.
# -Uninstall removes the app, its shortcuts and its settings.
param([switch]$Uninstall, [switch]$NoLaunch)

$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\WindowFall Pilot'
$exe = Join-Path $target 'WindowFall Pilot.exe'
$links = @((Join-Path ([Environment]::GetFolderPath('Programs')) 'WindowFall Pilot.lnk'), (Join-Path ([Environment]::GetFolderPath('Desktop')) 'WindowFall Pilot.lnk'))

# Only a copy that runs from the installed location is stopped.
Get-Process -Name 'WindowFall Pilot' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | ForEach-Object { $_.Kill(); $_.WaitForExit() }

if ($Uninstall) {
    Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'WindowFall Pilot' -ErrorAction SilentlyContinue # absent unless "Start with Windows" was on
    foreach ($path in $links + $target + (Join-Path $env:LOCALAPPDATA 'WindowFall Pilot')) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force } }
    Write-Host 'WindowFall Pilot was removed.'
    return
}

$built = & (Join-Path $PSScriptRoot 'build.ps1') -OutDir (Join-Path ([IO.Path]::GetTempPath()) ('pilot-' + [guid]::NewGuid().ToString('N')))
New-Item -ItemType Directory -Force -Path $target | Out-Null
Copy-Item -LiteralPath $built -Destination $exe -Force
Remove-Item -LiteralPath (Split-Path -Parent $built) -Recurse -Force

# The taskbar takes its icon from the shortcut. A file of its own avoids the copy Windows keeps from an older version.
$icon = Join-Path $target 'pilot.ico'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'src\pilot.ico') -Destination $icon -Force
$shell = New-Object -ComObject WScript.Shell
foreach ($path in $links) {
    $link = $shell.CreateShortcut($path); $link.TargetPath = $exe; $link.WorkingDirectory = $target; $link.Description = 'Tell your PC what to do'; $link.IconLocation = $icon; $link.Save()
}
Write-Host "WindowFall Pilot is installed in $target" -ForegroundColor Green
if (-not $NoLaunch) { Start-Process -FilePath $exe }
