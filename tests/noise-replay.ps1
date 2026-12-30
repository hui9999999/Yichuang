# Local speech synthesis to WAV only. No recording or speaker output.
$ErrorActionPreference='Stop'
$dir=(New-Item -ItemType Directory -Force .tools/noise-qa).FullName
Add-Type -AssemblyName System.Speech
$s=New-Object System.Speech.Synthesis.SpeechSynthesizer
try{
    $format=New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(16000,[System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen,[System.Speech.AudioFormat.AudioChannel]::Mono)
    foreach($word in 'Yeah','Yes','No','Word','Open Word','嗯','好','对'){
        $s.SelectVoice($(if($word -match '[a-z]'){'Microsoft Zira Desktop'}else{'Microsoft Huihui Desktop'}))
        $s.SetOutputToWaveFile("$dir\$word.wav",$format);$s.Speak($word);$s.SetOutputToNull()
    }
}finally{$s.Dispose()}
$fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$fx/csc.exe" /nologo /platform:x64 /optimize+ /target:exe /codepage:65001 /out:.tools/voice/NoiseCheck.exe "/r:$fx/netstandard.dll" /r:lib/voice/NAudio.Core.dll "$pwd\tests\NoiseCheck.cs" "$pwd\speech\NoiseFilter.cs"
if($LASTEXITCODE){throw 'Noise test build failed'}
./.tools/voice/NoiseCheck.exe
if($LASTEXITCODE){throw 'Noise filter regression'}
python -X utf8 tests/noise-replay.py
if($LASTEXITCODE){throw 'Noise replay failed'}
