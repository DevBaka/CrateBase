param([Parameter(Mandatory=$true)][string]$Request)
$ErrorActionPreference='Stop'
$requestPath=[IO.Path]::GetFullPath($Request)
$work=Split-Path -Parent $requestPath
$state=$null;$mutex=$null;$ownsMutex=$false;$oldMoved=$false;$newMoved=$false;$newProcess=$null;$parentExited=$false
function State([string]$phase,[string]$message){
    $temporary=Join-Path $work 'status.tmp'
    @{phase=$phase;message=$message;utc=[DateTime]::UtcNow.ToString('o')}|ConvertTo-Json|Set-Content -LiteralPath $temporary -Encoding UTF8
    Move-Item -LiteralPath $temporary -Destination (Join-Path $work 'status.json') -Force
}
function No-Links([string]$path){
    $cursor=$path
    while($cursor){
        if((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Verknuepfte Updatepfade sind nicht erlaubt.'}
        $cursor=Split-Path -Parent $cursor
    }
}
function Rename-Retry([string]$from,[string]$to){
    $deadline=[DateTime]::UtcNow.AddSeconds(15)
    while($true){try{[IO.Directory]::Move($from,$to);return}catch{if([DateTime]::UtcNow -ge $deadline){throw};Start-Sleep -Milliseconds 250}}
}
function File-Hash([string]$path){
    $stream=[IO.File]::OpenRead($path);$sha=[Security.Cryptography.SHA256]::Create()
    try{return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')}finally{$stream.Dispose();$sha.Dispose()}
}
try{
    $state=Get-Content -LiteralPath $requestPath -Raw|ConvertFrom-Json
    $current=[IO.Path]::GetFullPath($state.Current).TrimEnd('\')
    $candidate=[IO.Path]::GetFullPath($state.Candidate).TrimEnd('\')
    $backup=[IO.Path]::GetFullPath($state.Backup).TrimEnd('\')
    $parent=Split-Path -Parent $current
    if(-not $parent -or $current -eq [IO.Path]::GetPathRoot($current).TrimEnd('\') -or
       (Split-Path -Parent $candidate) -ne $parent -or (Split-Path -Parent $backup) -ne $parent -or
       (Split-Path -Leaf $candidate) -notmatch '^\.cratebase-update-[a-f0-9]{32}$' -or
       (Split-Path -Leaf $backup) -ne (Split-Path -Leaf $candidate).Replace('.cratebase-update-','.cratebase-backup-') -or
       (Test-Path -LiteralPath $backup) -or $state.Build -notmatch '^\d{8}-\d{6}$'){throw 'Ungueltige Updateziele.'}
    No-Links $current;No-Links $candidate
    $exe='Cratebase.App.Desktop.exe'
    if(-not(Test-Path -LiteralPath (Join-Path $current $exe) -PathType Leaf)){throw 'Bisheriges Programm fehlt.'}
    $hash=[Security.Cryptography.SHA256]::Create()
    try{$lockName=[BitConverter]::ToString($hash.ComputeHash([Text.Encoding]::UTF8.GetBytes($current.ToUpperInvariant()))).Replace('-','')}finally{$hash.Dispose()}
    $mutex=New-Object Threading.Mutex($false,('Local\CratebaseUpdate-'+$lockName))
    try{$ownsMutex=$mutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$ownsMutex=$true}
    if(-not $ownsMutex){throw 'Ein anderes Cratebase-Update laeuft bereits.'}
    $directories=New-Object 'Collections.Generic.Queue[string]';$directories.Enqueue($candidate)
    while($directories.Count){
        foreach($entry in Get-ChildItem -LiteralPath $directories.Dequeue() -Force){
            if($entry.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Verknuepfte Update-Datei ist nicht erlaubt.'}
            if($entry.PSIsContainer){$directories.Enqueue($entry.FullName)}
        }
    }
    if(-not $state.Files.Count){throw 'Dateimanifest fehlt.'}
    foreach($file in $state.Files){
        if([IO.Path]::IsPathRooted($file.Path) -or $file.Path.Contains(':')){throw 'Ungueltiger Dateipfad.'}
        $target=[IO.Path]::GetFullPath((Join-Path $candidate $file.Path))
        if(-not $target.StartsWith($candidate+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Dateipfad ausserhalb des Updates.'}
        if($file.Sha256 -notmatch '^[a-fA-F0-9]{64}$' -or (File-Hash $target) -ne $file.Sha256){throw 'Vorbereitete Update-Datei ist beschaedigt.'}
    }
    $metadata=Get-Content -LiteralPath (Join-Path $candidate 'cratebase-build.json') -Raw|ConvertFrom-Json
    if($metadata.build -ne $state.Build){throw 'Vorbereitete Version stimmt nicht ueberein.'}
    $waiting=Get-Process -Id $state.ParentId -ErrorAction SilentlyContinue
    if(-not $waiting -or $waiting.StartTime.ToUniversalTime().Ticks.ToString() -ne $state.ParentStarted){throw 'Urspruengliche App laeuft nicht mehr.'}
    State 'waiting' 'Warte auf sauberes Beenden von Cratebase.'
    $deadline=[DateTime]::UtcNow.AddSeconds(120)
    while(-not $waiting.HasExited){
        if([DateTime]::UtcNow -ge $deadline){throw 'Cratebase wurde nicht beendet. Kein Update installiert; bitte laufende Auftraege abschliessen und erneut versuchen.'}
        Start-Sleep -Milliseconds 100;$waiting.Refresh()
    }
    $parentExited=$true
    if(-not(Test-Path -LiteralPath (Join-Path $work 'shutdown-authorized'))){throw 'Update wurde vor dem Neustart abgebrochen.'}
    # Portable configuration may have been saved during normal shutdown. Copy extra files
    # one last time, excluding the new package's verified program files.
    $programFiles=New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach($file in $state.Files){[void]$programFiles.Add($file.Path.Replace('/','\'))}
    $directories.Enqueue($current)
    while($directories.Count){
        foreach($entry in Get-ChildItem -LiteralPath $directories.Dequeue() -Force){
            if($entry.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Verknuepfte portable Datei kann nicht aktualisiert werden.'}
            if($entry.PSIsContainer){$directories.Enqueue($entry.FullName);continue}
            $relative=$entry.FullName.Substring($current.Length+1)
            if(-not $programFiles.Contains($relative)){
                $target=Join-Path $candidate $relative
                New-Item -ItemType Directory -Force (Split-Path -Parent $target)|Out-Null
                Copy-Item -LiteralPath $entry.FullName -Destination $target -Force
            }
        }
    }
    State 'installing' 'Programmdateien werden ausgetauscht.'
    Rename-Retry $current $backup;$oldMoved=$true
    Rename-Retry $candidate $current;$newMoved=$true
    State 'starting' 'Neue Version wird gestartet.'
    $newProcess=Start-Process -FilePath (Join-Path $current $exe) -WorkingDirectory $current -PassThru
    if($newProcess.WaitForExit(5000)){throw ('Neue App wurde beim Start beendet (Exitcode '+$newProcess.ExitCode+').')}
    # Existing shortcuts still point at exactly the same executable path. Refresh installer metadata if present.
    $installRoot=Split-Path -Parent (Split-Path -Parent $current)
    $installRecord=Join-Path $installRoot 'cratebase-install.json'
    if(Test-Path -LiteralPath $installRecord){
        try{
            $record=Get-Content -LiteralPath $installRecord -Raw|ConvertFrom-Json
            if([IO.Path]::GetFullPath($record.executable) -eq (Join-Path $current $exe)){
                $record.build=$state.Build;$record.installedUtc=[DateTime]::UtcNow.ToString('o')
                $record|ConvertTo-Json|Set-Content -LiteralPath $installRecord -Encoding UTF8
            }
        }catch{Add-Content -LiteralPath (Join-Path $work 'warnings.log') -Value $_.Exception.Message}
    }
    State 'complete' ('Installiert: '+$state.Build+'. Vorherige Version: '+$backup)
}catch{
    $message=$_.Exception.Message
    try{
        if($newProcess -and -not $newProcess.HasExited){$newProcess.Kill();$newProcess.WaitForExit()}
        if($newMoved){Rename-Retry $current $candidate}
        if($oldMoved){Rename-Retry $backup $current}
    }catch{$message+=' Wiederherstellung fehlgeschlagen: '+$_.Exception.Message+' Sicherung: '+$backup}
    State 'failed' $message
    # Failures before the handoff are shown by the still-open app. After shutdown the old
    # app is restarted with the error report; never silently leave it stopped.
    if($parentExited -and (Test-Path -LiteralPath (Join-Path $work 'shutdown-authorized'))){
        try{Start-Process -FilePath (Join-Path $current 'Cratebase.App.Desktop.exe') -WorkingDirectory $current -ArgumentList @('--update-result',('"'+(Join-Path $work 'status.json')+'"'))|Out-Null}
        catch{
            Add-Type -AssemblyName System.Windows.Forms
            [Windows.Forms.MessageBox]::Show(($message+"`r`nApp bitte manuell starten. Details: "+(Join-Path $work 'status.json')),'Cratebase-Update')|Out-Null
        }
    }
    exit 1
}finally{if($ownsMutex){$mutex.ReleaseMutex()};if($mutex){$mutex.Dispose()}}
