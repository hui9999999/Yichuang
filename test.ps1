$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Path .tools -Force | Out-Null
./build.ps1
./build.ps1 -Testing
node ./tests/models.cjs
if($LASTEXITCODE){throw 'Model tests failed'}
$service=$null
try{
    if(!(Get-Process -Name flm -ErrorAction SilentlyContinue)){
        $service=Start-Process -FilePath (Get-Command flm).Source -ArgumentList 'serve hy-mt3-flash:1.8b --host 127.0.0.1 --port 52625' -WindowStyle Hidden -PassThru
        for($i=0;$i -lt 35;$i++){
            try{if((Invoke-RestMethod http://127.0.0.1:52625/health -TimeoutSec 1).status -eq 'ok'){break}}catch{Start-Sleep -Milliseconds 500}
        }
    }
    foreach($arg in @('--idle-test','--preview','--tray-test','--design-test','--test','--selection-test','--smoke')){
        $t=Start-Process -FilePath "$pwd/.tools/Yichuang.Tests.exe" -ArgumentList $arg -WorkingDirectory "$pwd/.tools" -WindowStyle Hidden -PassThru -Wait
        if($arg -eq '--idle-test'){Get-Content .tools/idle-test.txt -Encoding utf8}
        if($arg -eq '--tray-test'){Get-Content .tools/tray-test.txt -Encoding utf8}
        if($arg -eq '--design-test'){Get-Content .tools/design-test.txt -Encoding utf8}
        if($arg -eq '--test'){Get-Content .tools/test-result.txt}
        if($arg -eq '--selection-test'){Get-Content .tools/selection-test.txt -Encoding utf8}
        if($arg -eq '--smoke'){Get-Content .tools/desktop-test.txt}
        if($t.ExitCode -ne 0){throw "Failed $arg"}
    }
}finally{if($service -and !$service.HasExited){$service.Kill()}}
