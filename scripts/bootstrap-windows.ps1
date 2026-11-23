param(
    [ValidateSet('desktop','beatport','live','sync','relay')][string]$Target = 'desktop',
    [ValidateSet('auto','cuda','directml','cpu')][string]$StemBackend = 'auto',
    [switch]$SetupOnly,
    [switch]$PrerequisitesOnly,
    [Parameter(ValueFromRemainingArguments=$true)][string[]]$AppArguments
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repo = Split-Path $PSScriptRoot -Parent
$base = Join-Path $env:LOCALAPPDATA 'Cratebase\bootstrap'
New-Item -ItemType Directory -Force $base | Out-Null
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$log = Join-Path $base ('setup-' + $Target + '.log')
$env:PYTHONUTF8 = '1'
$env:UV_PYTHON_INSTALL_REGISTRY = 'false'
Start-Transcript -Path $log -Append | Out-Null
Push-Location $repo
$lockHash = [Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($base.ToLowerInvariant()))
$mutex = New-Object Threading.Mutex($false, ('Local\CratebaseSetup-' + [BitConverter]::ToString($lockHash).Replace('-','').Substring(0,16)))
$ownsMutex = $false
function Invoke-Checked([string]$Program, [string[]]$Arguments) {
    $previousPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        & $Program @Arguments 2>&1 | ForEach-Object { Write-Host $_ }
        $resultCode = $LASTEXITCODE
    } finally { $ErrorActionPreference = $previousPreference }
    if ($resultCode -ne 0) { throw "$Program fehlgeschlagen (Exitcode $resultCode)." }
}
function Test-PythonEnvironment([string]$Directory) {
    $config = Join-Path $Directory 'pyvenv.cfg'
    if (-not (Test-Path $config) -or -not (Test-Path (Join-Path $Directory 'Scripts\python.exe'))) { return $false }
    $homeLine = Get-Content $config | Where-Object { $_ -match '^home\s*=' } | Select-Object -First 1
    if (-not $homeLine) { return $false }
    $interpreterHome = ($homeLine -split '=',2)[1].Trim()
    if (-not (Test-Path (Join-Path $interpreterHome 'python.exe'))) { return $false }
    $previousPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $output = & (Join-Path $Directory 'Scripts\python.exe') -I -c 'import sys,encodings; assert sys.version_info[:2] == (3,11)' 2>&1
        $exitCode = $LASTEXITCODE
        if ($exitCode -ne 0) {
            Write-Host "Python-Test fehlgeschlagen mit Exitcode ${exitCode}: ${output}" -ForegroundColor Yellow
        }
        return ($exitCode -eq 0)
    } finally { $ErrorActionPreference = $previousPreference }
}
try {
    try { $ownsMutex = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $ownsMutex = $true }
    if (-not $ownsMutex) {
        Write-Host 'Eine andere Cratebase-Einrichtung laeuft. Warte auf Abschluss ...'
        try { $ownsMutex = $mutex.WaitOne(1200000) } catch [Threading.AbandonedMutexException] { $ownsMutex = $true }
        if (-not $ownsMutex) { throw 'Die andere Einrichtung ist noch aktiv. Bitte spaeter erneut starten.' }
    }
    if (-not [Environment]::Is64BitOperatingSystem) { throw 'Windows x64 wird benoetigt.' }
    $vc = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64' -ErrorAction SilentlyContinue
    if ($Target -ne 'sync' -and (-not $vc -or $vc.Installed -ne 1)) {
        Write-Host 'Installiere Microsoft Visual C++ Laufzeit (Windows kann Administratorrechte anfragen) ...'
        $installer = Join-Path $base 'vc_redist.x64.exe'
        Invoke-WebRequest -UseBasicParsing 'https://aka.ms/vs/17/release/vc_redist.x64.exe' -OutFile $installer
        $signature = Get-AuthenticodeSignature $installer
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'Microsoft Corporation') { throw 'Microsoft-Installer: Signatur ungueltig.' }
        $install = Start-Process -FilePath $installer -ArgumentList '/install /passive /norestart' -Wait -PassThru -WindowStyle Hidden
        if ($install.ExitCode -notin @(0,3010,1638)) { throw "VC++ Installation fehlgeschlagen ($($install.ExitCode))." }
        if ($install.ExitCode -eq 3010) { throw 'VC++ wurde installiert. Windows bitte neu starten und Starter erneut ausfuehren.' }
    }
    $uv = Join-Path $base 'uv\uv.exe'
    $uvDir = Join-Path $base 'uv'
    $uvZip = Join-Path $base 'uv.zip'
    $needsUvReinstall = $false
    if (-not (Test-Path $uv)) {
        $needsUvReinstall = $true
    } else {
        # Test if uv is functional
        try {
            $ErrorActionPreference = 'Continue'
            & $uv --version 2>&1 | Out-Null
            if ($LASTEXITCODE -ne 0) {
                Write-Host 'UV ist beschädigt, reinstalliere ...' -ForegroundColor Yellow
                $needsUvReinstall = $true
            }
        } catch {
            Write-Host 'UV Test fehlgeschlagen, reinstalliere ...' -ForegroundColor Yellow
            $needsUvReinstall = $true
        }
    }
    if ($needsUvReinstall) {
        Write-Host 'Installiere private Python-Verwaltung ...'
        if (Test-Path $uvDir) {
            $resolvedUv = (Resolve-Path -LiteralPath $uvDir).Path
            if ($resolvedUv -ne [IO.Path]::GetFullPath((Join-Path $base 'uv'))) { throw 'Unerwarteter UV-Reparaturpfad.' }
            Move-Item -LiteralPath $resolvedUv -Destination ($resolvedUv+'.broken-'+[Guid]::NewGuid().ToString('N'))
        }
        Invoke-WebRequest -UseBasicParsing 'https://github.com/astral-sh/uv/releases/download/0.13.5/uv-x86_64-pc-windows-msvc.zip' -OutFile $uvZip
        if ((Get-FileHash $uvZip -Algorithm SHA256).Hash -ne 'a38b8d1902b7cfbc76b423ba1bb456f623f42064cdc72628b6075b89afd1019a') { throw 'UV-Download: Pruefsumme ungueltig.' }
        Expand-Archive $uvZip $uvDir -Force
    }
    $env:UV_PYTHON_INSTALL_DIR = Join-Path $base 'managed-python'
    $env:UV_CACHE_DIR = Join-Path $base 'cache'
    $python = Join-Path $base 'python\Scripts\python.exe'
    $pythonDirectory = Join-Path $base 'python'
    $needsReinstall = -not (Test-PythonEnvironment $pythonDirectory)
    if ($needsReinstall) {
        if (Test-Path $pythonDirectory) {
            Write-Host 'Repariere unvollstaendige oder von einem anderen PC kopierte Python-Laufzeit ...'
            $resolved = (Resolve-Path -LiteralPath $pythonDirectory).Path
            if ($resolved -ne [IO.Path]::GetFullPath((Join-Path $base 'python'))) { throw 'Unerwarteter Reparaturpfad.' }
            Move-Item -LiteralPath $resolved -Destination ($resolved + '.broken-' + [Guid]::NewGuid().ToString('N'))
        }
        # Shared managed Python and cache can be in use by other applications.
        # Repair this one venv; never recursively clear the shared directories.
        Write-Host 'Erstelle neue Python-Umgebung ...'
        Invoke-Checked $uv @('--no-config','venv','--python','3.11','--managed-python',$pythonDirectory)
        if (-not (Test-PythonEnvironment $pythonDirectory)) { throw 'Python konnte nicht repariert werden. Siehe Einrichtungsprotokoll.' }
    }
    Invoke-Checked $python @((Join-Path $PSScriptRoot 'setup_windows.py'),'--target',$Target,'--backend',$StemBackend,'--uv',$uv)
    if ($PrerequisitesOnly) { return }
    if ($Target -in @('desktop','beatport','relay')) {
        $dotnet = Join-Path $base 'dotnet\dotnet.exe'
        if (-not (Test-Path $dotnet)) {
            $installed = Get-Command dotnet -ErrorAction SilentlyContinue
            if ($installed -and ((& $installed.Source --list-sdks) -match '^(9|[1-9][0-9])\.')) { $dotnet = $installed.Source }
            else {
                Write-Host 'Lade privates .NET SDK ...'
                $metadata = Invoke-RestMethod 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json'
                $sdk = $metadata.releases | ForEach-Object { $_.sdks } | Where-Object { $_.version -eq $metadata.'latest-sdk' } | Select-Object -First 1
                $file = $sdk.files | Where-Object { $_.rid -eq 'win-x64' -and $_.url.EndsWith('.zip') } | Select-Object -First 1
                if (-not $file) { throw 'Kein passendes SDK in Microsoft-Metadaten.' }
                $archive = Join-Path $base 'dotnet.zip'
                Invoke-WebRequest -UseBasicParsing $file.url -OutFile $archive
                if ((Get-FileHash $archive -Algorithm SHA512).Hash -ne $file.hash) { throw '.NET-Download: Pruefsumme ungueltig.' }
                Expand-Archive $archive (Join-Path $base 'dotnet') -Force
            }
        }
        $project = 'Cratebase.App.Desktop'
        if ($Target -eq 'beatport') { $project = 'Cratebase.Beatport.App' }
        if ($Target -eq 'relay') { $project = 'Cratebase.Relay' }
        $identity = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($repo)).Replace('/','_').Replace('+','-').TrimEnd('=')
        $output = Join-Path $base ('apps\' + $identity + '\' + $Target)
        $inputs = @(Get-ChildItem (Join-Path $repo 'src') -File -Recurse | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
        $inputs += @(Get-ChildItem $repo -File | Where-Object { $_.Name -match '\.(props|targets|json|config)$' })
        $signature = ($inputs | Sort-Object FullName | ForEach-Object { $_.FullName + ':' + $_.Length + ':' + $_.LastWriteTimeUtc.Ticks }) -join "`n"
        $sha = [Security.Cryptography.SHA256]::Create()
        $stamp = [Convert]::ToBase64String($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($signature)))
        $marker = Join-Path $output 'source.stamp'
        if (-not (Test-Path $marker) -or (Get-Content $marker -Raw).Trim() -ne $stamp -or -not (Test-Path (Join-Path $output ($project+'.exe')))) {
            Write-Host 'Erstelle eigenstaendig lauffaehige App (erster Start kann dauern) ...'
            Invoke-Checked $dotnet @('publish',(Join-Path $repo "src\$project\$project.csproj"),'-c','Release','-r','win-x64','--self-contained','true','-o',$output)
            if ($Target -eq 'desktop') {
                $serverCheck = Join-Path $env:TEMP ('cratebase-publish-check-' + [Guid]::NewGuid().ToString('N') + '.json')
                try {
                    $checkProcess = Start-Process -FilePath (Join-Path $output ($project+'.exe')) -ArgumentList @('--server-startup-check', ('"' + $serverCheck + '"')) -WindowStyle Hidden -PassThru
                    if (-not $checkProcess.WaitForExit(30000)) { Stop-Process -Id $checkProcess.Id; throw 'Server-Selbsttest hat nach 30 Sekunden nicht geantwortet.' }
                    if (-not (Test-Path -LiteralPath $serverCheck)) { throw 'Server-Selbsttest konnte nicht gestartet werden. Installation unvollstaendig.' }
                    $checkedServer = Get-Content -LiteralPath $serverCheck -Raw | ConvertFrom-Json
                    if (-not $checkedServer.success) { throw ('Server-Selbsttest fehlgeschlagen: ' + $checkedServer.error) }
                    Write-Host 'Veroeffentlichte WebUI erfolgreich geprueft (HTTP 200).'
                } finally { if (Test-Path -LiteralPath $serverCheck) { Remove-Item -LiteralPath $serverCheck } }
            }
            Set-Content $marker $stamp
        }
        $mutex.ReleaseMutex(); $ownsMutex = $false
        if (-not $SetupOnly) { & (Join-Path $output ($project+'.exe')) @AppArguments }
    } elseif (-not $SetupOnly) {
        $mutex.ReleaseMutex(); $ownsMutex = $false
        $entry = 'lan_sync_app.py'
        if ($Target -eq 'live') { $entry = 'live_control.py' }
        $runtime = Join-Path $env:LOCALAPPDATA 'Cratebase\traktor-lab\python\Scripts\pythonw.exe'
        Start-Process -FilePath $runtime -ArgumentList ('"' + (Join-Path $repo "experiments\TraktorLiveStemsLab\scripts\$entry") + '"') -WorkingDirectory $repo -WindowStyle Hidden
    }
} catch {
    Write-Host ('Einrichtung fehlgeschlagen: ' + $_.Exception.Message) -ForegroundColor Red
    Write-Host "Protokoll: $log"
    exit 1
} finally {
    if ($ownsMutex) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
    Pop-Location
    Stop-Transcript | Out-Null
}
