$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    $options = @('/nologo','/optimize+','/platform:x64','/r:WPF\PresentationCore.dll','/r:WPF\WindowsBase.dll','/r:WPF\PresentationFramework.dll','/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/resource:Studio.xaml,Studio.xaml')
    $sources = @('Hid.cs','Control.cs','Tools.cs','LyricPages.cs','Studio.cs','Editor.cs','Tests.cs','NightShow.cs','StarCat.cs','Theater.cs')
    & $csc @options /target:exe /define:SIMULATION /out:Check.exe @sources Simulation.cs
    if ($LASTEXITCODE) {throw 'Test build failed'}
    & .\Check.exe --test
    if ($LASTEXITCODE) {throw 'Tests failed'}
    & $csc @options /target:winexe /out:PixelBarStudio2.exe @sources
    if ($LASTEXITCODE) {throw 'Build failed'}
    & $csc /nologo /r:WPF\PresentationCore.dll /r:WPF\WindowsBase.dll /out:Probe.exe Hid.cs Control.cs Probe.cs
    if ($LASTEXITCODE) {throw 'Probe build failed'}
} finally {Pop-Location}



