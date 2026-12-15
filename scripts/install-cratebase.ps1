param(
    [ValidateSet('Interactive','Desktop','Android','Both')][string]$Mode='Interactive',
    [string]$Destination=(Join-Path $env:LOCALAPPDATA 'Programs\Cratebase'),
    [string]$DeviceSerial,[switch]$NoLaunch,[switch]$NoShortcuts,[switch]$ValidateOnly
)
$ErrorActionPreference='Stop';$ProgressPreference='SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
$source=Split-Path $PSScriptRoot -Parent
$bootstrap=Join-Path $env:LOCALAPPDATA 'Cratebase\bootstrap'
function Checked([string]$Program,[string[]]$Arguments){& $Program @Arguments;if($LASTEXITCODE -ne 0){throw "$Program fehlgeschlagen (Exitcode $LASTEXITCODE)."}}
function Validate-Payload([string]$Payload){
    $manifest=Join-Path $Payload 'manifest.json'
    if(-not(Test-Path -LiteralPath $manifest)){throw 'Paketmanifest fehlt. Das vollstaendige Installationspaket entpacken.'}
    $data=Get-Content -LiteralPath $manifest -Raw|ConvertFrom-Json
    if($data.build -notmatch '^\d{8}-\d{6}$' -or -not $data.files.Count){throw 'Ungueltiges Paketmanifest.'}
    foreach($item in $data.files){
        $file=[IO.Path]::GetFullPath((Join-Path $Payload $item.path))
        if(-not $file.StartsWith([IO.Path]::GetFullPath($Payload).TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Ungueltiger Paketpfad.'}
        if(-not(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $item.sha256){throw "Paketdatei fehlt oder ist beschaedigt: $($item.path)"}
    };return $data
}
function Ensure-Adb {
    $adb=Join-Path $bootstrap 'android\platform-tools\adb.exe';if(Test-Path -LiteralPath $adb){return $adb}
    Write-Host 'Lade offizielle Android Platform Tools ...'
    [xml]$repository=(Invoke-WebRequest -UseBasicParsing 'https://dl.google.com/android/repository/repository2-1.xml').Content
    $archive=$repository.SelectSingleNode("//*[local-name()='remotePackage' and @path='platform-tools']/*[local-name()='archives']/*[local-name()='archive'][*[local-name()='host-os']='windows']/*[local-name()='complete']")
    if(-not $archive){throw 'Android-Windows-Download nicht gefunden.'}
    $relative=$archive.SelectSingleNode("*[local-name()='url']").InnerText;$checksum=$archive.SelectSingleNode("*[local-name()='checksum']").InnerText
    if($relative -notmatch '^platform-tools[^/\\]+\.zip$' -or $checksum -notmatch '^[0-9a-fA-F]{40}$'){throw 'Ungueltige Android-Downloadmetadaten.'}
    $directory=Join-Path $bootstrap 'android';New-Item -ItemType Directory -Force $directory|Out-Null
    $zip=Join-Path $directory 'platform-tools.zip';Invoke-WebRequest -UseBasicParsing ('https://dl.google.com/android/repository/'+$relative) -OutFile $zip
    if((Get-FileHash -LiteralPath $zip -Algorithm SHA1).Hash -ne $checksum){throw 'Android-Download beschaedigt.'}
    Expand-Archive -LiteralPath $zip -DestinationPath $directory -Force
    if(-not(Test-Path -LiteralPath $adb)){throw 'ADB fehlt nach dem Entpacken.'};return $adb
}
try{
    if(-not[Environment]::Is64BitOperatingSystem){throw 'Windows x64 wird benoetigt.'}
    $payload=Join-Path $source 'payload'
    if($ValidateOnly){$data=Validate-Payload $payload;Write-Output ('Paket geprueft: '+$data.build+' / '+$data.files.Count+' Dateien');exit 0}
    if($Mode -eq 'Interactive'){
        Write-Host '1 Desktop-App';Write-Host '2 Android-App per USB (ADB)';Write-Host '3 Desktop und Android'
        switch(Read-Host 'Auswahl [1]'){'2'{$Mode='Android'}'3'{$Mode='Both'}'1'{$Mode='Desktop'}''{$Mode='Desktop'}default{throw 'Bitte 1, 2 oder 3 waehlen.'}}
    }
    $data=$null;if(Test-Path -LiteralPath $payload){$data=Validate-Payload $payload}
    if($Mode -in @('Desktop','Both')){
        $app=Join-Path $payload 'desktop'
        if(-not $data){
            $global:LASTEXITCODE=0
            & (Join-Path $PSScriptRoot 'bootstrap-windows.ps1') -Target desktop -SetupOnly
            if($LASTEXITCODE -ne 0){throw 'Desktop-Einrichtung fehlgeschlagen.'}
            $identity=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($source)).Replace('/','_').Replace('+','-').TrimEnd('=')
            $app=Join-Path $bootstrap ('apps\'+$identity+'\desktop');$build=Get-Date -Format 'yyyyMMdd-HHmmss'
        }else{
            $global:LASTEXITCODE=0
            & (Join-Path $PSScriptRoot 'bootstrap-windows.ps1') -Target desktop -PrerequisitesOnly
            if($LASTEXITCODE -ne 0){throw 'Laufzeit-Einrichtung fehlgeschlagen.'};$build=$data.build
        }
        if(-not(Test-Path -LiteralPath (Join-Path $app 'Cratebase.App.Desktop.exe'))){throw 'Desktop-Programm fehlt.'}
        $Destination=[IO.Path]::GetFullPath($Destination)
        if($Destination.TrimEnd('\') -eq [IO.Path]::GetPathRoot($Destination).TrimEnd('\')){throw 'Kein Laufwerks-Hauptverzeichnis als Ziel waehlen.'}
        if(Test-Path -LiteralPath $Destination){if(-not(Test-Path -LiteralPath (Join-Path $Destination 'cratebase-install.json')) -and @(Get-ChildItem -LiteralPath $Destination -Force).Count -gt 0){throw 'Zielordner ist nicht leer und keine Cratebase-Installation.'}}
        New-Item -ItemType Directory -Force (Join-Path $Destination 'versions')|Out-Null
        $version=Join-Path $Destination ('versions\'+$build+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8));New-Item -ItemType Directory $version|Out-Null
        Get-ChildItem -LiteralPath $app|ForEach-Object{Copy-Item -LiteralPath $_.FullName -Destination $version -Recurse -Force}
        $installed=Join-Path $version 'Cratebase.App.Desktop.exe'
        # Verify the bundled apphost/runtime and Web server before updating shortcuts.
        $check=Join-Path ([IO.Path]::GetTempPath()) ('cratebase-installer-startup-'+[Guid]::NewGuid().ToString('N')+'.json')
        try{
            $process=Start-Process -FilePath $installed -ArgumentList @('--server-startup-check',('"'+$check+'"')) -WindowStyle Hidden -PassThru
            if(-not $process.WaitForExit(60000)){Stop-Process -Id $process.Id;throw 'Desktop-Selbsttest hat das Zeitlimit erreicht.'}
            if(-not(Test-Path -LiteralPath $check)){throw 'Desktop-Selbsttest konnte nicht starten. Laufzeiten oder Programmdateien pruefen.'}
            $checked=Get-Content -LiteralPath $check -Raw|ConvertFrom-Json
            if(-not $checked.success -or $checked.status -ne 200){throw 'Desktop-/Web-Selbsttest fehlgeschlagen.'}
            Write-Host 'Desktop und Web-Server erfolgreich geprueft (HTTP 200).'
        }finally{if(Test-Path -LiteralPath $check){Remove-Item -LiteralPath $check}}
        Set-Content -LiteralPath (Join-Path $Destination 'start.bat') -Encoding ascii -Value ('@echo off'+"`r`n"+'start "Cratebase" "%~dp0versions\'+(Split-Path $version -Leaf)+'\Cratebase.App.Desktop.exe"')
        @{build=$build;executable=$installed;installedUtc=[DateTime]::UtcNow.ToString('o')}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $Destination 'cratebase-install.json') -Encoding UTF8
        if(-not $NoShortcuts){$shell=New-Object -ComObject WScript.Shell
        foreach($location in @([Environment]::GetFolderPath('Desktop'),(Join-Path ([Environment]::GetFolderPath('Programs')) 'Cratebase'))){New-Item -ItemType Directory -Force $location|Out-Null;$shortcut=$shell.CreateShortcut((Join-Path $location 'Cratebase.lnk'));$shortcut.TargetPath=$installed;$shortcut.WorkingDirectory=$version;$shortcut.IconLocation=$installed;$shortcut.Save()}
        }
        Write-Host "Desktop installiert: $Destination";if(-not $NoLaunch){Start-Process -FilePath $installed -WindowStyle Hidden}
    }
    if($Mode -in @('Android','Both')){
        $apk=Join-Path $payload 'android\Cratebase.apk'
        if(-not(Test-Path -LiteralPath $apk)){$apk=Join-Path $source 'android\app\build\outputs\apk\debug\app-debug.apk'}
        if(-not(Test-Path -LiteralPath $apk)){throw 'APK fehlt. Vollstaendiges Installationspaket verwenden; Endnutzer brauchen kein Android SDK.'}
        $adb=Ensure-Adb;Write-Host 'Handy per USB anschliessen, entsperren und USB-Debugging sowie USB-Installation erlauben.';Checked $adb @('start-server')
        $devices=@((& $adb devices)|Where-Object{$_ -match '^\S+\s+device$'}|ForEach-Object{($_ -split '\s+')[0]})
        if(-not $devices.Count){throw 'Kein freigegebenes Android-Geraet. USB-Abfrage bestaetigen; ggf. Hersteller-USB-Treiber installieren.'}
        if(-not $DeviceSerial){if($devices.Count -eq 1){$DeviceSerial=$devices[0]}else{for($i=0;$i -lt $devices.Count;$i++){Write-Host "$($i+1): $($devices[$i])"};$choice=0;if(-not[int]::TryParse((Read-Host 'Geraetenummer'),[ref]$choice) -or $choice -lt 1 -or $choice -gt $devices.Count){throw 'Ungueltige Geraeteauswahl.'};$DeviceSerial=$devices[$choice-1]}}
        if($DeviceSerial -notin $devices){throw 'Gewaehltes Geraet nicht freigegeben.'};Checked $adb @('-s',$DeviceSerial,'install','-r',$apk)
        Write-Host 'Android installiert. Bestehende Daten bleiben bei kompatibler Signatur erhalten.'
    };Write-Host 'Installation abgeschlossen.'
}catch{Write-Host ('Installation fehlgeschlagen: '+$_.Exception.Message) -ForegroundColor Red;exit 1}
