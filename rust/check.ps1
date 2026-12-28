# Windows only. Run the Rust tests against a live build of the C# reference functions.
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$tmp=Join-Path ([IO.Path]::GetTempPath()) ('pixelbar-comparison-'+[Guid]::NewGuid().ToString('N'))
$previous=$env:PIXELBAR_VECTORS
Push-Location -LiteralPath $root
try {
    New-Item -ItemType Directory -Path $tmp | Out-Null
    $csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $exe=Join-Path $tmp 'Reference.exe'
    $env:PIXELBAR_VECTORS=Join-Path $tmp 'vectors.tsv'
    $sources=@('Control.cs','Hid.cs','Tools.cs','AgentDisplay.cs','AgentMonitor.cs',
               'StarCat.cs','SceneRules.cs','LyricPages.cs','rust\tests\Reference.cs')
    & $csc /nologo /platform:x64 /optimize+ /codepage:65001 /r:WPF\PresentationCore.dll /r:WPF\WindowsBase.dll /r:System.Drawing.dll /target:exe "/out:$exe" @sources
    if($LASTEXITCODE){throw 'Reference build failed'}
    & $exe $env:PIXELBAR_VECTORS
    if($LASTEXITCODE){throw 'Reference generation failed'}
    cargo test --manifest-path rust/Cargo.toml --locked --offline --test parity -- --ignored --nocapture
    if($LASTEXITCODE){throw 'C# and Rust differ'}
} finally {
    $env:PIXELBAR_VECTORS=$previous
    foreach($leaf in 'Reference.exe','vectors.tsv') {
        $file=Join-Path $tmp $leaf
        if(Test-Path -LiteralPath $file){ Remove-Item -LiteralPath $file -Force }
    }
    if(Test-Path -LiteralPath $tmp){[IO.Directory]::Delete($tmp)}
    Pop-Location
}
