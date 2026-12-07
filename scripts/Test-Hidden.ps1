<#
.SYNOPSIS
    Runs dotnet test on a hidden Win32 desktop so test windows cannot appear
    on, or take focus from, the interactive desktop.

.DESCRIPTION
    Every argument except -HiddenTimeoutMinutes goes to dotnet test unchanged.
    With none, runs OpenNest.WinForms.Tests. Output streams back here and the
    script exits with the dotnet test exit code, or 124 after a timeout.
    See docs/hidden-desktop-tests.md.

.EXAMPLE
    .\scripts\Test-Hidden.ps1

.EXAMPLE
    .\scripts\Test-Hidden.ps1 tests/OpenNest.WinForms.Tests/OpenNest.WinForms.Tests.csproj --no-build --filter FullyQualifiedName~DrawingLibrary
#>
# No param block: it would bind the first dotnet argument by position, and
# dotnet's short switches (-v, -e) by prefix. Everything is read from $args.

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'HiddenDesktop.ps1')

# PowerShell splits an unbound -p:Name=Value into "-p:" and "Name=Value".
$hiddenTimeoutMinutes = 30
$testArgs = [System.Collections.Generic.List[string]]::new()
for ($i = 0; $i -lt $args.Count; $i++) {
    $arg = [string]$args[$i]
    if ($arg -eq '-HiddenTimeoutMinutes' -and $i + 1 -lt $args.Count) {
        $i++
        $hiddenTimeoutMinutes = [int]$args[$i]
        continue
    }
    if ($arg -match '^-[^:]*:$' -and $i + 1 -lt $args.Count) {
        $i++
        $arg += [string]$args[$i]
    }
    $testArgs.Add($arg)
}

$repoRoot = Split-Path $PSScriptRoot -Parent
if ($testArgs.Count -eq 0) {
    $testArgs.Add((Join-Path $repoRoot 'tests\OpenNest.WinForms.Tests\OpenNest.WinForms.Tests.csproj'))
}

$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$commandLine = (@($dotnet, 'test') + $testArgs | ForEach-Object { ConvertTo-CommandLineArgument $_ }) -join ' '
# Build servers would be killed with the job while other builds may reuse them.
$buildEnvironment = @{ MSBUILDDISABLENODEREUSE = '1'; UseSharedCompilation = 'false' }
Invoke-HiddenCommand -CommandLine $commandLine -TimeoutMinutes $hiddenTimeoutMinutes -Environment $buildEnvironment
exit $script:HiddenExitCode
