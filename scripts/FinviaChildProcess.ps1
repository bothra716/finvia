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
    credential-bearing, connection-override or test-override name, plus only the additions the caller names
    for that one operation. Clear-FinviaInheritedCredentialEnvironment also removes the inherited values
    from the current process, so a call path that forgot to pass a dictionary still cannot leak them.

    Restoring the caller's environment is the caller's job, in finally, after every child has exited.
    Restore-FinviaSensitiveEnvironment removes whatever sensitive variable is present at that point before
    putting the captured snapshot back, so a value introduced after capture is not left behind.
#>

# Prefixes whose variables carry credentials, override a PostgreSQL connection, or control a test. Windows
# environment variable names are case-insensitive, and libpq and .NET configuration read them that way too,
# so a name is sensitive when it *starts with* one of these prefixes in any casing. 'FINVIA_POSTGRES' covers
# runtime, owner, administrator, disposable and authorized names; 'FINVIA_MOCK_' covers test overrides; 'PG'
# covers every libpq variable (PGPASSWORD, PGPASSFILE, PGSERVICE, PGHOST, PGPORT, PGUSER, PGDATABASE,
# PGOPTIONS, PGSSLMODE, PGTARGETSESSIONATTRS, ...); 'ConnectionStrings__' covers .NET connection strings.
$script:FinviaSensitiveEnvironmentPrefixes = @(
    'FINVIA_POSTGRES'
    'FINVIA_MOCK_'
    'PG'
    'ConnectionStrings__'
)

function Test-FinviaSensitiveEnvironmentName {
    <#
    .SYNOPSIS
        Reports whether a variable name carries a credential, connection override or test override.

    .DESCRIPTION
        Matching is a case-insensitive prefix test, because 'finvia_postgres_admin', 'pgpassword' and
        'connectionstrings__default' name the same variables as their uppercase spellings on Windows.
    #>
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$Name
    )

    foreach ($prefix in $script:FinviaSensitiveEnvironmentPrefixes) {
        if ($Name.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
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
        Removes every credential-bearing, connection-override and test-override variable from the current scope.

    .DESCRIPTION
        Returns the names it removed, so the caller can report what it sanitised. The caller's values
        must have been captured first with Get-FinviaSensitiveEnvironment and are restored in finally.
    #>
    param(
        [ValidateSet('Process', 'User', 'Machine')][string]$Target = 'Process'
    )

    $cleared = New-Object System.Collections.Generic.List[string]
    $present = New-Object System.Collections.Generic.List[string]
    foreach ($entry in [Environment]::GetEnvironmentVariables($Target).GetEnumerator()) {
        $name = [string]$entry.Key
        if (-not (Test-FinviaSensitiveEnvironmentName -Name $name)) { continue }
        $present.Add($name)
    }

    foreach ($name in $present) {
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

        Every sensitive variable currently present is cleared first. Restoring only the captured keys would
        leave behind a credential that was introduced after capture — by a failed operation, an interrupted
        child or an operator — and the caller would be handed back an environment it never had. Unrelated
        variables are not touched.
    #>
    param(
        [Parameter(Mandatory)]$Snapshot,
        [ValidateSet('Process', 'User', 'Machine')][string]$Target = 'Process'
    )

    $null = Clear-FinviaInheritedCredentialEnvironment -Target $Target

    foreach ($name in @($Snapshot.Keys)) {
        [Environment]::SetEnvironmentVariable([string]$name, [string]$Snapshot[$name], $Target)
    }
}

function New-FinviaSanitizedChildEnvironment {
    <#
    .SYNOPSIS
        Builds the explicit environment dictionary for one child process.

    .DESCRIPTION
        Starts from the caller's environment with every credential-bearing, connection-override and
        test-override name removed, then applies the additions. Nothing sensitive is inherited: an addition
        is the only way a credential can reach the child, so the caller decides what one specific operation may see.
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

function Protect-FinviaDiagnosticText {
    <#
    .SYNOPSIS
        Redacts passwords, credentials, connection strings, tokens and private keys from diagnostic text.
    #>
    param(
        [AllowEmptyString()][string]$Text = '',
        [string[]]$SecretsToRedact = @()
    )

    if ([string]::IsNullOrEmpty($Text)) {
        return ''
    }

    $sanitized = $Text
    foreach ($secret in $SecretsToRedact) {
        if ([string]::IsNullOrEmpty($secret)) { continue }

        $variants = New-Object System.Collections.Generic.List[string]
        $variants.Add($secret)
        if ($secret.Length -le 256) {
            $quoted = ConvertTo-Json -InputObject $secret -Compress
            if ($quoted.Length -ge 2) { $variants.Add($quoted.Substring(1, $quoted.Length - 2)) }

            $urlEncoded = [Uri]::EscapeDataString($secret)
            $variants.Add($urlEncoded)
            $variants.Add([regex]::Replace($urlEncoded, '%[0-9A-F]{2}', {
                param($match)
                $match.Value.ToLowerInvariant()
            }))
            $variants.Add(($urlEncoded -replace '%20', '+'))

            $base64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($secret))
            $variants.Add($base64)
            $variants.Add(($base64.TrimEnd('=') -replace '\+', '-' -replace '/', '_'))
            $variants.Add([System.Net.WebUtility]::HtmlEncode($secret))
        }

        foreach ($variant in @($variants | Sort-Object Length -Descending)) {
            if ([string]::IsNullOrEmpty($variant)) { continue }
            $sanitized = $sanitized.Replace($variant, '[REDACTED_SECRET]')

            if ($variant.Length -le 256) {
                $characters = [char[]]$variant
                $whitespaceTolerant = [string]::Join('\s*', @($characters | ForEach-Object { [regex]::Escape([string]$_) }))
                $sanitized = [regex]::Replace($sanitized, $whitespaceTolerant, '[REDACTED_SECRET]')
            }
        }
    }

    $sanitized = [regex]::Replace(
        $sanitized,
        '-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----',
        '[REDACTED_PRIVATE_KEY]',
        [System.Text.RegularExpressions.RegexOptions]::IgnoreCase
    )
    $sanitized = [regex]::Replace(
        $sanitized,
        'postgres(?:ql)?://[^\s''"<>]+',
        '[REDACTED_CONNECTION_STRING]',
        [System.Text.RegularExpressions.RegexOptions]::IgnoreCase
    )
    $sanitized = [regex]::Replace(
        $sanitized,
        '(?i)\b(?:Host|Server|Data Source)\s*=[^;\r\n]+(?:;[^;\r\n]*)+',
        {
            param($match)
            if ($match.Value -match '(?i)\b(?:Password|Pwd|Database|Username|User ID|Port)\s*=') {
                return '[REDACTED_CONNECTION_STRING]'
            }
            return $match.Value
        }
    )
    $sanitized = [regex]::Replace(
        $sanitized,
        '(?i)\bBearer\s+[A-Za-z0-9._\-+/=]+',
        'Bearer [REDACTED_TOKEN]'
    )
    $credentialValuePattern = '(?<prefix>"?(?:Password|Pwd|PGPASSWORD|Finvia__ConnectionString|FINVIA_M1_KERNEL_POSTGRES|ConnectionString|Connection_String|ConnectionStrings__[A-Za-z0-9_]+|ApiKey|Api_Key|Api-Key|AccessToken|Access_Token|RefreshToken|Refresh_Token|ClientSecret|Client_Secret|PrivateKey|Private_Key|Token|Secret|Credential|Authorization)"?\s*[:=]\s*)(?<value>"(?:\\[\s\S]|[^"\\])*"|''(?:\\[\s\S]|[^''\\])*''|[^\r\n,;]+(?:\r?\n[ \t]+[^\r\n,;]+)*)'
    $sanitized = [regex]::Replace(
        $sanitized,
        $credentialValuePattern,
        {
            param($match)
            $match.Groups['prefix'].Value + '[REDACTED]'
        },
        [System.Text.RegularExpressions.RegexOptions]::IgnoreCase
    )

    return $sanitized
}

function Write-FinviaCreateOnlyDiagnosticFile {
    <#
    .SYNOPSIS
        Writes UTF-8 diagnostic text to a new create-only file, failing if it already exists.
    #>
    param(
        [Parameter(Mandatory)][string]$Path,
        [AllowEmptyString()][string]$Content = ''
    )

    $fullPath = [IO.Path]::GetFullPath($Path)
    $bytes = [System.Text.UTF8Encoding]::new($false).GetBytes($Content)
    $stream = [IO.File]::Open($fullPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $stream.Write($bytes, 0, $bytes.Length)
        $stream.Flush()
    }
    finally {
        $stream.Dispose()
    }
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
        [string]$StdoutLogPath = '',
        [string]$StderrLogPath = '',
        [string[]]$SecretsToRedact = @(),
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

    $diagnosticErrors = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($StdoutLogPath)) {
        try {
            $sanitizedStdout = Protect-FinviaDiagnosticText -Text $stdout -SecretsToRedact $SecretsToRedact
            Write-FinviaCreateOnlyDiagnosticFile -Path $StdoutLogPath -Content $sanitizedStdout
        }
        catch {
            $diagnosticError = Protect-FinviaDiagnosticText -Text $_.Exception.Message -SecretsToRedact $SecretsToRedact
            $diagnosticErrors.Add("stdout capture failed: $diagnosticError")
            Write-Warning "Diagnostic stdout capture failed for '$StdoutLogPath': $diagnosticError"
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($StderrLogPath)) {
        try {
            $sanitizedStderr = Protect-FinviaDiagnosticText -Text $stderr -SecretsToRedact $SecretsToRedact
            Write-FinviaCreateOnlyDiagnosticFile -Path $StderrLogPath -Content $sanitizedStderr
        }
        catch {
            $diagnosticError = Protect-FinviaDiagnosticText -Text $_.Exception.Message -SecretsToRedact $SecretsToRedact
            $diagnosticErrors.Add("stderr capture failed: $diagnosticError")
            Write-Warning "Diagnostic stderr capture failed for '$StderrLogPath': $diagnosticError"
        }
    }

    return [pscustomobject]@{
        ExitCode               = $exitCode
        StandardOutput         = $stdout
        StandardError          = $stderr
        DiagnosticCaptureError = $diagnosticErrors -join '; '
    }
}
