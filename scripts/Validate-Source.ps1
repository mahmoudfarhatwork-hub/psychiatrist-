[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

Write-Host 'Checking required project files...'
$required = @(
  'PsychiatricClinic.sln',
  'src/Clinic.Desktop/App.xaml',
  'src/Clinic.Desktop/MainWindow.xaml',
  'src/Clinic.Infrastructure/Data/ClinicSchema.cs',
  'docs/IMPLEMENTATION_STATUS.md',
  'docs/TEST_PLAN.md'
)
foreach ($file in $required) {
  if (-not (Test-Path $file)) { throw "Missing required file: $file" }
}

Write-Host 'Parsing XAML and project XML...'
[xml]$null = Get-Content 'src/Clinic.Desktop/App.xaml' -Raw
Get-ChildItem -Path . -Recurse -Include *.xaml,*.csproj | ForEach-Object {
  try { [xml]$null = Get-Content $_.FullName -Raw }
  catch { throw "Invalid XML: $($_.FullName): $($_.Exception.Message)" }
}

Write-Host 'Checking C# / XAML event handler pairs...'
$xamlFiles = Get-ChildItem 'src/Clinic.Desktop' -Recurse -Filter *.xaml | Where-Object { $_.Name -ne 'App.xaml' }
foreach ($xaml in $xamlFiles) {
  $codeBehind = "$($xaml.FullName).cs"
  if (-not (Test-Path $codeBehind)) { throw "Missing code-behind: $codeBehind" }
  $xamlText = Get-Content $xaml.FullName -Raw
  $codeText = Get-Content $codeBehind -Raw
  $handlers = [regex]::Matches($xamlText, '(?:Click|TextChanged|SelectionChanged|KeyDown|Loaded|Closed)="([A-Za-z_][A-Za-z0-9_]*)"') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique
  foreach ($handler in $handlers) {
    if ($codeText -notmatch "\b$([regex]::Escape($handler))\s*\(") {
      throw "Missing handler '$handler' in $codeBehind"
    }
  }
}

$python = Get-Command python -ErrorAction SilentlyContinue
if ($python) {
  python .\scripts\validate_source.py
  if ($LASTEXITCODE -ne 0) { throw 'Offline source/schema validation failed.' }
} else {
  Write-Warning 'Python was not found; SQLite schema smoke checks were skipped.'
}

Write-Host 'Static source validation passed. This does not replace dotnet build, automated tests, or Windows runtime tests.' -ForegroundColor Green
