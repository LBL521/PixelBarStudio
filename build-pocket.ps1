$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
$meta="$env:windir\System32\WinMetadata"
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refs=@('/nologo','/platform:x64','/optimize+','/r:System.Runtime.dll','/r:System.Runtime.WindowsRuntime.dll',"/r:$meta\Windows.Media.winmd","/r:$meta\Windows.Foundation.winmd",'/r:WPF\PresentationCore.dll','/r:WPF\WindowsBase.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll')
$refs+=@('/r:System.Web.Extensions.dll','/r:System.Threading.Tasks.dll','/r:System.Runtime.InteropServices.WindowsRuntime.dll')
$sources=@('Control.cs','Hid.cs','Tools.cs','LyricPages.cs','PocketModes.cs','PocketNative.cs','Pocket.cs','AgentDisplay.cs','AgentMonitor.cs','SceneRules.cs','LightRules.cs','PocketLights.cs','PocketScenes.cs','PocketSwitch.cs','PocketTimer.cs','PocketAgent.cs','CloudLyrics.cs','PocketExtra.cs','PocketLibrary.cs','VersePanel.cs','StarCat.cs')
& $csc @refs /target:exe /define:SIMULATION /define:POCKET_TEST /out:PocketTests.exe @sources Simulation.cs PocketTests.cs
if ($LASTEXITCODE) {throw 'Test build failed'}
.\PocketTests.exe
if ($LASTEXITCODE) {throw 'Test failed'}
& $csc @refs /target:winexe /out:PixelBarPocketPlus.exe @sources
if ($LASTEXITCODE) {throw 'Build failed'}
Copy-Item -LiteralPath .\PixelBarPocketPlus.exe -Destination .\PixelBarPocket.exe -Force
} finally { Pop-Location }
