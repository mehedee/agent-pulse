param([ValidateSet('out','stage')][string]$OutputFolder='out')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs=@('/nologo','/optimize+','/platform:x64','/r:System.Web.Extensions.dll')
New-Item -Force -Type Directory $OutputFolder | Out-Null
function Build-Program([string]$name,[string[]]$options){
 & "$fx\csc.exe" @refs "/out:$OutputFolder\$name.exe" @options Windows\Usage.cs Windows\ClaudeStatus.cs Windows\Assessment.cs Windows\Options.cs Windows\WidgetPreferences.cs Windows\AlertRules.cs
 if($LASTEXITCODE){throw "Compilation failed for $name"}
}
Build-Program PulseStatus @('Windows\Bridge.cs')
if(Test-Path Windows\Tests.cs){Build-Program Checks @('Windows\Tests.cs','Windows\Monitor.cs','Windows\State.cs','Windows\StateTests.cs','Windows\ProviderTests.cs','Windows\Updater.cs','Windows\V4Tests.cs','Windows\PlacementRules.cs','Windows\PlacementTests.cs','Windows\ClaudeTests.cs'); & ".\$OutputFolder\Checks.exe"; if($LASTEXITCODE){throw 'Checks failed'}}
if(Test-Path Windows\App.cs){
 $ui=@("/lib:$fx\WPF",'/r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,UIAutomationClient.dll,UIAutomationTypes.dll,System.Xaml.dll,System.Windows.Forms.dll,System.Drawing.dll','/target:winexe','/win32icon:Assets\pulse.ico','/resource:Assets\codex.path,codex','/resource:Assets\claude.path,claude','Windows\App.cs','Windows\Monitor.cs','Windows\Settings.cs','Windows\SettingsLayout.cs','Windows\State.cs','Windows\Health.cs','Windows\Placement.cs','Windows\PlacementRules.cs','Windows\Floating.cs','Windows\Views.cs','Windows\WidgetView.cs','Windows\WidgetSettings.cs','Windows\AlertSettings.cs','Windows\Updater.cs')
 Build-Program AgentPulse $ui
 Copy-Item -LiteralPath 'Assets\provider-logos.html' -Destination $OutputFolder
}
