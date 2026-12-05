#requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ResultsDirectory)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$floors = [ordered]@{
    'Finvia.Kernel' = 80
    'Finvia.Modules.Platform' = 80
    'Finvia.Modules.Security' = 80
    'Finvia.Persistence' = 70
    'Finvia.Modules.Platform.Infrastructure.PingCommandHandler' = 90
}
$handler = 'Finvia.Modules.Platform.Infrastructure.PingCommandHandler'
$coverage = @{}
foreach ($scope in $floors.Keys) {
    $coverage[$scope] = [Collections.Generic.Dictionary[string, bool]]::new([StringComparer]::Ordinal)
}

$reports = @(Get-ChildItem -LiteralPath $ResultsDirectory -Filter 'coverage.cobertura.xml' -File -Recurse)
if ($reports.Count -eq 0) { throw 'No Cobertura coverage reports were generated.' }

$settings = [Xml.XmlReaderSettings]::new()
$settings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
$settings.XmlResolver = $null
foreach ($report in $reports) {
    $xml = [Xml.XmlDocument]::new()
    $xml.XmlResolver = $null
    $reader = [Xml.XmlReader]::Create($report.FullName, $settings)
    try { $xml.Load($reader) }
    finally { $reader.Dispose() }
    if ($xml.DocumentElement.Name -cne 'coverage') { throw 'Invalid Cobertura coverage document.' }

    foreach ($package in $xml.SelectNodes('/coverage/packages/package')) {
        $assembly = $package.GetAttribute('name')
        if ($assembly -cnotin $floors.Keys -or $assembly -ceq $handler) { continue }
        foreach ($class in $package.SelectNodes('classes/class')) {
            $filename = $class.GetAttribute('filename').Replace('\', '/')
            if ([string]::IsNullOrWhiteSpace($filename)) { throw 'Coverage report is missing a source filename.' }
            $scopes = @($assembly)
            if ($assembly -ceq 'Finvia.Modules.Platform' -and $class.GetAttribute('name') -ceq $handler) {
                $scopes += $handler
            }
            foreach ($line in $class.SelectNodes('lines/line')) {
                $number = $line.GetAttribute('number')
                $hits = $line.GetAttribute('hits')
                if ($number -cnotmatch '\A[1-9][0-9]*\z' -or $hits -cnotmatch '\A(0|[1-9][0-9]*)\z') {
                    throw 'Coverage report contains an invalid line number or hit count.'
                }
                $key = "$filename/$number"
                foreach ($scope in $scopes) {
                    $lines = $coverage[$scope]
                    $lines[$key] = ($hits -cne '0') -or ($lines.ContainsKey($key) -and $lines[$key])
                }
            }
        }
    }
}

$belowFloor = @()
foreach ($scope in $floors.Keys) {
    $lines = $coverage[$scope]
    $total = $lines.Count
    if ($total -eq 0) { throw "Coverage evidence is missing for '$scope'." }
    $covered = @($lines.Values | Where-Object { $_ }).Count
    $percent = (100.0 * $covered / $total).ToString('F2', [Globalization.CultureInfo]::InvariantCulture)
    $floor = $floors[$scope]
    Write-Output "$scope $covered/$total lines ($percent%) required=$floor%"
    if (100L * $covered -lt $floor * $total) { $belowFloor += $scope }
}
if ($belowFloor.Count -ne 0) { throw "M1 coverage is below the required floor for $($belowFloor -join ', ')." }
Write-Output 'FINVIA_M1_COVERAGE_PASSED'
