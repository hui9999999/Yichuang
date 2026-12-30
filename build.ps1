param([switch]$Testing)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
New-Item -ItemType Directory -Force dist | Out-Null
$refs=Get-ChildItem "$env:WINDIR\System32\WinMetadata\*.winmd" | ForEach-Object {"/r:$($_.FullName)"}
$refs+=('Accessibility','System.Security','System.Runtime','System.Runtime.WindowsRuntime','System.Runtime.InteropServices.WindowsRuntime','System.Web.Extensions','System.Net.Http','System.Drawing','System.Windows.Forms','System.IO.Compression','System.IO.Compression.FileSystem','System.Xaml','System.Xml.Linq','WPF/PresentationCore','WPF/PresentationFramework','WPF/WindowsBase','WPF/UIAutomationClient','WPF/UIAutomationTypes') | ForEach-Object {"/r:$fx/$_.dll"}
$refs+="/r:$fx/netstandard.dll"
foreach($n in 'NAudio.Core','NAudio.Wasapi'){
    $refs+="/r:lib/voice/$n.dll"
    $refs+="/resource:lib/voice/$n.dll,PdfLib.$n.dll"
}
$refs+='/r:lib/Microsoft.ML.OnnxRuntime.dll'
$refs+='/resource:lib/Microsoft.ML.OnnxRuntime.dll,PdfLib.Microsoft.ML.OnnxRuntime.dll'
$pdfLibraries=Get-ChildItem lib/pdf/*.dll | Where-Object Name -NotMatch 'Package|DocumentLayoutAnalysis'
foreach($lib in $pdfLibraries){$refs+="/r:$($lib.FullName)";$refs+="/resource:$($lib.FullName),PdfLib.$($lib.Name)"}
$refs+='/resource:lib/pdf/NOTICES.txt,PdfLib.NOTICES.txt'
# All application prompts (including setup) must use the shared themed dialog.
$legacy=Get-ChildItem src,packaging -Recurse -Filter *.cs | Select-String -Pattern '\bMessageBox(?:A|W)?\s*\.\s*Show\s*\('
if($legacy){throw "Use AppDialog or ConfirmDialog instead of a native message box: $($legacy[0].Path):$($legacy[0].LineNumber)"}
$src=Get-ChildItem src/*.cs | ForEach-Object FullName
$version=(Get-Content -Raw -Encoding UTF8 extension/manifest.json | ConvertFrom-Json).version
if($version -notmatch '^\d+\.\d+\.\d+$'){throw 'Expected a three-part release version'}
New-Item -ItemType Directory -Force .tools | Out-Null
$versionSource=Join-Path $PSScriptRoot '.tools/ReleaseVersion.cs'
@"
[assembly:System.Reflection.AssemblyFileVersion("$version.0")]
[assembly:System.Reflection.AssemblyInformationalVersion("$version")]
"@ | Set-Content -LiteralPath $versionSource -Encoding ASCII
$src+=$versionSource
$dest='dist/Yichuang.next.exe'
if($Testing){
    New-Item -ItemType Directory -Force .tools | Out-Null
    $dest="$pwd\.tools\Yichuang.Tests.exe"
    $refs+="/r:$fx/WPF/UIAutomationProvider.dll"
    $src+=@('/define:TESTING',"$pwd\tests\Tests.cs")
}
& "$fx/csc.exe" /nologo /codepage:65001 /optimize+ /platform:x64 /target:winexe "/out:$dest" /win32manifest:src/app.manifest /resource:src/Main.xaml,Main.xaml /resource:src/AppDialog.xaml,AppDialog.xaml /win32icon:src/logo.ico $refs $src
if($LASTEXITCODE){throw 'Build failed'}
$verified=0
foreach($line in Get-Content -LiteralPath 'lib/ocr/SOURCES.txt'){
    if($line -match '^([0-9a-f]{64})  ([a-zA-Z0-9_.-]+\.onnx)$'){
        $hash=$Matches[1];$name=$Matches[2]
        if((Get-FileHash -LiteralPath "lib/ocr/$name").Hash -ne $hash){throw "Invalid OCR model: $name"}
        $verified++
    }
}
if($verified -ne 4){throw 'Incomplete OCR model manifest'}
& ./speech/build.ps1 (Split-Path $dest -Parent) -Testing:$Testing
& ./packaging/runtime.ps1 (Split-Path $dest -Parent)
& ./haidass/build.ps1 (Split-Path $dest -Parent)
$ocrDest=Join-Path (Split-Path $dest -Parent) 'ocr'
New-Item -ItemType Directory -Force $ocrDest | Out-Null
$ocrExpected=@{}
foreach($file in Get-ChildItem lib/ocr -File){
    $ocrExpected[$file.Name]=$true
    $out=Join-Path $ocrDest $file.Name
    if(!(Test-Path -LiteralPath $out) -or (Get-FileHash $file.FullName).Hash -ne (Get-FileHash -LiteralPath $out).Hash){
        Copy-Item -LiteralPath $file.FullName -Destination $out -Force
    }
}
foreach($stale in Get-ChildItem -LiteralPath $ocrDest -File){
    if(!$ocrExpected.ContainsKey($stale.Name)){Remove-Item -LiteralPath $stale.FullName -Force}
}
if(!$Testing){
    $live=Join-Path $PSScriptRoot 'dist\Yichuang.exe'
    if(Test-Path -LiteralPath $live){
        New-Item -ItemType Directory -Force .tools | Out-Null
        $backup=Join-Path $PSScriptRoot ('.tools\Yichuang-'+[Guid]::NewGuid().ToString('N')+'.bak')
        Move-Item -LiteralPath $live -Destination $backup
    }
    try{Move-Item -LiteralPath $dest -Destination $live}
    catch{if($backup -and !(Test-Path -LiteralPath $live)){Move-Item -LiteralPath $backup -Destination $live};throw}
    if($backup -and (Test-Path -LiteralPath $backup)){Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue}
    $dest=$live
    $extDest=Join-Path $PSScriptRoot 'dist\extension'
    New-Item -ItemType Directory -Force $extDest | Out-Null
    $extExpected=@{}
    foreach($orig in Get-ChildItem -File extension){$extExpected[$orig.Name]=$true}
    foreach($stale in Get-ChildItem -LiteralPath $extDest -File){
        if(!$extExpected.ContainsKey($stale.Name)){Remove-Item -LiteralPath $stale.FullName -Force}
    }
    Copy-Item -Recurse -Force extension dist
    Copy-Item -LiteralPath README.md -Destination dist/README.md -Force
    if((Get-Item $live).VersionInfo.ProductVersion -ne $version){throw 'Application release version mismatch'}
    foreach($file in Get-ChildItem -File dist/extension){
        $original=Join-Path 'extension' $file.Name
        if(!(Test-Path -LiteralPath $original) -or (Get-FileHash -LiteralPath $original).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash){throw "Extension mismatch: $file"}
    }
}
Get-Item $dest | Select-Object FullName,Length






