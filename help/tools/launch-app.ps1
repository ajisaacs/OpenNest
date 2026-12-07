<#
.SYNOPSIS
Starts OpenNest on your desktop with a private copy of your settings, sized for docs.

.DESCRIPTION
For looking around before writing a flow file; captures come from tools/run_flows.py,
which does the same on a hidden desktop. The app gets its own settings folder through
OPENNEST_APPDATA: a copy of %APPDATA%\OpenNest (machines, cutting settings, defaults)
set to File storage mode, so it never takes nest numbers from the shared nest server and
nothing it saves reaches your own settings.

For the Database-mode screens, pass -ServerUrl with the throwaway server from
tools/seed-server.ps1. Only a server on this PC is accepted.

.EXAMPLE
./tools/launch-app.ps1 -Exe ..\src\OpenNest\bin\Release\net8.0-windows\OpenNest.exe
.EXAMPLE
./tools/launch-app.ps1 -Exe <OpenNest.exe> -ServerUrl http://127.0.0.1:8095
#>
param(
    [Parameter(Mandatory)] [string] $Exe,
    [int] $Width = 1280,
    [int] $Height = 820,
    [string] $ServerUrl,
    # The private settings folder; a new temporary one by default.
    [string] $AppData = (Join-Path ([IO.Path]::GetTempPath()) "opennest-capture-$([guid]::NewGuid().ToString('N'))")
)

$ErrorActionPreference = 'Stop'
$storage = '{ "mode": 0 }'
if ($ServerUrl) {
    $uri = [Uri]$ServerUrl
    if ($uri.Host -notin @('127.0.0.1', 'localhost', '[::1]')) {
        throw "$ServerUrl is not on this PC. Capture only against the throwaway server from tools/seed-server.ps1."
    }
    $storage = @{ mode = 1; serverUrl = $ServerUrl } | ConvertTo-Json
}

# Same seeding as hidden.py's seed_appdata.
$source = Join-Path $env:APPDATA 'OpenNest'
if (Test-Path $AppData) { Remove-Item $AppData -Recurse -Force }
if (Test-Path $source) {
    Copy-Item $source $AppData -Recurse
    Remove-Item (Join-Path $AppData 'SharedSettings') -Recurse -ErrorAction SilentlyContinue
}
else {
    New-Item -ItemType Directory $AppData | Out-Null
}
[IO.File]::WriteAllText((Join-Path $AppData 'storage.json'), $storage)
$userSettings = Join-Path $AppData 'user-settings.json'
$values = if (Test-Path $userSettings) { Get-Content $userSettings -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
foreach ($pair in @{ CreateNewNestOnOpen = 'True'; MainWindowState = 'Normal' }.GetEnumerator()) {
    $values | Add-Member -NotePropertyName $pair.Key -NotePropertyValue $pair.Value -Force
}
[IO.File]::WriteAllText($userSettings, ($values | ConvertTo-Json -Depth 5))

$env:OPENNEST_APPDATA = $AppData
$env:OPENNEST_HELP_DIR = Join-Path (Split-Path $PSScriptRoot -Parent) 'site'
$process = Start-Process $Exe -PassThru
if (-not $process.WaitForInputIdle(30000)) { throw 'OpenNest did not start within 30 seconds.' }
Start-Sleep -Seconds 2

Add-Type -Namespace Win32 -Name Window -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr hWnd, int x, int y, int w, int h, bool repaint);
'@
$process.Refresh()
[Win32.Window]::MoveWindow($process.MainWindowHandle, 40, 40, $Width, $Height, $true) | Out-Null
"OpenNest PID $($process.Id): $($process.MainWindowTitle) (settings in $AppData)"
