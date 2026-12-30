$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$bin=Join-Path $root '.tools/DownloadTests.exe'
New-Item -ItemType Directory -Force (Split-Path $bin -Parent) | Out-Null
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 "/out:$bin" /r:System.Net.Http.dll "$root\src\ModelDownload.cs" "$root\tests\DownloadTests.cs"
if($LASTEXITCODE){throw 'Download tests failed to compile'}
& $bin
if($LASTEXITCODE){throw 'Download tests failed'}
