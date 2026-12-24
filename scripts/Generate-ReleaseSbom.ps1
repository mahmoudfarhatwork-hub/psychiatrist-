[CmdletBinding()]
param(
    [string]$SolutionPath = "PsychiatricClinic.sln",
    [string]$PublishDirectory = "publish/windows-x64",
    [string]$InstallerPath = "installer/out/PsychiatricClinic-Setup.exe",
    [string]$Version = "0.5.4"
)
$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $repoRoot
$sbomDirectory = Join-Path $repoRoot "artifacts/sbom"
$complianceDirectory = Join-Path $repoRoot "artifacts/compliance"
$publish = Join-Path $repoRoot $PublishDirectory
$installer = Join-Path $repoRoot $InstallerPath
New-Item -ItemType Directory -Path $sbomDirectory, $complianceDirectory -Force | Out-Null

foreach ($required in @(
    (Join-Path $publish "PsychiatricClinic.exe"),
    (Join-Path $publish "sqlcipher.dll"),
    (Join-Path $publish "NATIVE-DEPENDENCIES.tsv"),
    $installer
)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) { throw "Release SBOM input is missing: $required" }
}

$toolManifest = Join-Path $repoRoot ".config/dotnet-tools.json"
if (-not (Test-Path -LiteralPath $toolManifest)) { throw "The pinned local CycloneDX tool manifest is missing." }
dotnet tool restore
if ($LASTEXITCODE -ne 0) { throw "Unable to restore the pinned CycloneDX .NET tool." }

$sourceBom = Join-Path $sbomDirectory "source-dependencies.cdx.json"
$generatorArguments = @(
    $SolutionPath,
    "--output", $sbomDirectory,
    "--filename", "source-dependencies.cdx.json",
    "--exclude-test-projects",
    "--disable-package-restore",
    "--set-name", "Psychiatric Clinic",
    "--set-version", $Version,
    "--spec-version", "1.6",
    "--output-format", "Json"
)
dotnet tool run dotnet-CycloneDX -- @generatorArguments
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $sourceBom)) { throw "CycloneDX .NET dependency collection failed." }

$cliVersion = "0.33.1"
$cliExpectedSha256 = "9b360974c41a5d612eb026fb5e3bb1fa28e08865f7a4f915665b8bc94bd3bc31"
$cliPath = Join-Path $sbomDirectory "cyclonedx-cli.exe"
$cliUri = "https://github.com/CycloneDX/cyclonedx-cli/releases/download/v$cliVersion/cyclonedx-win-x64.exe"
Invoke-WebRequest -Uri $cliUri -OutFile $cliPath
$cliActualSha256 = (Get-FileHash -LiteralPath $cliPath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($cliActualSha256 -ne $cliExpectedSha256) { throw "CycloneDX CLI checksum mismatch. Downloaded tool was rejected." }

function Invoke-CycloneDxCli {
    param([string[]]$Arguments)
    & $cliPath @Arguments
    if ($LASTEXITCODE -ne 0) { throw "CycloneDX CLI failed: $($Arguments -join ' ') (exit $LASTEXITCODE)." }
}

$withPublishFiles = Join-Path $sbomDirectory "with-publish-files.cdx.json"
Invoke-CycloneDxCli @("add", "files", "--input-file", $sourceBom, "--output-file", $withPublishFiles,
    "--input-format", "json", "--output-format", "json", "--base-path", $publish)

$withInstallerFile = Join-Path $sbomDirectory "with-installer-file.cdx.json"
Invoke-CycloneDxCli @("add", "files", "--input-file", $withPublishFiles, "--output-file", $withInstallerFile,
    "--input-format", "json", "--output-format", "json", "--base-path", (Split-Path -Parent $installer),
    "--include", (Split-Path -Leaf $installer))

$bom = Get-Content -LiteralPath $withInstallerFile -Raw | ConvertFrom-Json
if ($bom.bomFormat -ne "CycloneDX" -or @($bom.components).Count -eq 0) { throw "Generated CycloneDX document has no valid components." }

# Record the self-contained .NET frameworks that are shipped with this application.
$runtimeConfigPath = Join-Path $publish "PsychiatricClinic.runtimeconfig.json"
if (-not (Test-Path -LiteralPath $runtimeConfigPath -PathType Leaf)) {
    throw "The self-contained publish runtime configuration is missing."
}
$runtimeConfig = Get-Content -LiteralPath $runtimeConfigPath -Raw | ConvertFrom-Json
$includedFrameworks = @($runtimeConfig.runtimeOptions.includedFrameworks)
if ($includedFrameworks.Count -lt 2) {
    throw "The self-contained publish did not declare the expected .NET and Windows Desktop frameworks."
}
foreach ($framework in $includedFrameworks) {
    if ($framework.name -notin @("Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App") -or
        [string]::IsNullOrWhiteSpace($framework.version)) {
        throw "An unrecognized or unversioned .NET runtime framework was found in runtimeconfig.json."
    }
    $bom.components += [PSCustomObject][ordered]@{
        type = "framework"
        "bom-ref" = "urn:clinic:dotnet-framework:$($framework.name)@$($framework.version)"
        name = $framework.name
        version = $framework.version
        scope = "required"
        licenses = @(@{ license = @{ id = "MIT" } })
        externalReferences = @(@{
            type = "website"
            url = "https://github.com/dotnet/runtime"
        })
        properties = @(
            @{ name = "clinic:license-evidence"; value = "THIRD_PARTY_LICENSES/DotNet/MIT.txt" },
            @{ name = "clinic:runtimeconfig"; value = "PsychiatricClinic.runtimeconfig.json" }
        )
    }
}

$nativeManifest = Join-Path $publish "NATIVE-DEPENDENCIES.tsv"
$tab = [char]9
$nativeRows = @(Import-Csv -LiteralPath $nativeManifest -Delimiter $tab)
foreach ($native in $nativeRows) {
    if ([string]::IsNullOrWhiteSpace($native.File) -or [string]::IsNullOrWhiteSpace($native.Package)) {
        throw "NATIVE-DEPENDENCIES.tsv contains an incomplete row."
    }
    $nativePath = Join-Path $publish $native.File
    if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) { throw "Native dependency listed in the manifest is not present in the release: $($native.File)" }

    $licenseText = if ([string]::IsNullOrWhiteSpace($native.Licenses)) { "UNKNOWN" } else { $native.Licenses.Trim() }
    $nativeVersion = if ([string]::IsNullOrWhiteSpace($native.Version)) { "UNKNOWN" } else { $native.Version }
    $nativeComponent = [ordered]@{
        type = "library"
        "bom-ref" = "urn:clinic:native:$([uri]::EscapeDataString($native.File))"
        name = "$($native.Package) [$($native.File)]"
        version = $nativeVersion
        scope = "required"
        hashes = @(@{ alg = "SHA-256"; content = (Get-FileHash -LiteralPath $nativePath -Algorithm SHA256).Hash.ToLowerInvariant() })
        licenses = @(@{ license = @{ name = $licenseText } })
        properties = @(
            @{ name = "clinic:native-file"; value = $native.File },
            @{ name = "clinic:license-source"; value = "MSYS2 package database; review the bundled original notice" }
        )
    }
    $nativeUri = $null
    if ([uri]::TryCreate($native.URL, [System.UriKind]::Absolute, [ref]$nativeUri) -and
        $nativeUri.Scheme -in @("http", "https")) {
        $nativeComponent.externalReferences = @(@{ type = "website"; url = $nativeUri.AbsoluteUri })
    }
    $bom.components += [PSCustomObject]$nativeComponent
}

$finalCycloneDx = Join-Path $sbomDirectory "psychiatric-clinic.cdx.json"
$bom | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $finalCycloneDx -Encoding utf8
Invoke-CycloneDxCli @("validate", "--input-file", $finalCycloneDx, "--input-format", "json", "--input-version", "v1_6", "--fail-on-errors")

$spdxOutput = Join-Path $sbomDirectory "psychiatric-clinic.spdx.json"
Invoke-CycloneDxCli @("convert", "--input-file", $finalCycloneDx, "--input-format", "json",
    "--output-file", $spdxOutput, "--output-format", "spdxjson")
$spdx = Get-Content -LiteralPath $spdxOutput -Raw | ConvertFrom-Json
if ($spdx.spdxVersion -ne "SPDX-2.3") { throw "SPDX conversion did not produce SPDX-2.3." }

# Every license-bearing library/framework component must have its corresponding license text
# packaged beside the actual Windows payload. Unknown identifiers or missing texts block the build.
$licenseRoot = Join-Path $publish "THIRD_PARTY_LICENSES"
$nugetLicenseDirectory = Join-Path $licenseRoot "NuGet"
$dotnetLicenseDirectory = Join-Path $licenseRoot "DotNet"
$opensslLicenseDirectory = Join-Path $licenseRoot "OpenSSL"
New-Item -ItemType Directory -Path $nugetLicenseDirectory, $dotnetLicenseDirectory, $opensslLicenseDirectory -Force | Out-Null

foreach ($file in @(
    @{ Source = (Join-Path $repoRoot "docs/licenses/MIT.txt"); Destination = (Join-Path $nugetLicenseDirectory "MIT.txt") },
    @{ Source = (Join-Path $repoRoot "docs/licenses/Apache-2.0.txt"); Destination = (Join-Path $nugetLicenseDirectory "Apache-2.0.txt") },
    @{ Source = (Join-Path $repoRoot "docs/licenses/MIT.txt"); Destination = (Join-Path $dotnetLicenseDirectory "MIT.txt") },
    @{ Source = (Join-Path $repoRoot "docs/licenses/Apache-2.0.txt"); Destination = (Join-Path $opensslLicenseDirectory "Apache-2.0.txt") }
)) {
    if (-not (Test-Path -LiteralPath $file.Source -PathType Leaf)) {
        throw "A canonical license text source is missing: $($file.Source)"
    }
    Copy-Item -LiteralPath $file.Source -Destination $file.Destination -Force
}
if (Test-Path -LiteralPath (Join-Path $publish "OPENSSL-APACHE-2.0.txt") -PathType Leaf) {
    Copy-Item -LiteralPath (Join-Path $publish "OPENSSL-APACHE-2.0.txt") -Destination (Join-Path $opensslLicenseDirectory "OPENSSL-APACHE-2.0.txt") -Force
}
if (-not (Test-Path -LiteralPath (Join-Path $publish "SQLCIPHER-LICENSE.txt") -PathType Leaf)) {
    throw "The original SQLCipher license text is missing from the release."
}

$licenseRows = foreach ($component in @($bom.components)) {
    if ($component.type -notin @("library", "framework")) { continue }
    $licenseValues = @()
    foreach ($entry in @($component.licenses)) {
        if ($entry.expression) { $licenseValues += [string]$entry.expression }
        elseif ($entry.license.id) { $licenseValues += [string]$entry.license.id }
        elseif ($entry.license.name) { $licenseValues += [string]$entry.license.name }
    }
    $licenseValue = ($licenseValues | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique) -join " OR "
    $missingMetadata = [string]::IsNullOrWhiteSpace($licenseValue) -or $licenseValue -match "^(UNKNOWN|UNSPECIFIED|NOASSERTION)$"
    $evidence = "UNMAPPED"
    $licenseIdentifier = if ($null -eq $licenseValue) { "" } else { $licenseValue.Trim() }
    if (-not $missingMetadata) {
        if ($component.type -eq "framework" -and $licenseIdentifier -match "^(MIT|spdx:MIT)$") {
            $evidence = "THIRD_PARTY_LICENSES/DotNet/MIT.txt"
        }
        elseif ($licenseIdentifier -match "^(MIT|spdx:MIT)$") {
            $evidence = "THIRD_PARTY_LICENSES/NuGet/MIT.txt"
        }
        elseif ($licenseIdentifier -match "Apache-2\.0") {
            if ($component.name -match "openssl") {
                $evidence = "THIRD_PARTY_LICENSES/OpenSSL/Apache-2.0.txt"
            }
            else {
                $evidence = "THIRD_PARTY_LICENSES/NuGet/Apache-2.0.txt"
            }
        }
        elseif ($licenseIdentifier -match "BSD-style" -or $component.name -match "SQLCipher Community Edition") {
            $evidence = "SQLCIPHER-LICENSE.txt"
        }
    }
    $evidencePath = Join-Path $publish $evidence
    $missingEvidence = $evidence -eq "UNMAPPED" -or -not (Test-Path -LiteralPath $evidencePath -PathType Leaf)
    $reviewStatus = if ($missingMetadata) {
        "BLOCKER: license metadata missing"
    }
    elseif ($missingEvidence) {
        "BLOCKER: corresponding license text is not bundled or mapped"
    }
    else {
        "REVIEW REQUIRED: license text bundled; legal obligations review not performed"
    }
    [PSCustomObject]@{
        Name = $component.name
        Version = $component.version
        Type = $component.type
        Scope = $component.scope
        License = if ($missingMetadata) { "NOASSERTION" } else { $licenseValue }
        LicenseEvidence = if ($missingEvidence) { "MISSING" } else { $evidence }
        ReviewStatus = $reviewStatus
        BomReference = $component.'bom-ref'
    }
}
$licenseCsv = Join-Path $complianceDirectory "LICENSE-REVIEW.csv"

$licenseRows | Sort-Object Name, Version | Export-Csv -LiteralPath $licenseCsv -NoTypeInformation -Encoding utf8
$missingLicenses = @($licenseRows | Where-Object { $_.ReviewStatus -like "BLOCKER:*" -and $_.License -eq "NOASSERTION" }).Count
$missingLicenseTexts = @($licenseRows | Where-Object { $_.ReviewStatus -like "BLOCKER:*" -and $_.License -ne "NOASSERTION" }).Count
$identifiedLicenses = @($licenseRows | Where-Object { $_.ReviewStatus -like "REVIEW REQUIRED:*" }).Count

$licenseMarkdown = @(
    "# Third-party license review",
    "",
    "**Release:** Psychiatric Clinic $Version",
    "**SBOM:** CycloneDX 1.6 and SPDX 2.3 generated from the release payload.",
    "**License-bearing libraries/frameworks reviewed:** $($licenseRows.Count)",
    "**Components with bundled license evidence:** $identifiedLicenses",
    "**Components with missing license metadata:** $missingLicenses",
    "**Components with missing/unmapped license text:** $missingLicenseTexts",
    "",
    "## Component-by-component evidence",
    ""
)
foreach ($row in ($licenseRows | Sort-Object Name, Version)) {
    $licenseMarkdown += "- $($row.Name) $($row.Version): $($row.License); evidence: $($row.LicenseEvidence); status: $($row.ReviewStatus)"
}
$licenseMarkdown += @(
    "",
    "## Important",
    "",
    "This is an automated metadata/evidence inventory, not legal advice or license approval. All identified license texts are included in the payload, but each component still requires review against its package notices, copyright attributions, modifications, and redistribution obligations.",
    "",
    "Build-time tools are documented separately. The Inno Setup licensing decision is recorded in THIRD_PARTY_NOTICES.md and INNO-SETUP-TOOLCHAIN.txt.",
    "",
    "## Outstanding blockers",
    ""
)
$missingRows = @($licenseRows | Where-Object { $_.ReviewStatus -like "BLOCKER:*" })
if ($missingRows.Count -eq 0) {
    $licenseMarkdown += "- No missing license metadata or license-text mappings were reported by this automated scan."
}
else {
    foreach ($row in $missingRows) { $licenseMarkdown += "- $($row.Name) $($row.Version): $($row.ReviewStatus)" }
}
$licenseMarkdownPath = Join-Path $complianceDirectory "LICENSE-REVIEW.md"
$licenseMarkdown | Set-Content -LiteralPath $licenseMarkdownPath -Encoding utf8

$noticeSource = Join-Path $repoRoot "docs/THIRD_PARTY_NOTICES.md"
$publishCompliance = Join-Path $publish "compliance"
New-Item -ItemType Directory -Path $publishCompliance -Force | Out-Null
Copy-Item -LiteralPath $noticeSource -Destination (Join-Path $publishCompliance "THIRD_PARTY_NOTICES.md") -Force
Copy-Item -LiteralPath $licenseCsv -Destination $publishCompliance -Force
Copy-Item -LiteralPath $licenseMarkdownPath -Destination $publishCompliance -Force
Copy-Item -LiteralPath $finalCycloneDx -Destination $publishCompliance -Force
Copy-Item -LiteralPath $spdxOutput -Destination $publishCompliance -Force
foreach ($inventoryName in @("nuget-dependency-inventory.json", "nuget-vulnerability-audit.json")) {
    $inventoryPath = Join-Path $complianceDirectory $inventoryName
    if (-not (Test-Path -LiteralPath $inventoryPath -PathType Leaf)) {
        throw "NuGet inventory evidence is missing: $inventoryName"
    }
    Copy-Item -LiteralPath $inventoryPath -Destination $publishCompliance -Force
}

Write-Host "CycloneDX and SPDX SBOMs generated and validated."
Write-Host "License-bearing libraries/frameworks: $($licenseRows.Count); bundled license evidence: $identifiedLicenses; missing metadata: $missingLicenses; missing license texts: $missingLicenseTexts."
Write-Host "Legal review remains required even when metadata and original license texts are present."
if ($missingLicenses -gt 0 -or $missingLicenseTexts -gt 0) {
    throw "Release license review contains unresolved metadata or license-text blockers."
}
Remove-Item -LiteralPath @($sourceBom, $withPublishFiles, $withInstallerFile, $cliPath) -Force -ErrorAction SilentlyContinue
