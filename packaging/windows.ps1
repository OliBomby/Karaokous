$ErrorActionPreference = 'Stop'
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" /Qp packaging\windows.iss
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }

function Invoke-InstallerCheck($File, $Arguments) {
    $process = Start-Process -FilePath $File -ArgumentList $Arguments -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "$File exited with $($process.ExitCode)" }
}

$target = Join-Path $env:RUNNER_TEMP 'Karaokous test'
$quiet = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
Invoke-InstallerCheck "artifacts\$env:PACKAGE.exe" "$quiet /DIR=`"$target`""
if (!(Test-Path "$target\data\themes\default\logo.svg")) { throw 'Missing installed theme' }
Invoke-InstallerCheck "$target\Karaokous.exe" '--help'
Invoke-InstallerCheck "$target\unins000.exe" $quiet
if (Test-Path "$target\Karaokous.exe") { throw 'Uninstall left the player behind' }
