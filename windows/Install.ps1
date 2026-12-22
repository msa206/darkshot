# Installs Darkshot for the current user, or updates it. No admin rights needed. The program is in the folder next to this file.
$ErrorActionPreference = 'Stop'

$new = Join-Path $PSScriptRoot 'Darkshot'
if (-not (Test-Path (Join-Path $new 'Darkshot.exe'))) { throw 'The Darkshot folder has to be next to this file. Unzip everything first.' }
$installed = "$env:LOCALAPPDATA\Programs\Darkshot"
$exe = Join-Path $installed 'Darkshot.exe'

# Close the running copy, if any. It can't be replaced while it runs.
if (Get-Process Darkshot -ErrorAction SilentlyContinue) {
    Start-Process (Join-Path $new 'Darkshot.exe') '--quit' -Wait
    Get-Process Darkshot -ErrorAction SilentlyContinue | Wait-Process -Timeout 10
}

if (Test-Path $installed) { Remove-Item -Recurse -Force $installed }
New-Item -ItemType Directory -Force (Split-Path $installed) | Out-Null
Copy-Item -Recurse $new $installed
Get-ChildItem -Recurse -File $installed | Unblock-File # it came from the internet, and Windows would ask about every start

$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut("$([Environment]::GetFolderPath('Programs'))\Darkshot.lnk")
$shortcut.TargetPath = $exe
$shortcut.Description = 'Take, annotate and share screenshots'
$shortcut.Save()

# Start it from the desktop, like a click in the Start menu. With Start-Process it would belong to whatever ran this script,
# and some coding tools force-close everything they started when their session ends. (8 = the desktop, 1 = as an object)
$desktop = (New-Object -ComObject Shell.Application).Windows().FindWindowSW(0, 0, 8, [ref]0, 1)
$desktop.Document.Application.ShellExecute($exe, '--background')
"Installed and running: $exe"
