param([string]$OutputFolder)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$embeddedSrc=Join-Path $repo 'lib\embedded'
$dest=Join-Path $OutputFolder 'runtime'
foreach($backend in 'cpu','vulkan'){
    $dir=Join-Path $dest $backend;New-Item -ItemType Directory -Force $dir|Out-Null
    $count=0
    $expected=@{}
    foreach($line in Get-Content (Join-Path $embeddedSrc 'SOURCES.txt')){
        if($line -match "^([0-9a-f]{64})  $backend/([a-zA-Z0-9_.-]+)$"){
            $hash=$Matches[1];$name=$Matches[2];$source=Join-Path $embeddedSrc "runtime\$backend\$name"
            $expected[$name]=$true
            if((Get-FileHash -LiteralPath $source).Hash -ne $hash){throw "Invalid runtime file: $name"}
            $file=Join-Path $dir $name
            if(!(Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file).Hash -ne $hash){Copy-Item -LiteralPath $source -Destination $file -Force}
            $count++
        }
    }
    if($count -ne $(if($backend -eq 'cpu'){23}else{24})){throw "Unexpected $backend runtime file count: $count"}
    foreach($stale in Get-ChildItem -LiteralPath $dir -File){
        if(!$expected.ContainsKey($stale.Name)){Remove-Item -LiteralPath $stale.FullName -Force}
    }
}
Copy-Item (Join-Path $embeddedSrc '*.txt') -Destination $dest -Force
