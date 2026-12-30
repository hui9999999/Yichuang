$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
./build.ps1
./build.ps1 -Testing

Write-Host '=== Extension syntax & MV3 scheduler unit checks ==='
@'
const fs=require('fs');
for(const f of fs.readdirSync('extension').filter(x=>x.endsWith('.js'))){
  new Function(fs.readFileSync('extension/'+f,'utf8'));
}
console.log('JS syntax OK');
'@ | node
if($LASTEXITCODE){throw 'Extension syntax check failed'}

@'
const vm=require('vm'),fs=require('fs');
let src=fs.readFileSync('tests/web-performance.cjs','utf8');
src=src.slice(0,src.indexOf('async function test()'))+'\nmessages().catch(e=>{console.error(e);process.exit(1);});';
src=src.replace(/^const \{chromium\}.*$/m,'');
vm.runInNewContext(src,{require,console,process,crypto,setTimeout,clearTimeout,setImmediate,URL,Buffer});
'@ | node
if($LASTEXITCODE){throw 'Extension message scheduler test failed'}

Write-Host '=== Model & engine contract tests ==='
node ./tests/models.cjs
if($LASTEXITCODE){throw 'Model tests failed'}

Write-Host '=== Downloader tests ==='
./tests/downloads.ps1

Write-Host '=== Desktop headless tests ==='
$tools=Join-Path $PSScriptRoot '.tools'
$exe=Join-Path $tools 'Yichuang.Tests.exe'
foreach($arg in @('--tray-test','--design-test','--idle-test','--preview','--miner-ui')){
    $t=Start-Process -FilePath $exe -ArgumentList $arg -WorkingDirectory $tools -WindowStyle Hidden -PassThru -Wait
    if($arg -eq '--tray-test' -and (Test-Path (Join-Path $tools 'tray-test.txt'))){Get-Content (Join-Path $tools 'tray-test.txt') -Encoding utf8}
    if($arg -eq '--design-test' -and (Test-Path (Join-Path $tools 'design-test.txt'))){Get-Content (Join-Path $tools 'design-test.txt') -Encoding utf8}
    if($arg -eq '--idle-test' -and (Test-Path (Join-Path $tools 'idle-test.txt'))){Get-Content (Join-Path $tools 'idle-test.txt') -Encoding utf8}
    if($t.ExitCode -ne 0){throw "Failed $arg (exit $($t.ExitCode))"}
}
Write-Host '=== All offline checks passed ==='
