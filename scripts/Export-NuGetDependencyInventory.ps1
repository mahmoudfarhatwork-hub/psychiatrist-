[CmdletBinding()]
param(
    [string]$SolutionPath,
    [string]$OutputPath,
    [string]$VulnerabilityOutputPath
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path

if ([string]::IsNullOrWhiteSpace($SolutionPath)) {
    $solutions = @(
        Get-ChildItem -Path $repoRoot -Filter "*.sln" -File -Recurse |
        Where-Object { $_.FullName -notmatch "[\\\\/](bin|obj)[\\\\/]" }
    )
    if ($solutions.Count -ne 1) {
        throw "Expected exactly one solution under '$repoRoot'; found $($solutions.Count). Pass -SolutionPath explicitly."
    }
    $SolutionPath = $solutions[0].FullName
}
elseif (-not [System.IO.Path]::IsPathRooted($SolutionPath)) {
    $SolutionPath = Join-Path $repoRoot $SolutionPath
}

if (-not (Test-Path -LiteralPath $SolutionPath -PathType Leaf)) {
    throw "Solution file not found: $SolutionPath"
}
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $repoRoot "artifacts/compliance/nuget-dependency-inventory.json"
}
elseif (-not [System.IO.Path]::IsPathRooted($OutputPath)) {
    $OutputPath = Join-Path $repoRoot $OutputPath
}
if ([string]::IsNullOrWhiteSpace($VulnerabilityOutputPath)) {
    $VulnerabilityOutputPath = Join-Path $repoRoot "artifacts/compliance/nuget-vulnerability-audit.json"
}
elseif (-not [System.IO.Path]::IsPathRooted($VulnerabilityOutputPath)) {
    $VulnerabilityOutputPath = Join-Path $repoRoot $VulnerabilityOutputPath
}

$dotnetVersionText = (& dotnet --version).Trim()
if ($LASTEXITCODE -ne 0) { throw "Unable to read the installed .NET SDK version." }
try { $dotnetVersion = [version]($dotnetVersionText -replace "-.*$", "") }
catch { throw "Unrecognized .NET SDK version: $dotnetVersionText" }
if ($dotnetVersion.Major -lt 10) {
    throw "This script expects the .NET 10 SDK because it uses 'dotnet package list'. Found $dotnetVersionText."
}

foreach ($destination in @($OutputPath, $VulnerabilityOutputPath)) {
    $directory = Split-Path -Parent $destination
    if (-not [string]::IsNullOrWhiteSpace($directory)) {
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
    }
}

function Export-PackageList {
    param(
        [string[]]$ExtraArguments,
        [string]$Destination,
        [string]$Description
    )
    $arguments = @(
        "package", "list",
        "--project", $SolutionPath,
        "--include-transitive",
        "--format", "json",
        "--output-version", "1",
        "--verbosity", "quiet"
    ) + $ExtraArguments

    $jsonLines = & dotnet @arguments
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        throw "dotnet package list ($Description) failed with exit code $exitCode. No output was accepted."
    }

    $jsonText = ($jsonLines -join [Environment]::NewLine).Trim()
    if ([string]::IsNullOrWhiteSpace($jsonText)) {
        throw "dotnet package list ($Description) returned empty output."
    }
    try {
        $document = $jsonText | ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        throw "dotnet package list ($Description) did not return valid JSON. No output was accepted."
    }
    if ($null -eq $document.projects) {
        throw "dotnet package list ($Description) did not include the expected projects collection."
    }

    [System.IO.File]::WriteAllText(
        $Destination,
        $jsonText + [Environment]::NewLine,
        [System.Text.UTF8Encoding]::new($false)
    )
    return $document
}

# Export the full direct + transitive graph separately from the vulnerability filter.
$fullInventory = Export-PackageList -ExtraArguments @() -Destination $OutputPath -Description "full dependency inventory"
$vulnerabilityAudit = Export-PackageList -ExtraArguments @("--vulnerable") -Destination $VulnerabilityOutputPath -Description "vulnerability audit"

$projectCount = @($fullInventory.projects).Count
$vulnerableProjectCount = @($vulnerabilityAudit.projects).Count
Write-Output "Full direct/transitive NuGet inventory written to: $OutputPath"
Write-Output "Vulnerability-filtered NuGet audit written to: $VulnerabilityOutputPath"
Write-Output "Projects inspected: $projectCount; projects returned by vulnerability filter: $vulnerableProjectCount"
Write-Output "SDK: $dotnetVersionText"
Write-Output "Source solution: $SolutionPath"
