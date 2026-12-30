$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
./build.ps1
./build.ps1 -Testing
if(!$env:NODE_PATH){$env:NODE_PATH=Join-Path (Split-Path (Split-Path (Get-Command node).Source)) node_modules}
$hostName='app.yichuang.translate'
$nativeJson=Join-Path $env:LOCALAPPDATA 'Yichuang\native.json'
$nativeBackup=$null
$regBackup=@{}
if(Test-Path -LiteralPath $nativeJson){$nativeBackup=[IO.File]::ReadAllBytes($nativeJson)}
foreach($vendor in 'Google\Chrome','Microsoft\Edge'){
    $key="HKCU:\SOFTWARE\$vendor\NativeMessagingHosts\$hostName"
    if(Test-Path -LiteralPath $key){$regBackup[$key]=(Get-ItemProperty -LiteralPath $key).'(default)'}
    else{$regBackup[$key]=$null}
}
$service=$null
try{
    $reg=Start-Process -FilePath "$pwd/.tools/Yichuang.Tests.exe" -ArgumentList '--register-browser' -WorkingDirectory "$pwd/.tools" -WindowStyle Hidden -PassThru -Wait
    if($reg.ExitCode -ne 0){throw 'Failed to register test native host'}
    if(!(Get-Process -Name flm -ErrorAction SilentlyContinue)){
        $service=Start-Process -FilePath (Get-Command flm).Source -ArgumentList 'serve hy-mt3-flash:1.8b --host 127.0.0.1 --port 52625' -WindowStyle Hidden -PassThru
        for($i=0;$i -lt 45;$i++){
            try{if((Invoke-RestMethod http://127.0.0.1:52625/health -TimeoutSec 1).status -eq 'ok'){break}}catch{Start-Sleep -Milliseconds 500}
        }
    }
    $process=Start-Process -FilePath "$pwd/.tools/Yichuang.Tests.exe" -ArgumentList '--test-host' -WorkingDirectory "$pwd/.tools" -PassThru -WindowStyle Hidden
    try{
        node tests/native.cjs
        if($LASTEXITCODE){throw 'Native test failed'}
    }finally{if(!$process.HasExited){$process.Kill()}}
}finally{
    if($service -and !$service.HasExited){$service.Kill()}
    if($nativeBackup -ne $null){
        New-Item -ItemType Directory -Force (Split-Path $nativeJson -Parent) | Out-Null
        [IO.File]::WriteAllBytes($nativeJson,$nativeBackup)
    }elseif(Test-Path -LiteralPath $nativeJson){Remove-Item -LiteralPath $nativeJson -Force -ErrorAction SilentlyContinue}
    foreach($key in $regBackup.Keys){
        $val=$regBackup[$key]
        if($val -ne $null){
            if(!(Test-Path -LiteralPath $key)){New-Item -Path $key -Force | Out-Null}
            Set-ItemProperty -LiteralPath $key -Name '(default)' -Value $val
        }elseif(Test-Path -LiteralPath $key){Remove-Item -Path $key -Force -ErrorAction SilentlyContinue}
    }
}
