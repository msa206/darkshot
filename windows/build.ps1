<#
  Builds Darkshot and installs it for the current user. No admin rights needed.

    .\build.ps1              build, install to %LOCALAPPDATA%\Programs\Darkshot, and start it
    .\build.ps1 -OutputOnly  only build, into .\artifacts\Darkshot
    .\build.ps1 -Test        only run the tests
#>
param([switch]$OutputOnly, [switch]$Test)
$ErrorActionPreference = 'Stop'

# The .NET 10 SDK, installed for this user only. Get it again with Microsoft's dotnet-install.ps1 -Channel 10.0
$dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

if ($Test) {
    & $dotnet test (Join-Path $PSScriptRoot 'tests\Darkshot.Tests')
    exit $LASTEXITCODE
}

$output = Join-Path $PSScriptRoot 'artifacts\Darkshot'
if (Test-Path $output) { Remove-Item -Recurse -Force $output }
& $dotnet publish (Join-Path $PSScriptRoot 'src\Darkshot\Darkshot.csproj') -c Release -o $output --self-contained true -p:PublishReadyToRun=true -p:DebugType=none -v q -nologo
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
if ($OutputOnly) { "Built: $output"; return }

$installed = "$env:LOCALAPPDATA\Programs\Darkshot"
$exe = Join-Path $installed 'Darkshot.exe'

# Close the running copy, if any. It can't be replaced while it runs.
if (Get-Process Darkshot -ErrorAction SilentlyContinue) {
    Start-Process (Join-Path $output 'Darkshot.exe') '--quit' -Wait
    Get-Process Darkshot -ErrorAction SilentlyContinue | Wait-Process -Timeout 10
}

if (Test-Path $installed) { Remove-Item -Recurse -Force $installed }
New-Item -ItemType Directory -Force (Split-Path $installed) | Out-Null
Move-Item $output $installed
Remove-Item (Split-Path $output)

$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut("$([Environment]::GetFolderPath('Programs'))\Darkshot.lnk")
$shortcut.TargetPath = $exe
$shortcut.Description = 'Take, annotate and share screenshots'
$shortcut.Save()

# Start it from the desktop, like a click in the Start menu. With Start-Process it would belong to whatever ran this script,
# and some coding tools force-close everything they started when their session ends. (8 = the desktop, 1 = as an object)
$desktop = (New-Object -ComObject Shell.Application).Windows().FindWindowSW(0, 0, 8, [ref]0, 1)
$desktop.Document.Application.ShellExecute($exe, '--background')
"Installed and running: $exe"
