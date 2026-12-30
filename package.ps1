param([switch]$StandardOnly)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
./build.ps1
$version=(Get-Content -Raw -Encoding UTF8 extension/manifest.json | ConvertFrom-Json).version
Copy-Item lib/pdf/NOTICES.txt dist/NOTICES.txt -Force
Compress-Archive -Path dist/Yichuang.exe,dist/NOTICES.txt,dist/extension,dist/ocr,dist/voice,dist/runtime,dist/README.md -DestinationPath dist/Yichuang-portable.zip -Force
$fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
# Compare the actual portable payload (including ocr, voice, runtime) before embedding it into either installer.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::OpenRead("$pwd/dist/Yichuang-portable.zip")
try{
    $entries=@{}
    foreach($entry in $zip.Entries){$entries[$entry.FullName.Replace('\','/')]=$entry}
    $distRoot=(Resolve-Path -LiteralPath 'dist').Path.TrimEnd('\')+'\'
    $payload=@('Yichuang.exe','README.md','NOTICES.txt')
    foreach($dirName in 'extension','ocr','voice','runtime'){
        $dirPath=Join-Path $distRoot $dirName
        foreach($file in Get-ChildItem -LiteralPath $dirPath -File -Recurse){
            $payload+=$file.FullName.Substring($distRoot.Length).Replace('\','/')
        }
    }
    foreach($key in $payload){
        if(!$entries.ContainsKey($key)){throw "Missing portable file: $key"}
        $stream=$entries[$key].Open()
        try{$digest=(Get-FileHash -InputStream $stream).Hash}finally{$stream.Dispose()}
        if($digest -ne (Get-FileHash -LiteralPath "dist/$key").Hash){throw "Portable mismatch: $key"}
    }
}finally{$zip.Dispose()}
$embeddedSource=Get-Content -Raw -Encoding UTF8 src/EmbeddedFile.cs
if($embeddedSource -notmatch '"haidass-translate-2\.0-143m-q8_0\.gguf",160207840L,"([0-9a-f]{64})"'){throw 'Cannot read Haidass model checksum from src/EmbeddedFile.cs'}
$bundleHash=$Matches[1]
function Make-Setup([string]$name,[bool]$offline){
    $flags=@();if($offline){$flags+='/define:OFFLINE'}
    $stage="$pwd/.tools/$name"
    & "$fx/csc.exe" /nologo /codepage:65001 /optimize+ /platform:x64 /target:winexe /win32manifest:src/app.manifest /win32icon:src/logo.ico @flags "/out:$stage" /resource:dist/Yichuang-portable.zip,portable.zip /r:System.Net.Http.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Windows.Forms.dll /r:System.Xaml.dll "/r:$fx/WPF/WindowsBase.dll" "/r:$fx/WPF/PresentationCore.dll" "/r:$fx/WPF/PresentationFramework.dll" /resource:src/AppDialog.xaml,AppDialog.xaml /resource:packaging/SetupWindow.xaml,SetupWindow.xaml /resource:src/logo.ico,logo.ico /r:Microsoft.CSharp.dll "$pwd\src\AppDialog.cs" "$pwd\src\EmbeddedFile.cs" "$pwd\src\ModelDownload.cs" "$pwd\packaging\Setup.cs" "$pwd\.tools\ReleaseVersion.cs"
    if($LASTEXITCODE){throw 'Setup build failed'}
    if((Get-Item -LiteralPath $stage).VersionInfo.ProductVersion -ne $version){throw "Installer release mismatch: $name"}
    if($offline){
        $model=Join-Path $pwd 'dist/models/haidass-translate-2.0-143m-q8_0.gguf'
        if((Get-FileHash -LiteralPath $model).Hash -ne $bundleHash){throw 'Haidass model checksum mismatch'}
        # Keep the large GGUF out of CLR managed resources. Append a 24-byte footer
        # ("YCGUF01\0" + offset + size) so Authenticode signing at EOF cannot shift reads.
        [long]$offset=(Get-Item -LiteralPath $stage).Length
        [long]$size=(Get-Item -LiteralPath $model).Length
        $magic=[byte[]]@(0x59,0x43,0x47,0x55,0x46,0x30,0x31,0x00)
        $src=[IO.File]::OpenRead($model)
        try{
            $out=[IO.File]::Open($stage,[IO.FileMode]::Append)
            try{
                $src.CopyTo($out)
                $out.Write($magic,0,$magic.Length)
                $offsetBytes=[BitConverter]::GetBytes($offset)
                $sizeBytes=[BitConverter]::GetBytes($size)
                $out.Write($offsetBytes,0,8)
                $out.Write($sizeBytes,0,8)
            }finally{$out.Dispose()}
        }finally{$src.Dispose()}
    }
    $test=Start-Process -FilePath $stage -ArgumentList '--verify' -WindowStyle Hidden -WorkingDirectory "$pwd/.tools" -Wait -PassThru
    if($test.ExitCode){throw "Setup verification failed: $name"}
    $live="dist/$name"
    $backup=$null
    if(Test-Path -LiteralPath $live){
        $backup=Join-Path $pwd ('.tools\'+$name+'-'+[Guid]::NewGuid().ToString('N')+'.bak')
        Move-Item -LiteralPath $live -Destination $backup
    }
    try{Move-Item -LiteralPath $stage -Destination $live}
    catch{if($backup -and !(Test-Path -LiteralPath $live)){Move-Item -LiteralPath $backup -Destination $live};throw}
    if($backup -and (Test-Path -LiteralPath $backup)){Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue}
    Get-Item $live | Select-Object FullName,Length
}
Make-Setup 'Yichuang-Setup.exe' $false
if(!$StandardOnly){Make-Setup 'Yichuang-Offline-Setup.exe' $true}
Get-FileHash dist/Yichuang.exe,dist/Yichuang-portable.zip | Format-Table -AutoSize
