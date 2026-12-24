# Builds out\AgentPulse-<version>-x64.msi with WiX 3.14 binaries in tools\wix (not committed).
param([string]$Wix="$PSScriptRoot\tools\wix")
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
& .\build.ps1 out
$version=(Select-String Windows\Updater.cs -Pattern 'Version="([\d.]+)"').Matches[0].Groups[1].Value
$obj="out\AgentPulse.wixobj"; $msi="out\AgentPulse-$version-x64.msi"
& "$Wix\candle.exe" -nologo -arch x64 "-dVersion=$version" -dBin=out -dAssets=Assets -out $obj installer\AgentPulse.wxs
if($LASTEXITCODE){throw 'candle failed'}
& "$Wix\light.exe" -nologo -sice:ICE91 -out $msi $obj
if($LASTEXITCODE){throw 'light failed'}
Remove-Item out\AgentPulse.wixobj, out\*.wixpdb -ErrorAction SilentlyContinue
Get-Item $msi | Select-Object Name,Length
