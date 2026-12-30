# Run after ./build.ps1 -Testing with a short speech WAV (English, or zh*.wav for Chinese).
param([Parameter(Mandatory=$true)][string]$Sample,[string]$Models='dist/models')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$media=(Resolve-Path -LiteralPath $Sample).Path
$folder=(Resolve-Path -LiteralPath $Models).Path
$qa=(New-Item -ItemType Directory -Force (Join-Path $root '.tools/live-qa')).FullName
$program=Join-Path $root '.tools/Yichuang.Tests.exe'
$job=Start-Process -FilePath $program -ArgumentList '--live-test',('"'+$folder+'"'),('"'+$media+'"') -WorkingDirectory $qa -WindowStyle Hidden -PassThru -Wait
Get-Content (Join-Path $qa 'live-test.txt') -Encoding utf8
if($job.ExitCode){throw 'Live caption regression failed'}
