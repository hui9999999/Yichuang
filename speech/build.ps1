param([string]$OutputFolder,[switch]$Testing)
$voiceFlags=@();if($Testing){$voiceFlags+="/define:TESTING"}
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$voiceSrc=Join-Path $repo 'lib\voice'
$voiceDest=Join-Path $OutputFolder 'voice'
New-Item -ItemType Directory -Force $voiceDest | Out-Null
$fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$verifiedSpeech=0
$expected=@{'SOURCES.txt'=$true;'MOSS-TTS-LICENSE.txt'=$true;'Supertonic-MIT.txt'=$true;'Supertonic-OpenRAIL-M.txt'=$true;'Yichuang.Speech.exe'=$true}
foreach($line in Get-Content (Join-Path $voiceSrc 'SOURCES.txt')){
    if($line -match '^([0-9a-f]{64})  ([a-zA-Z0-9_.-]+)$'){
        $verifiedSpeech++
        $hash=$Matches[1];$file=$Matches[2];$path=Join-Path $voiceSrc $file
        $expected[$file]=$true
        if((Get-FileHash -LiteralPath $path).Hash -ne $hash){throw "Invalid speech asset: $file"}
        $out=Join-Path $voiceDest $file
        if(!(Test-Path -LiteralPath $out) -or (Get-FileHash -LiteralPath $out).Hash -ne $hash){Copy-Item -LiteralPath $path -Destination $out -Force}
    }
}
if($verifiedSpeech -ne 17){throw 'Incomplete speech component manifest'}
Copy-Item (Join-Path $voiceSrc 'SOURCES.txt') $voiceDest -Force
Copy-Item (Join-Path $voiceSrc 'MOSS-TTS-LICENSE.txt'),(Join-Path $voiceSrc 'Supertonic-MIT.txt'),(Join-Path $voiceSrc 'Supertonic-OpenRAIL-M.txt') $voiceDest -Force
foreach($stale in Get-ChildItem -LiteralPath $voiceDest -File){
    if(!$expected.ContainsKey($stale.Name)){Remove-Item -LiteralPath $stale.FullName -Force}
}
& "$fx/csc.exe" /nologo @voiceFlags /platform:x64 /optimize+ /target:exe /codepage:65001 "/out:$voiceDest/Yichuang.Speech.exe" "/r:$fx/netstandard.dll" "/r:$voiceSrc\NAudio.Core.dll" "/r:$voiceSrc\NAudio.Wasapi.dll" "/r:$voiceSrc\sherpa-onnx.dll" (Join-Path $repo 'speech\SpeechWorker.cs') (Join-Path $repo 'speech\MicrophoneInput.cs') (Join-Path $repo 'speech\NoiseFilter.cs') (Join-Path $repo 'speech\EnglishReview.cs') (Join-Path $repo 'src\ReviewPolicy.cs')
if($LASTEXITCODE){throw 'Voice worker build failed'}
