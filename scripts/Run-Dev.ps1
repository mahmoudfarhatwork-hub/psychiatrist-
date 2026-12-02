$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
dotnet run --project .\src\Clinic.Desktop\Clinic.Desktop.csproj
if ($LASTEXITCODE -ne 0) { throw 'Application exited with an error.' }
