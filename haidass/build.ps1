param([string]$OutputFolder)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$cpp=Join-Path $PSScriptRoot 'Yichuang.Haidass.cpp'
$destDir=Join-Path $OutputFolder 'runtime\haidass'
New-Item -ItemType Directory -Force $destDir | Out-Null
$dest=Join-Path $destDir 'Yichuang.Haidass.exe'
$obj=Join-Path $repo '.tools\Yichuang.Haidass.obj'
New-Item -ItemType Directory -Force (Join-Path $repo '.tools') | Out-Null

if((Test-Path -LiteralPath $dest) -and ((Get-Item -LiteralPath $dest).LastWriteTimeUtc -ge (Get-Item -LiteralPath $cpp).LastWriteTimeUtc)){
    return
}

$vcvars=$null
$vswhere='C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'
if(Test-Path -LiteralPath $vswhere){
    $install=& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if($install){
        $candidate=Join-Path $install 'VC\Auxiliary\Build\vcvars64.bat'
        if(Test-Path -LiteralPath $candidate){$vcvars=$candidate}
    }
}
if(!$vcvars){
    $fallback='D:\env\VSBuildTools\install\VC\Auxiliary\Build\vcvars64.bat'
    if(Test-Path -LiteralPath $fallback){$vcvars=$fallback}
}
if(!$vcvars){throw 'MSVC Build Tools (vcvars64.bat) not found.'}

# Compile directly to a stage path then swap cleanly so a running instance doesn't corrupt output.
$stage=Join-Path $repo '.tools\Yichuang.Haidass.next.exe'
$cmd="call `"$vcvars`" >nul && cl /nologo /O2 /EHsc /std:c++20 /arch:AVX2 /MT /utf-8 /Fo:`"$obj`" /Fe:`"$stage`" `"$cpp`" ws2_32.lib shell32.lib"
cmd.exe /c $cmd
if($LASTEXITCODE -ne 0){throw 'Yichuang.Haidass build failed'}
Move-Item -LiteralPath $stage -Destination $dest -Force
if(Test-Path -LiteralPath $obj){Remove-Item -LiteralPath $obj -Force -ErrorAction SilentlyContinue}
Get-Item -LiteralPath $dest | Select-Object FullName,Length
