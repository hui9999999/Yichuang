# Run from the workspace after ./build.ps1 -Testing. System.Speech writes a
# synthetic test fixture to disk, never to the speakers or microphone.
$ErrorActionPreference='Stop'
$dir=(New-Item -ItemType Directory -Force .tools/word-qa).FullName
Add-Type -AssemblyName System.Speech
$s=New-Object System.Speech.Synthesis.SpeechSynthesizer
$fixture=Join-Path $dir 'words.wav'
try{
    $s.SelectVoice('Microsoft Zira Desktop')
    $format=New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(16000,[System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen,[System.Speech.AudioFormat.AudioChannel]::Mono)
    $pcm=New-Object System.IO.MemoryStream
    foreach($word in 'Word','What','World','Work','Would','Microsoft Word','Open Word','What time is it','Yes','No'){
        $temp=New-Object System.IO.MemoryStream
        $s.SetOutputToAudioStream($temp,$format);$s.Speak($word);$s.SetOutputToNull()
        $silence=New-Object byte[] 16000
        $pcm.Write($silence,0,$silence.Length)
        $audio=$temp.ToArray();$pcm.Write($audio,0,$audio.Length);$temp.Dispose()
        $pcm.Write($silence,0,$silence.Length)
    }
    $writer=New-Object System.IO.BinaryWriter([IO.File]::Create($fixture))
    try{
        $writer.Write([Text.Encoding]::ASCII.GetBytes('RIFF'));$writer.Write([int]($pcm.Length+36))
        $writer.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt '));$writer.Write([int]16)
        $writer.Write([int16]1);$writer.Write([int16]1);$writer.Write([int]16000);$writer.Write([int]32000)
        $writer.Write([int16]2);$writer.Write([int16]16);$writer.Write([Text.Encoding]::ASCII.GetBytes('data'))
        $writer.Write([int]$pcm.Length);$writer.Write($pcm.ToArray())
    }finally{$writer.Dispose();$pcm.Dispose()}
}finally{$s.Dispose()}
$args2=@('--word-test',('"'+(Resolve-Path dist/models).Path+'"'),('"'+$fixture+'"'))
$p=Start-Process -FilePath "$pwd/.tools/Yichuang.Tests.exe" -ArgumentList $args2 -WorkingDirectory $dir -WindowStyle Hidden -Wait -PassThru
Get-Content "$dir/word-test.txt" -Encoding utf8
if($p.ExitCode){throw 'word-test failed'}
