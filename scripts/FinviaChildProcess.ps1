#requires -Version 5.1
<#
.SYNOPSIS
    Credential-sanitised child-process plumbing shared by the Finvia conformance runner and the guarded
    disposable rollback workflow.

.DESCRIPTION
    Both workflows launch dotnet and psql while credentials may exist in the caller's process
    environment. A child process inherits the whole environment block by default, which is how an
    inherited FINVIA_POSTGRES_ADMIN, PGPASSWORD or a libpq override such as PGHOST could reach a build,
    a test discovery step or a test host that has no business seeing it.

    Nothing here relies on a variable being absent. Every child starts from an explicit environment
    dictionary built by New-FinviaSanitizedChildEnvironment: the caller's environment minus every
    credential-bearing or connection-override name, plus only the additions the caller names for that
    one operation. Clear-FinviaInheritedCredentialEnvironment also removes the inherited values from the
    current process, so a call path that forgot to pass a dictionary still cannot leak them.

    Restoring the caller's environment is the caller's job, in finally, after every child has exited.
#>

# Exact names, plus patterns, that carry a credential or override a PostgreSQL connection. libpq reads
# every PG* variable (PGPASSWORD, PGPASSFILE, PGSERVICE, PGHOST, PGPORT, PGUSER, PGDATABASE, PGOPTIONS,
# PGSSLMODE, PGTARGETSESSIONATTRS, ...), and .NET configuration accepts connection strings from
# ConnectionStrings__*. None of them may be inherited by an unintended child.
$script:FinviaSensitiveEnvironmentNames = @(
    'FINVIA_POSTGRES'
    'FINVIA_POSTGRES_OWNER'
    'FINVIA_POSTGRES_ADMIN'
    'FINVIA_POSTGRES_DISPOSABLE'
    'FINVIA_POSTGRES_DISPOSABLE_AUTHORIZED'
    'PGPASSWORD'
    'PGPASSFILE'
)

$script:FinviaSensitiveEnvironmentPatterns = @(
    '^PG[A-Za-z0-9_]*$'
    '^ConnectionStrings__'
)

function Test-FinviaSensitiveEnvironmentName {
    <#
    .SYNOPSIS
        Reports whether a variable name carries a credential or a connection override.
    #>
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Name
    )

    foreach ($exact in $script:FinviaSensitiveEnvironmentNames) {
        if ($Name -ceq $exact) { return $true }
    }

    foreach ($pattern in $script:FinviaSensitiveEnvironmentPatterns) {
        if ($Name -cmatch $pattern) { return $true }
    }

    return $false
}

function Get-FinviaSensitiveEnvironment {
    <#
    .SYNOPSIS
        Captures the credential-bearing and connection-override values currently in scope.
    #>
    param(
        [ValidateSet('Process', 'User', 'Machine')][string]$Target = 'Process'
    )

    $captured = [ordered]@{}
    foreach ($entry in [Environment]::GetEnvironmentVariables($Target).GetEnumerator()) {
        $name = [string]$entry.Key
        if (-not (Test-FinviaSensitiveEnvironmentName -Name $name)) { continue }
        if ([string]::IsNullOrEmpty([string]$entry.Value)) { continue }
        $captured[$name] = [string]$entry.Value
    }

    return $captured
}

function Clear-FinviaInheritedCredentialEnvironment {
    <#
    .SYNOPSIS
        Removes every credential-bearing and connection-override variable from the current scope.

    .DESCRIPTION
        Returns the names it removed, so the caller can report what it sanitised. The caller's values
        must have been captured first with Get-FinviaSensitiveEnvironment and are restored in finally.
    #>
    param(
        [ValidateSet('Process', 'User', 'Machine')][string]$Target = 'Process'
    )

    $cleared = New-Object System.Collections.Generic.List[string]
    foreach ($entry in [Environment]::GetEnvironmentVariables($Target).GetEnumerator()) {
        $name = [string]$entry.Key
        if (-not (Test-FinviaSensitiveEnvironmentName -Name $name)) { continue }
        [Environment]::SetEnvironmentVariable($name, $null, $Target)
        $cleared.Add($name)
    }

    return $cleared
}

function Restore-FinviaSensitiveEnvironment {
    <#
    .SYNOPSIS
        Puts back the values captured by Get-FinviaSensitiveEnvironment.

    .DESCRIPTION
        Call this only in finally, after every child process has exited: a restored credential must never
        be visible to a later child.
    #>
    param(
        [Parameter(Mandatory)]$Snapshot,
        [ValidateSet('Process', 'User', 'Machine')][string]$Target = 'Process'
    )

    foreach ($name in @($Snapshot.Keys)) {
        [Environment]::SetEnvironmentVariable([string]$name, [string]$Snapshot[$name], $Target)
    }
}

function New-FinviaSanitizedChildEnvironment {
    <#
    .SYNOPSIS
        Builds the explicit environment dictionary for one child process.

    .DESCRIPTION
        Starts from the caller's environment with every credential-bearing and connection-override name
        removed, then applies the additions. Nothing sensitive is inherited: an addition is the only way
        a credential can reach the child, so the caller decides what one specific operation may see.
    #>
    param(
        [hashtable]$Additions = @{}
    )

    $environment = @{}
    foreach ($entry in [Environment]::GetEnvironmentVariables('Process').GetEnumerator()) {
        $name = [string]$entry.Key
        if (Test-FinviaSensitiveEnvironmentName -Name $name) { continue }
        $environment[$name] = [string]$entry.Value
    }

    foreach ($name in @($Additions.Keys)) {
        $environment[[string]$name] = [string]$Additions[$name]
    }

    return $environment
}

function ConvertTo-FinviaArgumentString {
    <#
    .SYNOPSIS
        Joins an argument vector into one command line, quoting only what needs it.
    #>
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]]$Arguments
    )

    $quoted = $Arguments | ForEach-Object {
        if ($_ -match '[\s";]') {
            '"' + ($_ -replace '"', '\"') + '"'
        }
        else {
            $_
        }
    }

    return ($quoted -join ' ')
}

function Invoke-FinviaSanitizedChildProcess {
    <#
    .SYNOPSIS
        Runs one child process with an explicit environment, stdin and captured output.

    .DESCRIPTION
        The child never inherits the caller's environment block. It receives exactly the dictionary it is
        given, so the credential for one authorised operation cannot be read by anything else it starts.
    #>
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [string]$Arguments = '',
        [hashtable]$ChildEnvironment = @{},
        [AllowEmptyString()][string]$StandardInput = '',
        [string]$LogPath = '',
        [string]$WorkingDirectory = ''
    )

    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $FilePath
    $startInfo.Arguments = $Arguments
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardInput = $PSBoundParameters.ContainsKey('StandardInput')
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    if (-not [string]::IsNullOrWhiteSpace($WorkingDirectory)) {
        $startInfo.WorkingDirectory = $WorkingDirectory
    }

    $startInfo.EnvironmentVariables.Clear()
    foreach ($name in @($ChildEnvironment.Keys)) {
        $startInfo.EnvironmentVariables[[string]$name] = [string]$ChildEnvironment[$name]
    }

    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $startInfo

    $exitCode = -1
    $stdout = ''
    $stderr = ''

    try {
        if (-not $process.Start()) {
            throw "Failed to start '$FilePath'."
        }

        if ($startInfo.RedirectStandardInput) {
            if (-not [string]::IsNullOrEmpty($StandardInput)) {
                $process.StandardInput.Write($StandardInput)
            }
            $process.StandardInput.Close()
        }

        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()

        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
        $exitCode = $process.ExitCode
    }
    finally {
        $process.Dispose()
    }

    if (-not [string]::IsNullOrWhiteSpace($LogPath)) {
        $combined = @()
        if (-not [string]::IsNullOrEmpty($stdout)) {
            $combined += $stdout.TrimEnd("`r", "`n")
        }
        if (-not [string]::IsNullOrWhiteSpace($stderr)) {
            $combined += $stderr.TrimEnd("`r", "`n")
        }

        Set-Content -LiteralPath $LogPath -Value ($combined -join [Environment]::NewLine) -Encoding UTF8
    }

    return [pscustomobject]@{
        ExitCode       = $exitCode
        StandardOutput = $stdout
        StandardError  = $stderr
    }
}
