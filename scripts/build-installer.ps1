param([string]$ApkPath=(Join-Path $PSScriptRoot '..\android\app\build\outputs\apk\debug\app-debug.apk'),[string]$OutputDirectory=(Join-Path $PSScriptRoot '..\dist'))
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$build=Get-Date -Format 'yyyyMMdd-HHmmss'
$package=Join-Path $OutputDirectory ('Cratebase-Windows-'+$build)
if(-not(Test-Path -LiteralPath $ApkPath -PathType Leaf)){throw 'Zuerst Android-APK bauen oder -ApkPath angeben. Endnutzer erhalten die fertige APK.'}
New-Item -ItemType Directory -Force (Join-Path $package 'payload\desktop'),(Join-Path $package 'payload\android'),(Join-Path $package 'scripts')|Out-Null
& dotnet publish (Join-Path $repo 'src\Cratebase.App.Desktop\Cratebase.App.Desktop.csproj') -c Release -r win-x64 --self-contained true -p:DebugSymbols=false -p:DebugType=None -o (Join-Path $package 'payload\desktop')
if($LASTEXITCODE -ne 0){throw 'Desktop-Publish fehlgeschlagen.'}
@{build=$build;repository='DevBaka/CrateBase'}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $package 'payload\desktop\cratebase-build.json') -Encoding UTF8
Copy-Item -LiteralPath $ApkPath -Destination (Join-Path $package 'payload\android\Cratebase.apk')
Copy-Item -LiteralPath (Join-Path $repo 'installer.bat') -Destination $package
foreach($script in @('install-cratebase.ps1','bootstrap-windows.ps1','setup_windows.py')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $script) -Destination (Join-Path $package 'scripts')}
$payload=[IO.Path]::GetFullPath((Join-Path $package 'payload'))
$files=@(Get-ChildItem -LiteralPath $payload -File -Recurse|ForEach-Object{@{path=$_.FullName.Substring($payload.Length+1).Replace('\','/');sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash}})
@{build=$build;files=$files}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $payload 'manifest.json') -Encoding UTF8
Copy-Item -LiteralPath (Join-Path $repo 'docs\Installation.md') -Destination (Join-Path $package 'Installation.txt')
$zip=$package+'.zip';Compress-Archive -LiteralPath $package -DestinationPath $zip -CompressionLevel Fastest
Write-Output "Installationspaket: $zip"
