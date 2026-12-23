# Installs WindowFall Pilot for the current Windows user, without administrator rights.
# The first time it downloads the speech engine and model (about 490 MB) from the sherpa-onnx project on GitHub.
# -SpeechFrom takes those files from a folder instead. -Uninstall removes the app, its shortcuts and its settings.
param([switch]$Uninstall, [switch]$NoLaunch, [string]$SpeechFrom)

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

# Speech to text runs on this PC. Every download is checked against its published SHA-256.
$speech = Join-Path $target 'speech'
$files = 'onnxruntime.dll', 'sherpa-onnx-c-api.dll', 'silero_vad.onnx', 'encoder.int8.onnx', 'decoder.int8.onnx', 'joiner.int8.onnx', 'tokens.txt'
$version = 'sherpa-onnx 1.13.8, parakeet-unified-en-0.6b'
$mark = Join-Path $speech 'version.txt'
if (-not ((Test-Path -LiteralPath $mark) -and (Get-Content -LiteralPath $mark -Raw).Trim() -eq $version)) {
    $work = Join-Path ([IO.Path]::GetTempPath()) 'pilot-speech'
    if (-not $SpeechFrom) {
        New-Item -ItemType Directory -Force -Path $work | Out-Null
        $releases = 'https://github.com/k2-fsa/sherpa-onnx/releases/download'
        $downloads = @(
            @('engine.tar.bz2', "$releases/v1.13.8/sherpa-onnx-v1.13.8-win-x64-shared-MT-Release-lib.tar.bz2", 'b8eedf41bd6d3779218887b48367bb7a3ece5aaa7667f01f69ee823a12b0a9e7'),
            @('silero_vad.onnx', "$releases/asr-models/silero_vad.onnx", '9e2449e1087496d8d4caba907f23e0bd3f78d91fa552479bb9c23ac09cbb1fd6'),
            @('model.tar.bz2', "$releases/asr-models/sherpa-onnx-nemo-parakeet-unified-en-0.6b-int8-non-streaming.tar.bz2", '99f63605b3a85a54c250c0869670a687b7d6598a47bf2421515e1f839a76e150'))
        foreach ($d in $downloads) {
            $file = Join-Path $work $d[0]
            Write-Host "Downloading $($d[0])"
            for ($i = 0; $i -lt 40; $i++) { # goes on where it stopped when the connection is slow or drops
                if ((Test-Path -LiteralPath $file) -and (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -eq $d[2]) { break }
                & "$env:WINDIR\System32\curl.exe" --location --fail --silent --show-error --continue-at - --speed-limit 200000 --speed-time 20 --output $file $d[1]
            }
            if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $d[2]) { throw "$($d[0]) could not be downloaded correctly. Delete $file and run this again." }
            if ($file -like '*.bz2') { & "$env:WINDIR\System32\tar.exe" -xjf $file -C $work; if ($LASTEXITCODE -ne 0) { throw "$($d[0]) could not be unpacked." } }
        }
        $SpeechFrom = $work
    }
    New-Item -ItemType Directory -Force -Path $speech | Out-Null
    foreach ($name in $files) {
        $from = Get-ChildItem -LiteralPath $SpeechFrom -Recurse -File -Filter $name | Select-Object -First 1
        if (-not $from) { throw "$name is missing in $SpeechFrom." }
        Copy-Item -LiteralPath $from.FullName -Destination (Join-Path $speech $name) -Force
    }
    Set-Content -LiteralPath $mark -Value $version -Encoding ASCII
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}

# The taskbar takes its icon from the shortcut. A file of its own avoids the copy Windows keeps from an older version.
$icon = Join-Path $target 'pilot.ico'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'src\pilot.ico') -Destination $icon -Force
$shell = New-Object -ComObject WScript.Shell
foreach ($path in $links) {
    $link = $shell.CreateShortcut($path); $link.TargetPath = $exe; $link.WorkingDirectory = $target; $link.Description = 'Tell your PC what to do'; $link.IconLocation = $icon; $link.Save()
}
Write-Host "WindowFall Pilot is installed in $target" -ForegroundColor Green
if (-not $NoLaunch) { Start-Process -FilePath $exe }
