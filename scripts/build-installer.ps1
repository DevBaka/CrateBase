param([string]$ApkPath=(Join-Path $PSScriptRoot '..\android\app\build\outputs\apk\debug\app-debug.apk'),[string]$OutputDirectory=(Join-Path $PSScriptRoot '..\dist'),[switch]$DesktopOnly,[ValidateSet('stable','main')][string]$Channel='stable',[string]$CommitSha='')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$build=Get-Date -Format 'yyyyMMdd-HHmmss'
$package=Join-Path $OutputDirectory ('Cratebase-Windows-'+$build)
if(-not $DesktopOnly -and -not(Test-Path -LiteralPath $ApkPath -PathType Leaf)){throw 'Zuerst Android-APK bauen oder -ApkPath angeben. Endnutzer erhalten die fertige APK.'}
New-Item -ItemType Directory -Force (Join-Path $package 'payload\desktop'),(Join-Path $package 'payload\android'),(Join-Path $package 'scripts')|Out-Null
& dotnet publish (Join-Path $repo 'src\Cratebase.App.Desktop\Cratebase.App.Desktop.csproj') -c Release -r win-x64 --self-contained true -p:DebugSymbols=false -p:DebugType=None -o (Join-Path $package 'payload\desktop')
if($LASTEXITCODE -ne 0){throw 'Desktop-Publish fehlgeschlagen.'}
if(-not $CommitSha -and (Get-Command git -ErrorAction SilentlyContinue)){$CommitSha=(& git -C $repo rev-parse HEAD).Trim()}
if($CommitSha -and $CommitSha -notmatch '^[0-9a-f]{40}$'){throw 'Ungueltiger Commit-SHA.'}
$dirty=$false;if(Get-Command git -ErrorAction SilentlyContinue){$dirty= [bool](& git -C $repo status --porcelain)}
@{build=$build;repository='DevBaka/CrateBase';commit=$CommitSha;channel=$Channel;dirty=$dirty}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $package 'payload\desktop\cratebase-build.json') -Encoding UTF8
if(-not $DesktopOnly){Copy-Item -LiteralPath $ApkPath -Destination (Join-Path $package 'payload\android\Cratebase.apk')}
Copy-Item -LiteralPath (Join-Path $repo 'installer.bat') -Destination $package
$streamDeck=Join-Path $repo 'dist\com.cratebase.player.streamDeckPlugin'
if(Test-Path -LiteralPath $streamDeck){Copy-Item -LiteralPath $streamDeck -Destination (Join-Path $package 'Cratebase.streamDeckPlugin')}
foreach($script in @('install-cratebase.ps1','bootstrap-windows.ps1','setup_windows.py')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $script) -Destination (Join-Path $package 'scripts')}
$payload=[IO.Path]::GetFullPath((Join-Path $package 'payload'))
$files=@(Get-ChildItem -LiteralPath $payload -File -Recurse|ForEach-Object{@{path=$_.FullName.Substring($payload.Length+1).Replace('\','/');sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash}})
@{build=$build;files=$files}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $payload 'manifest.json') -Encoding UTF8
Copy-Item -LiteralPath (Join-Path $repo 'docs\Installation.md') -Destination (Join-Path $package 'Installation.txt')
$zip=$package+'.zip'
# Put installer.bat at the archive root rather than wrapping the package again.
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($package,$zip,[IO.Compression.CompressionLevel]::Fastest,$false)
Write-Output "Installationspaket: $zip"
