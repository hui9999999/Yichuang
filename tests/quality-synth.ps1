# Windows PowerShell, offline System.Speech only. Never route audio to a device.
param([Parameter(Mandatory=$true)][string]$Directory)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Speech
$s=New-Object System.Speech.Synthesis.SpeechSynthesizer
try {
    $format=New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(16000,[System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen,[System.Speech.AudioFormat.AudioChannel]::Mono)
    $parts=Get-Content -LiteralPath (Join-Path $Directory 'parts.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $i=0
    foreach($part in $parts){
        $s.SelectVoice($part.voice);$s.Rate=$part.rate
        $s.SetOutputToWaveFile((Join-Path $Directory ("part-{0}.wav" -f $i)), $format)
        $s.Speak($part.text);$s.SetOutputToNull();$i++
    }
}finally{$s.Dispose()}
