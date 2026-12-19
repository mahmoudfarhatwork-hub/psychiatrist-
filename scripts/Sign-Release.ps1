[CmdletBinding()]
param(
    [ValidateSet("Binaries", "Installer", "All")]
    [string]$Phase = "All",
    [string]$PublishDirectory = "publish/windows-x64",
    [string]$InstallerPath = "installer/out/PsychiatricClinic-Setup.exe",
    [string]$OutputPath = "artifacts/compliance/signature-status.json"
)
$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $repoRoot

function Write-SignatureStatus {
    param([hashtable]$Status)
    $fullOutput = Join-Path $repoRoot $OutputPath
    New-Item -ItemType Directory -Path (Split-Path -Parent $fullOutput) -Force | Out-Null
    $Status | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $fullOutput -Encoding utf8
}

$pfxBase64 = $env:WINDOWS_CODESIGN_PFX_BASE64
$pfxPassword = $env:WINDOWS_CODESIGN_PFX_PASSWORD
if ([string]::IsNullOrWhiteSpace($pfxBase64) -and [string]::IsNullOrWhiteSpace($pfxPassword)) {
    Write-SignatureStatus @{
        schemaVersion = 1
        status = "not_configured"
        signed = $false
        phase = $Phase
        reason = "No Windows code-signing secrets were supplied to this workflow run."
        files = @()
        generatedAtUtc = [DateTime]::UtcNow.ToString("o")
    }
    Write-Host "Code signing skipped: certificate secrets are not configured. This build remains unsigned."
    exit 0
}
if ([string]::IsNullOrWhiteSpace($pfxBase64) -or [string]::IsNullOrWhiteSpace($pfxPassword)) {
    throw "Both WINDOWS_CODESIGN_PFX_BASE64 and WINDOWS_CODESIGN_PFX_PASSWORD must be configured together."
}

$publish = Join-Path $repoRoot $PublishDirectory
$installer = Join-Path $repoRoot $InstallerPath
if ($Phase -eq "Binaries") {
    $targets = @((Join-Path $publish "PsychiatricClinic.exe"), (Join-Path $publish "sqlcipher.dll"))
}
elseif ($Phase -eq "Installer") {
    $targets = @($installer)
}
else {
    $targets = @((Join-Path $publish "PsychiatricClinic.exe"), (Join-Path $publish "sqlcipher.dll"), $installer)
}
foreach ($target in $targets) {
    if (-not (Test-Path -LiteralPath $target -PathType Leaf)) {
        throw "A required signing target is missing: $target"
    }
}

$previousFiles = @()
if ($Phase -eq "Installer") {
    $previousStatusPath = Join-Path $repoRoot $OutputPath
    if (-not (Test-Path -LiteralPath $previousStatusPath -PathType Leaf)) {
        throw "The binary signing status is missing; the installer must be built only after signing the application binaries."
    }
    $previousStatus = Get-Content -LiteralPath $previousStatusPath -Raw | ConvertFrom-Json
    if ($previousStatus.status -ne "binaries_signed" -or -not $previousStatus.signed) {
        throw "The application binaries have not been successfully signed. Refusing to sign the installer."
    }
    $previousFiles = @($previousStatus.files)
    $previousNames = @($previousFiles | ForEach-Object { $_.file })
    if (-not ($previousNames -contains "PsychiatricClinic.exe") -or -not ($previousNames -contains "sqlcipher.dll")) {
        throw "The previous signature report does not contain both required signed binaries."
    }
}

$programFilesX86 = [Environment]::GetFolderPath("ProgramFilesX86")
$toolPattern = Join-Path $programFilesX86 "Windows Kits\10\bin\*\x64\signtool.exe"
$toolCandidates = @(Get-ChildItem -Path $toolPattern -File -ErrorAction SilentlyContinue |
    Sort-Object { try { [version]$_.Directory.Parent.Name } catch { [version]"0.0" } } -Descending)
if ($toolCandidates.Count -eq 0) { throw "Windows SDK SignTool was not found on this runner." }
$signTool = $toolCandidates[0].FullName

if ($Phase -eq "Installer") {
    foreach ($entry in $previousFiles) {
        $binaryPath = switch ([string]$entry.file) {
            "PsychiatricClinic.exe" { Join-Path $publish "PsychiatricClinic.exe" }
            "sqlcipher.dll" { Join-Path $publish "sqlcipher.dll" }
            default { throw "Unexpected file in the previous binary signature report: $($entry.file)" }
        }
        if (-not (Test-Path -LiteralPath $binaryPath -PathType Leaf)) {
            throw "A previously signed binary is missing before installer creation: $binaryPath"
        }
        $currentHash = (Get-FileHash -LiteralPath $binaryPath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ([string]::IsNullOrWhiteSpace($entry.sha256) -or $currentHash -ne $entry.sha256.ToLowerInvariant()) {
            throw "The binary changed after signing; refusing to package it: $([IO.Path]::GetFileName($binaryPath))"
        }
        & $signTool verify /pa /all /v $binaryPath
        if ($LASTEXITCODE -ne 0) {
            throw "The previously signed binary no longer verifies: $([IO.Path]::GetFileName($binaryPath))"
        }
    }
}
$tempPfx = Join-Path ([IO.Path]::GetTempPath()) ("clinic-codesign-" + [guid]::NewGuid().ToString("N") + ".pfx")
$importedThumbprint = $null
$results = @($previousFiles)

try {
    $pfxBytes = [Convert]::FromBase64String($pfxBase64)
    [IO.File]::WriteAllBytes($tempPfx, $pfxBytes)
    [Array]::Clear($pfxBytes, 0, $pfxBytes.Length)
    $securePassword = ConvertTo-SecureString -String $pfxPassword -AsPlainText -Force
    $imported = @(Import-PfxCertificate -FilePath $tempPfx -CertStoreLocation "Cert:\CurrentUser\My" -Password $securePassword)
    $certificates = @($imported | Where-Object { $_.HasPrivateKey })
    if ($certificates.Count -ne 1) { throw "The PFX must contain exactly one certificate with a private key." }
    $importedThumbprint = $certificates[0].Thumbprint
    $certificate = Get-ChildItem -LiteralPath "Cert:\CurrentUser\My\$importedThumbprint"
    if ($Phase -eq "Installer" -and $previousStatus.certificateThumbprint -ne $certificate.Thumbprint) {
        throw "The installer signing certificate differs from the one used for the application binaries."
    }

    $now = [DateTime]::Now
    if ($now -lt $certificate.NotBefore -or $now -gt $certificate.NotAfter) { throw "The code-signing certificate is outside its validity period." }
    $hasCodeSigningEku = @($certificate.EnhancedKeyUsageList | Where-Object { $_.ObjectId.Value -eq "1.3.6.1.5.5.7.3.3" }).Count -gt 0
    if (-not $hasCodeSigningEku) { throw "The certificate does not contain the Code Signing EKU." }
    if (-not [string]::IsNullOrWhiteSpace($env:WINDOWS_CODESIGN_EXPECTED_SUBJECT) -and
        $certificate.Subject -notlike "*$($env:WINDOWS_CODESIGN_EXPECTED_SUBJECT)*") {
        throw "The certificate subject does not match WINDOWS_CODESIGN_EXPECTED_SUBJECT."
    }
    if ($certificate.Subject -eq $certificate.Issuer) { throw "A self-signed certificate is not accepted for release signing." }

    $chain = [System.Security.Cryptography.X509Certificates.X509Chain]::new()
    try {
        $chain.ChainPolicy.RevocationMode = [System.Security.Cryptography.X509Certificates.X509RevocationMode]::Online
        $chain.ChainPolicy.RevocationFlag = [System.Security.Cryptography.X509Certificates.X509RevocationFlag]::ExcludeRoot
        $chain.ChainPolicy.UrlRetrievalTimeout = [TimeSpan]::FromSeconds(20)
        if (-not $chain.Build($certificate)) {
            $chainStatus = ($chain.ChainStatus | ForEach-Object { "$($_.Status): $($_.StatusInformation.Trim())" }) -join "; "
            throw "The code-signing certificate chain did not validate: $chainStatus"
        }
    }
    finally { $chain.Dispose() }

    foreach ($target in $targets) {
        $signArgs = @("sign", "/sha1", $importedThumbprint, "/s", "My", "/fd", "SHA256",
            "/tr", "https://timestamp.digicert.com", "/td", "SHA256", $target)
        & $signTool @signArgs
        if ($LASTEXITCODE -ne 0) { throw "SignTool failed to sign '$([IO.Path]::GetFileName($target))' with exit code $LASTEXITCODE." }
        & $signTool verify /pa /all /v $target
        if ($LASTEXITCODE -ne 0) { throw "SignTool could not verify '$([IO.Path]::GetFileName($target))' with exit code $LASTEXITCODE." }
        $results += [ordered]@{
            file = [IO.Path]::GetFileName($target)
            signed = $true
            sha256 = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()
            verifiedWithSignTool = $true
        }
    }

    if ($Phase -eq "Binaries") { $finalStatus = "binaries_signed" } else { $finalStatus = "signed" }
    Write-SignatureStatus @{
        schemaVersion = 1
        status = $finalStatus
        signed = $true
        phase = $Phase
        certificateSubject = $certificate.Subject
        certificateIssuer = $certificate.Issuer
        certificateThumbprint = $certificate.Thumbprint
        certificateNotAfter = $certificate.NotAfter.ToUniversalTime().ToString("o")
        timestampAuthority = "https://timestamp.digicert.com"
        verificationPolicy = "Authenticode /pa with Windows chain validation and online revocation check"
        files = $results
        generatedAtUtc = [DateTime]::UtcNow.ToString("o")
    }
    Write-Host "The requested release signing phase completed and all signatures were verified."
}
finally {
    if (Test-Path -LiteralPath $tempPfx) { Remove-Item -LiteralPath $tempPfx -Force }
    if ($importedThumbprint) { Remove-Item -LiteralPath "Cert:\CurrentUser\My\$importedThumbprint" -Force -ErrorAction SilentlyContinue }
    $pfxBase64 = $null
    $pfxPassword = $null
}
