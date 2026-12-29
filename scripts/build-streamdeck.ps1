param([string]$NodeDirectory,[string]$OutputDirectory=(Join-Path $PSScriptRoot '..\dist'))
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
if(-not $NodeDirectory){$node=Get-Command node -ErrorAction SilentlyContinue;if($node -and (Test-Path (Join-Path (Split-Path $node.Source) 'npm.cmd'))){$NodeDirectory=Split-Path $node.Source}else{$NodeDirectory=(Get-ChildItem (Join-Path $repo 'artifacts\streamdeck-tools') -Directory -Filter 'node-v24*' -ErrorAction SilentlyContinue|Select-Object -First 1).FullName}}
if(-not $NodeDirectory -or -not(Test-Path (Join-Path $NodeDirectory 'node.exe'))){throw 'Node.js 24 wird nur zum Bauen benoetigt. -NodeDirectory angeben; Endnutzer verwenden die Node-Laufzeit von Stream Deck.'}
$nodeExe=Join-Path $NodeDirectory 'node.exe'
$previousPath=$env:PATH;$env:PATH=$NodeDirectory+';'+$env:PATH
try{
    Push-Location (Join-Path $repo 'streamdeck')
    try{
        & (Join-Path $NodeDirectory 'npm.cmd') ci --ignore-scripts
        if($LASTEXITCODE -ne 0){throw 'Stream-Deck-Buildwerkzeuge fehlen.'}
        & python (Join-Path $repo 'scripts\streamdeck-assets.py') (Join-Path (Get-Location) 'com.cratebase.player.sdPlugin\imgs')
        if($LASTEXITCODE -ne 0){throw 'Plugin-Icons konnten nicht erstellt werden.'}
        & $nodeExe --test 'tests/controller.test.mjs'
        if($LASTEXITCODE -ne 0){throw 'Stream-Deck-Tests fehlgeschlagen.'}
        $cli=Join-Path (Get-Location) 'node_modules\.bin\streamdeck.cmd'
        & $cli validate 'com.cratebase.player.sdPlugin'
        if($LASTEXITCODE -ne 0){throw 'Stream-Deck-Manifest ungueltig.'}
        New-Item -ItemType Directory -Force $OutputDirectory|Out-Null
        & $cli pack 'com.cratebase.player.sdPlugin' --output $OutputDirectory --force
        if($LASTEXITCODE -ne 0){throw 'Stream-Deck-Paket konnte nicht gebaut werden.'}
    }finally{Pop-Location}
}finally{$env:PATH=$previousPath}
