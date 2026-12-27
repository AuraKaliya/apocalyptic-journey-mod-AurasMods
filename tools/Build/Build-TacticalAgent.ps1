[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").ProviderPath
$source=Join-Path $root 'src/Agent'
$folder=[IO.Directory]::CreateDirectory((Join-Path $root 'build/Agent/pi')).FullName
$prior=@{}
Push-Location -LiteralPath $folder
try {
    foreach($var in 'TEMP','TMP','npm_config_cache'){
        $prior[$var]=[Environment]::GetEnvironmentVariable($var,'Process')
        $cache=if($var -eq 'npm_config_cache'){'build/.npm'}else{'build/.tmp'}
        [Environment]::SetEnvironmentVariable($var,[IO.Directory]::CreateDirectory((Join-Path $root $cache)).FullName,'Process')
    }
    $lock=(Get-FileHash -LiteralPath "$source/package-lock.json").Hash
    foreach($file in 'package.json','package-lock.json','build.mjs','worker.mjs','NOTICE.txt','node-license.txt','pi-license.txt'){
        Copy-Item -LiteralPath "$source/$file" -Destination $folder
    }
    $node=Join-Path $folder 'node_modules/node-win-x64/bin/node.exe'
    if(!(Test-Path -LiteralPath $node) -or !(Test-Path -LiteralPath 'installed.lock') -or (Get-Content -LiteralPath 'installed.lock' -Raw).Trim() -ne $lock){
        & npm.cmd ci --ignore-scripts --no-fund --no-audit
        if($LASTEXITCODE){throw 'Failed to restore locked Pi Agent dependencies'}
        Set-Content -LiteralPath 'installed.lock' -Value $lock
    }
    & $node build.mjs
    if($LASTEXITCODE){throw 'Failed to bundle Pi Agent'}
    & $node --build-sea sea.json
    if($LASTEXITCODE){throw 'Failed to publish tactical agent'}
}finally{
    Pop-Location
    foreach($var in $prior.Keys){[Environment]::SetEnvironmentVariable($var,$prior[$var],'Process')}
}
