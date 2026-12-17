[CmdletBinding()]
param(
    [string]$SolutionPath,
    [string]$OutputPath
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
    $OutputPath = Join-Path $repoRoot "artifacts/nuget-dependency-inventory.json"
}
elseif (-not [System.IO.Path]::IsPathRooted($OutputPath)) {
    $OutputPath = Join-Path $repoRoot $OutputPath
}

$dotnetVersionText = (& dotnet --version).Trim()
if ($LASTEXITCODE -ne 0) {
    throw "Unable to read the installed .NET SDK version."
}

try {
    $dotnetVersion = [version]($dotnetVersionText -replace "-.*$", "")
}
catch {
    throw "Unrecognized .NET SDK version: $dotnetVersionText"
}

if ($dotnetVersion.Major -lt 10) {
    throw "This script expects the .NET 10 SDK because it uses 'dotnet package list'. Found $dotnetVersionText."
}

$outputDirectory = Split-Path -Parent $OutputPath
if (-not [string]::IsNullOrWhiteSpace($outputDirectory)) {
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
}

$arguments = @(
    "package", "list",
    "--project", $SolutionPath,
    "--include-transitive",
    "--vulnerable",
    "--format", "json",
    "--output-version", "1",
    "--verbosity", "quiet"
)

$jsonLines = & dotnet @arguments
$exitCode = $LASTEXITCODE
if ($exitCode -ne 0) {
    throw "dotnet package list failed with exit code $exitCode. No inventory was accepted."
}

$jsonText = ($jsonLines -join [Environment]::NewLine).Trim()
if ([string]::IsNullOrWhiteSpace($jsonText)) {
    throw "The package inventory command returned empty output."
}

try {
    $null = $jsonText | ConvertFrom-Json -ErrorAction Stop
}
catch {
    throw "The package inventory output was not valid JSON. No file was written."
}

[System.IO.File]::WriteAllText(
    $OutputPath,
    $jsonText + [Environment]::NewLine,
    [System.Text.UTF8Encoding]::new($false)
)

Write-Output "NuGet dependency inventory written to: $OutputPath"
Write-Output "SDK: $dotnetVersionText"
Write-Output "Source solution: $SolutionPath"
