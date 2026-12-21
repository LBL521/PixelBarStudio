param([switch]$Fast)
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try{
    $meta="$env:windir\System32\WinMetadata"
    $csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    $refs=@('/nologo','/platform:x64','/optimize+','/r:System.Runtime.dll','/r:System.Runtime.WindowsRuntime.dll','/r:WPF\PresentationCore.dll','/r:WPF\WindowsBase.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Web.Extensions.dll','/r:System.Threading.Tasks.dll','/r:System.Runtime.InteropServices.WindowsRuntime.dll')
    foreach($item in 'Foundation','Media','Graphics','Storage'){$refs+="/r:$meta\Windows.$item.winmd"}
    $sources=@('Control.cs','Hid.cs','Tools.cs','LyricPages.cs','PocketNative.cs','AgentDisplay.cs','AgentMonitor.cs','SceneRules.cs','PocketLights.cs','PocketSwitch.cs','PocketTimer.cs','PocketAgent.cs','PocketExtra.cs','PocketLibrary.cs','VersePanel.cs','StarCat.cs')
    $sources+=@(Get-ChildItem $PSScriptRoot -Filter '*.cs'|Where-Object Name -NotMatch 'Tests.cs$'|ForEach-Object FullName)
    if(!$Fast){
        & $csc @refs /target:exe /define:SIMULATION /define:POCKET_TEST /out:StudioV2Tests.exe @sources Simulation.cs V2\PocketTests.cs V2\StudioTests.cs
        if ($LASTEXITCODE) {throw 'Test build failed'}
        .\StudioV2Tests.exe
        if ($LASTEXITCODE) {throw 'Tests failed'}
    }
    & $csc @refs /target:winexe /out:PixelBarV2.exe @sources
    if ($LASTEXITCODE) {throw 'Build failed'}
}finally{Pop-Location}
