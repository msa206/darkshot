<#
  Builds Darkshot and installs it for the current user. No admin rights needed.

    .\build.ps1              build, install to %LOCALAPPDATA%\Programs\Darkshot, and start it
    .\build.ps1 -OutputOnly  only build, into .\artifacts\Darkshot
    .\build.ps1 -Package     only build, and make the zip for a release: .\artifacts\Darkshot-windows.zip
    .\build.ps1 -Test        only run the tests
#>
param([switch]$OutputOnly, [switch]$Package, [switch]$Test)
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

$artifacts = Split-Path $output
Copy-Item (Join-Path $PSScriptRoot 'Install.*') $artifacts
Copy-Item (Join-Path $PSScriptRoot '..\LICENSE*') $output
if ($Package) {
    $zip = Join-Path $artifacts 'Darkshot-windows.zip'
    Compress-Archive -Force $output, (Join-Path $artifacts 'Install.cmd'), (Join-Path $artifacts 'Install.ps1') $zip
    "Built: $zip"
    return
}

& (Join-Path $artifacts 'Install.ps1')
Remove-Item -Recurse -Force $artifacts
