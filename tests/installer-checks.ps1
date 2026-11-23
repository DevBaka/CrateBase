$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$fixture=Join-Path ([IO.Path]::GetTempPath()) ('Cratebase-installer-check-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force (Join-Path $fixture 'scripts'),(Join-Path $fixture 'payload\desktop')|Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'scripts\install-cratebase.ps1') -Destination (Join-Path $fixture 'scripts')
$file=Join-Path $fixture 'payload\desktop\test.txt';Set-Content -LiteralPath $file -Value 'fixture'
$hash=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
function Manifest([string]$Path){@{build='20261123-120000';files=@(@{path=$Path;sha256=$hash})}|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $fixture 'payload\manifest.json') -Encoding UTF8}
function Verify([bool]$Expected,[string]$Message){
    $output=& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $fixture 'scripts\install-cratebase.ps1') -ValidateOnly 2>&1
    if(($LASTEXITCODE -eq 0) -ne $Expected){throw "$Message : $output"};Write-Output "PASS: $Message"
}
Manifest 'desktop/test.txt';Verify $true 'Complete payload validates without launching or installing'
Set-Content -LiteralPath $file -Value 'changed';Verify $false 'Changed payload bytes are refused'
Manifest '../../outside.txt';Verify $false 'Manifest traversal outside the payload is refused'
$errors=$null;$tokens=$null
foreach($script in @('install-cratebase.ps1','build-installer.ps1','bootstrap-windows.ps1')){
    [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $repo ('scripts\'+$script)),[ref]$tokens,[ref]$errors)|Out-Null
    if($errors.Count){throw "$script : $errors"}
}
Write-Output 'PASS: Installer scripts parse under Windows PowerShell'
