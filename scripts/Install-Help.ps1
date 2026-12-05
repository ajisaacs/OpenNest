<#
Put the OpenNest help site into a package's Help folder.

By default this builds the user guides in help/ (python help/tools/build.py, which
needs `pip install -r help/requirements.txt`) and copies help/site. Pass
-HelpDirectory to package an already built site/ folder instead. Returns a short
description of the help version for build-info.json.

Example:
  ./scripts/Install-Help.ps1 -Destination artifacts/OpenNest/Help
  ./scripts/Install-Help.ps1 -Destination bin/publish/Help -HelpDirectory help/site
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Destination,
    [string] $HelpDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (Test-Path $Destination) { throw "Refusing to overwrite existing help folder: $Destination" }

$helpRoot = Join-Path (Split-Path $PSScriptRoot -Parent) 'help'
if ($HelpDirectory) {
    $version = "local:$([IO.Path]::GetFullPath($HelpDirectory))"
}
else {
    $HelpDirectory = Join-Path $helpRoot 'site'
    # MkDocs logs to stderr, which Windows PowerShell would turn into a terminating error;
    # the exit code decides. Out-Host keeps the build's output out of the returned version.
    $ErrorActionPreference = 'Continue'
    & python (Join-Path $helpRoot 'tools/build.py') 2>&1 | ForEach-Object { "$_" } | Out-Host
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE -ne 0) { throw 'Help build failed (pip install -r help/requirements.txt).' }
    $commit = (git -C $helpRoot log -1 --format=%h -- .).Trim()
    $version = "help@$commit"
}

if (-not (Test-Path (Join-Path $HelpDirectory 'index.html'))) { throw "No help site in $HelpDirectory (index.html missing)." }
New-Item -ItemType Directory -Path $Destination | Out-Null
Copy-Item (Join-Path $HelpDirectory '*') $Destination -Recurse
return $version
