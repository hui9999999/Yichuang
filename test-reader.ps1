$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
./build.ps1
./build.ps1 -Testing
$root=$PWD.Path
if(!$env:NODE_PATH){$env:NODE_PATH=Join-Path (Split-Path (Split-Path (Get-Command node).Source)) node_modules}
$service=$null
if(!(Get-Process -Name flm -ErrorAction SilentlyContinue)){
    $service=Start-Process -FilePath (Get-Command flm).Source -ArgumentList 'serve hy-mt3-flash:1.8b --host 127.0.0.1 --port 52625' -WindowStyle Hidden -PassThru
    for($i=0;$i -lt 35;$i++){
        try{if((Invoke-RestMethod http://127.0.0.1:52625/health -TimeoutSec 1).status -eq 'ok'){break}}catch{Start-Sleep -Milliseconds 500}
    }
}
$hostProcess=Start-Process -FilePath "$root/.tools/Yichuang.Tests.exe" -ArgumentList '--test-host' -WorkingDirectory "$root/.tools" -PassThru -WindowStyle Hidden
try {
    node ./tests/reader.cjs
    if($LASTEXITCODE){throw 'Reader tests failed'}
}finally{if(!$hostProcess.HasExited){$hostProcess.Kill()};if($service -and !$service.HasExited){$service.Kill()}}
node ./tests/input.cjs
if($LASTEXITCODE){throw 'Input translation failed'}
node ./tests/web-recovery.cjs
if($LASTEXITCODE){throw 'Web recovery tests failed'}
node ./tests/bubble.cjs
if($LASTEXITCODE){throw 'Bubble and popup tests failed'}

node ./tests/web-ui.cjs
if($LASTEXITCODE){throw 'Web UI tests failed'}

node ./tests/web-performance.cjs
if($LASTEXITCODE){throw 'Web scheduler tests failed'}
