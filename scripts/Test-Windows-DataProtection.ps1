[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$DataDirectory,
    [Parameter(Mandatory = $true)]
    [string]$ReportPath
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
if ($env:GITHUB_ACTIONS -ne "true") {
    throw "Safety guard: this audit may run only on the disposable GitHub Actions runner."
}

$script:Checks = @()
$startedUtc = [DateTime]::UtcNow
$dataRoot = [IO.Path]::GetFullPath($DataDirectory)
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$currentSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$broadSids = @(
    "S-1-1-0",       # Everyone
    "S-1-5-11",      # Authenticated Users
    "S-1-5-32-545",  # BUILTIN\Users
    "S-1-5-4",       # INTERACTIVE
    "S-1-5-2"        # NETWORK
)
$exposureMask = [int](
    [Security.AccessControl.FileSystemRights]::ReadData -bor
    [Security.AccessControl.FileSystemRights]::WriteData -bor
    [Security.AccessControl.FileSystemRights]::AppendData -bor
    [Security.AccessControl.FileSystemRights]::ReadAndExecute -bor
    [Security.AccessControl.FileSystemRights]::Modify -bor
    [Security.AccessControl.FileSystemRights]::FullControl -bor
    [Security.AccessControl.FileSystemRights]::Delete -bor
    [Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles -bor
    [Security.AccessControl.FileSystemRights]::ChangePermissions -bor
    [Security.AccessControl.FileSystemRights]::TakeOwnership
)

function Add-Check {
    param(
        [string]$Id,
        [ValidateSet("passed", "failed", "warning", "blocked")]
        [string]$Status,
        [string]$Details
    )
    $entry = [pscustomobject]@{
        id = $Id
        status = $Status
        details = $Details
        timestampUtc = [DateTime]::UtcNow.ToString("o")
    }
    $script:Checks = @($script:Checks) + @($entry)
    Write-Host ("[{0}] {1}: {2}" -f $Status, $Id, $Details)
}

function Resolve-Sid {
    param($IdentityReference)
    if ($IdentityReference -is [Security.Principal.SecurityIdentifier]) {
        return $IdentityReference.Value
    }
    try {
        return ([Security.Principal.NTAccount]::new([string]$IdentityReference)).Translate(
            [Security.Principal.SecurityIdentifier]).Value
    }
    catch {
        return [string]$IdentityReference
    }
}

function Test-ContainsSyntheticMarker {
    param([string]$Path)
    $item = Get-Item -LiteralPath $Path
    if ($item.Length -gt 268435456) {
        throw "Refusing to load a file larger than 256 MB into the audit process: $($item.Name)"
    }

    $bytes = [IO.File]::ReadAllBytes($Path)
    try {
        $utf8 = [Text.Encoding]::UTF8.GetString($bytes)
        $utf16 = [Text.Encoding]::Unicode.GetString($bytes)
        $markers = @(
            "Synthetic UI Sandbox Patient",
            "Synthetic UI Sandbox Patient Edited",
            "Synthetic UI sandbox clinical-history entry",
            "Synthetic UI sandbox expense",
            "Synthetic-WAL-Plaintext-Leak-Marker-Not-Real-Patient"
        )
        foreach ($marker in $markers) {
            if ($utf8.IndexOf($marker, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or
                $utf16.IndexOf($marker, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                return $true
            }
        }
        return $false
    }
    finally {
        [Array]::Clear($bytes, 0, $bytes.Length)
    }
}

function Get-FileItems {
    param([string]$Root)
    if (-not (Test-Path -LiteralPath $Root -PathType Container)) {
        return
    }
    Get-ChildItem -LiteralPath $Root -Force -File -Recurse -ErrorAction SilentlyContinue
}

function Get-DirectoryItems {
    param([string]$Root)
    if (-not (Test-Path -LiteralPath $Root -PathType Container)) {
        return
    }
    Get-ChildItem -LiteralPath $Root -Force -Directory -Recurse -ErrorAction SilentlyContinue
}

# 1. The app-data directory is expected to exist here: this audit is invoked
# inside the UI sandbox before its finally block removes the synthetic profile.
if (-not (Test-Path -LiteralPath $dataRoot -PathType Container)) {
    Add-Check "DATA-ROOT" "failed" "Application data directory is missing before sandbox cleanup."
}
else {
    Add-Check "DATA-ROOT" "passed" "Application data directory exists before synthetic profile cleanup."

    # 2. Inspect owner and allow ACEs on every existing file and directory.
    try {
        $children = @(Get-ChildItem -LiteralPath $dataRoot -Force -Recurse -ErrorAction Stop)
        $aclTargets = @($dataRoot) + @($children | ForEach-Object { $_.FullName })
        $aclFindings = @()
        foreach ($target in $aclTargets) {
            try {
                $acl = Get-Acl -LiteralPath $target
                if ([string]::Equals($target, $dataRoot, [StringComparison]::OrdinalIgnoreCase)) {
                    $ownerSid = Resolve-Sid $acl.Owner
                    if ($ownerSid -ne $currentSid) {
                        $aclFindings += "Data root owner SID differs from the current Windows user."
                    }
                    if (-not $acl.AreAccessRulesProtected) {
                        $aclFindings += "Data root DACL is not protected from inherited parent permissions."
                    }
                }

                # Descendant files may safely inherit from this protected root DACL.
                # Verify effective allow entries on every item instead of requiring each
                # new SQLite/backup file to carry a redundant protected-DACL flag.
                foreach ($rule in $acl.Access) {
                    if ($rule.AccessControlType -ne [Security.AccessControl.AccessControlType]::Allow) { continue }
                    $sid = Resolve-Sid $rule.IdentityReference
                    if ($broadSids -contains $sid) {
                        $rights = [int]$rule.FileSystemRights
                        if (($rights -band $exposureMask) -ne 0) {
                            $aclFindings += ("{0} grants broad principal {1} {2}" -f
                                [IO.Path]::GetFileName($target), $sid, $rule.FileSystemRights)
                        }
                    }
                }
            }
            catch {
                $aclFindings += ("ACL read failed for {0}: {1}" -f
                    [IO.Path]::GetFileName($target), $_.Exception.GetType().Name)
            }
        }

        if ($aclFindings.Count -eq 0) {
            Add-Check "WINDOWS-ACL" "passed" "Data root DACL is protected and owned by the current user; every descendant and existing file was checked for broad data-access and ACL-control allow ACEs. Safe inheritance from the protected root is permitted."
        }
        else {
            Add-Check "WINDOWS-ACL" "failed" ($aclFindings -join " | ")
        }
    }
    catch {
        Add-Check "WINDOWS-ACL" "failed" ("Unable to enumerate data tree for ACL inspection: " + $_.Exception.Message)
    }

    # 3. Search the encrypted database and any existing SQLite sidecars.
    $databasePath = Join-Path $dataRoot "clinic.db"
    $sidecarPaths = @(
        $databasePath,
        "$databasePath-wal",
        "$databasePath-shm",
        "$databasePath-journal"
    )
    $sidecarNames = @()
    $plaintextFindings = @()
    foreach ($path in $sidecarPaths) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        $item = Get-Item -LiteralPath $path
        $sidecarNames += ("{0}={1} bytes" -f $item.Name, $item.Length)
        if (Test-ContainsSyntheticMarker -Path $path) {
            $plaintextFindings += $item.Name
        }
        if ([string]::Equals($item.Name, "clinic.db", [StringComparison]::OrdinalIgnoreCase)) {
            $stream = [IO.File]::OpenRead($path)
            try {
                $header = New-Object byte[] 16
                $read = $stream.Read($header, 0, $header.Length)
                $headerText = [Text.Encoding]::ASCII.GetString($header, 0, $read)
                if ($headerText.StartsWith("SQLite format 3", [StringComparison]::Ordinal)) {
                    $plaintextFindings += "clinic.db has a plaintext SQLite header"
                }
            }
            finally {
                $stream.Dispose()
            }
        }
    }

    if ($plaintextFindings.Count -eq 0) {
        Add-Check "SQLITE-SIDECARS" "passed" ("No synthetic patient/clinical/finance marker or plaintext SQLite header was found. Existing files: " + ($sidecarNames -join ", "))
    }
    else {
        Add-Check "SQLITE-SIDECARS" "failed" ("Plaintext marker/header detected in: " + ($plaintextFindings -join ", "))
    }

    # 4. Check failed/abandoned atomic writes and staging directories.
    $allFiles = @(Get-FileItems -Root $dataRoot)
    $transientFiles = @($allFiles | Where-Object { $_.Name -match "\.(tmp|partial)$" })
    $allDirectories = @(Get-DirectoryItems -Root $dataRoot)
    $restoreStaging = @($allDirectories | Where-Object { $_.Name -like ".restore-*" })
    $stagingRoot = Join-Path $dataRoot ".staging"
    $stagingContents = @()
    if (Test-Path -LiteralPath $stagingRoot -PathType Container) {
        $stagingContents = @(Get-ChildItem -LiteralPath $stagingRoot -Force -Recurse -ErrorAction SilentlyContinue)
    }
    if ($transientFiles.Count -eq 0 -and $restoreStaging.Count -eq 0 -and $stagingContents.Count -eq 0) {
        Add-Check "APP-TEMP-CLEANUP" "passed" "No .tmp/.partial files, .restore-* folders, or leftover private staging contents remain."
    }
    else {
        $names = @($transientFiles | ForEach-Object { $_.Name }) +
                 @($restoreStaging | ForEach-Object { $_.Name }) +
                 @($stagingContents | ForEach-Object { $_.Name })
        Add-Check "APP-TEMP-CLEANUP" "failed" ("Leftover application staging artifacts: " + ($names -join ", "))
    }
}

# 5. The application no longer writes backup/verify plaintext staging under %TEMP%.
# Check for remnants left by older versions, but do not mistake unrelated user temp files.
$legacyTempRoots = @(
    (Join-Path $tempRoot "PsychiatricClinicBackup"),
    (Join-Path $tempRoot "PsychiatricClinicVerify"),
    (Join-Path $tempRoot "PsychiatricClinicRestore")
)
$legacyTempLeftovers = @()
foreach ($root in $legacyTempRoots) {
    if (Test-Path -LiteralPath $root -PathType Container) {
        $legacyTempLeftovers += @(Get-ChildItem -LiteralPath $root -Force -Recurse -ErrorAction SilentlyContinue)
    }
}
if ($legacyTempLeftovers.Count -eq 0) {
    Add-Check "LEGACY-TEMP-STAGING" "passed" "No old PsychiatricClinic backup/verify/restore staging folders remain under Windows Temp."
}
else {
    Add-Check "LEGACY-TEMP-STAGING" "failed" ("Legacy temp staging remains: " + (($legacyTempLeftovers | ForEach-Object { $_.FullName }) -join " | "))
}

# 6. LocalDumps can capture process memory. This is a host-policy warning, not
# a setting the app changes on behalf of the machine owner.
$werRoots = @(
    "HKLM:\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps",
    "HKCU:\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps"
)
$werConfigured = @()
foreach ($root in $werRoots) {
    if (-not (Test-Path -LiteralPath $root)) { continue }
    try {
        $rootItem = Get-Item -LiteralPath $root
        $propertyNames = @($rootItem.GetValueNames())
        if ($propertyNames.Count -gt 0) {
            $werConfigured += "$root (global values: $($propertyNames -join ', '))"
        }
        $appKey = Join-Path $root "PsychiatricClinic.exe"
        if (Test-Path -LiteralPath $appKey) {
            $werConfigured += "$appKey (application-specific)"
        }
    }
    catch {
        Add-Check "WER-POLICY-READ" "warning" "Could not fully read Windows Error Reporting LocalDumps policy."
    }
}
if ($werConfigured.Count -eq 0) {
    Add-Check "WER-LOCALDUMPS" "passed" "No global or app-specific WER LocalDumps policy was found in HKLM/HKCU."
}
else {
    Add-Check "WER-LOCALDUMPS" "warning" ("WER LocalDumps is configured: " + ($werConfigured -join ", ") + ". A dump may contain data present in process memory.")
}

# 7. Never open or upload dump contents. Search only for app-associated dump names
# and WER AppCrash folders in the known local locations.
$localAppData = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
$dumpRoots = @(
    $dataRoot,
    $tempRoot,
    (Join-Path $localAppData "CrashDumps"),
    (Join-Path $env:ProgramData "Microsoft\Windows\WER\ReportQueue"),
    (Join-Path $env:ProgramData "Microsoft\Windows\WER\ReportArchive")
)
$dumpFindings = @()
foreach ($root in ($dumpRoots | Select-Object -Unique)) {
    foreach ($file in (Get-FileItems -Root $root)) {
        if ($file.Name -match "(?i)PsychiatricClinic.*\.(dmp|mdmp|hdmp)$" -or
            $file.FullName -match "(?i)PsychiatricClinic.*\.(dmp|mdmp|hdmp)") {
            $dumpFindings += ("File: {0} ({1} bytes)" -f $file.FullName, $file.Length)
        }
    }
    foreach ($directory in (Get-DirectoryItems -Root $root)) {
        if ($directory.FullName -match "(?i)AppCrash_PsychiatricClinic\.exe") {
            $dumpFindings += ("WER folder: {0}" -f $directory.FullName)
        }
    }
}
if ($dumpFindings.Count -eq 0) {
    Add-Check "CRASH-DUMP-SCAN" "passed" "No app-associated crash dump file or WER AppCrash directory was found in the scanned locations."
}
else {
    Add-Check "CRASH-DUMP-SCAN" "failed" ("Application-associated crash-dump artifacts were found: " + ($dumpFindings -join " | "))
}

$failedCount = @($script:Checks | Where-Object { $_.status -eq "failed" }).Count
$warningCount = @($script:Checks | Where-Object { $_.status -eq "warning" }).Count
$passedCount = @($script:Checks | Where-Object { $_.status -eq "passed" }).Count
$report = [pscustomobject]@{
    schemaVersion = 2
    startedUtc = $startedUtc.ToString("o")
    completedUtc = [DateTime]::UtcNow.ToString("o")
    computerName = $env:COMPUTERNAME
    windowsIdentitySid = $currentSid
    dataDirectory = $dataRoot
    tempDirectory = $tempRoot
    summary = [pscustomobject]@{
        passed = $passedCount
        failed = $failedCount
        warnings = $warningCount
        total = $script:Checks.Count
    }
    checks = @($script:Checks)
    limitations = @(
        "Synthetic data only on an ephemeral GitHub-hosted Windows VM; this does not inspect the clinic computer.",
        "WER policy and dump scans cannot prevent administrator, EDR, debugger, pagefile, hibernation, or external memory capture.",
        "A post-shutdown scan cannot prove that no dump was created and deleted outside the scanned paths."
    )
}
$reportDirectory = Split-Path -Parent $ReportPath
if (-not [string]::IsNullOrWhiteSpace($reportDirectory)) {
    New-Item -ItemType Directory -Path $reportDirectory -Force | Out-Null
}
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
Write-Host ("Windows data-protection audit: {0} passed, {1} failed, {2} warnings." -f
    $passedCount, $failedCount, $warningCount)
if ($failedCount -gt 0) {
    throw "Windows data-protection audit found $failedCount failing checks. See $ReportPath."
}
