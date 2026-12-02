[CmdletBinding()]
param([switch]$CompileOnly)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$python = Get-Command python -ErrorAction SilentlyContinue
if ($python) {
  Write-Host 'Running offline source/schema validation...'
  python .\scripts\validate_source.py
  if ($LASTEXITCODE -ne 0) { throw 'Offline source/schema validation failed.' }
} else {
  Write-Warning 'Python was not found; skipping optional scripts/validate_source.py checks.'
}

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) { throw '.NET 10 SDK was not found. Install the .NET 10 SDK on Windows, then rerun this script.' }
$version = (& dotnet --version).Trim()
if (-not $version.StartsWith('10.')) { throw "This solution targets .NET 10; found SDK $version." }

Write-Host 'Restoring packages...'
dotnet restore .\PsychiatricClinic.sln
if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed.' }

Write-Host 'Building Release...'
dotnet build .\PsychiatricClinic.sln -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }

Write-Host 'Running tests...'
dotnet test .\PsychiatricClinic.sln -c Release --no-build
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }

if ($CompileOnly) {
  Write-Host 'Compile-only mode: SQLCipher native runtime and full Windows runtime smoke tests have not been checked.'
  exit 0
}

$nativeDirectory = Join-Path $root 'Native\SQLCipher'
$sqlcipherDll = Join-Path $nativeDirectory 'sqlcipher.dll'
if (-not (Test-Path $sqlcipherDll)) {
  throw 'Official SQLCipher Windows native runtime sqlcipher.dll is missing. Do not substitute sqlite3.dll or ordinary SQLite. See Native/SQLCipher/README.md.'
}

$out = Join-Path $root 'artifacts\publish'
New-Item -ItemType Directory -Force -Path $out | Out-Null
dotnet publish .\src\Clinic.Desktop\Clinic.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $out
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

# Copy every native runtime sidecar staged from the exact licensed SQLCipher package.
Get-ChildItem -Path $nativeDirectory -File | Where-Object { $_.Name -ne 'README.md' } | ForEach-Object {
  Copy-Item $_.FullName -Destination $out -Force
}
Write-Host "Publish created: $out"
Write-Warning 'This is not an installer. Run the Windows encryption and recovery acceptance tests before using real records.'
