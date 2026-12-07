<#
.SYNOPSIS
    Runs any command on a hidden Win32 desktop, so its windows cannot appear on,
    or take focus from, the interactive desktop.

.DESCRIPTION
    Everything after the options is the command line; the first word is looked up
    on PATH like any command. Output streams back here and the script exits with
    the command's exit code, or 124 after a timeout. Windows the command opens,
    and any process it starts, live on that desktop and end with it, so a help
    capture flow must start OpenNest itself (help/tools/hidden.py does).
    Options, before the command:
      -HiddenTimeoutMinutes <n>   stop after n minutes (default 30)
      -HiddenEnv NAME=VALUE        set a variable for the command; repeatable
    See docs/hidden-desktop-tests.md.

.EXAMPLE
    .\scripts\Run-Hidden.ps1 python help/tools/flows/first_nest.py --exe src\OpenNest\bin\Release\net8.0-windows\OpenNest.exe
#>
# No param block: the command's own switches must pass through unchanged.

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'HiddenDesktop.ps1')

$timeoutMinutes = 30
# Python output would otherwise arrive in 4 KB blocks, and in the ANSI code page.
$environment = @{ PYTHONUNBUFFERED = '1'; PYTHONIOENCODING = 'utf-8' }
$command = [System.Collections.Generic.List[string]]::new()
for ($i = 0; $i -lt $args.Count; $i++) {
    $arg = [string]$args[$i]
    if ($command.Count -eq 0 -and $arg -eq '-HiddenTimeoutMinutes' -and $i + 1 -lt $args.Count) {
        $i++
        $timeoutMinutes = [int]$args[$i]
        continue
    }
    if ($command.Count -eq 0 -and $arg -eq '-HiddenEnv' -and $i + 1 -lt $args.Count) {
        $i++
        $name, $value = ([string]$args[$i]) -split '=', 2
        $environment[$name] = $value
        continue
    }
    # PowerShell splits an unbound -p:Name=Value into "-p:" and "Name=Value".
    if ($arg -match '^-[^:]*:$' -and $i + 1 -lt $args.Count) {
        $i++
        $arg += [string]$args[$i]
    }
    $command.Add($arg)
}
if ($command.Count -eq 0) {
    throw 'Usage: Run-Hidden.ps1 [-HiddenTimeoutMinutes <n>] [-HiddenEnv NAME=VALUE] <command> [arguments]'
}

# CreateProcess searches PATH only for .exe names, so resolve the command here.
if (-not (Test-Path -LiteralPath $command[0] -PathType Leaf)) {
    $command[0] = (Get-Command $command[0] -CommandType Application | Select-Object -First 1).Source
}

$commandLine = ($command | ForEach-Object { ConvertTo-CommandLineArgument $_ }) -join ' '
Invoke-HiddenCommand -CommandLine $commandLine -TimeoutMinutes $timeoutMinutes -Environment $environment `
    -TimeoutMessage 'A dialog the command did not expect is the usual cause.'
exit $script:HiddenExitCode
