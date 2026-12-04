param(
    [Parameter(Mandatory = $true)]
    [string]$InstallerPath,

    [Parameter(Mandatory = $true)]
    [string]$InstallDirectory,

    [Parameter(Mandatory = $true)]
    [string]$ReportDirectory
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

if ($env:GITHUB_ACTIONS -ne "true") {
    throw "Safety guard: this destructive sandbox script may run only on a disposable GitHub Actions runner."
}

$script:Steps = [System.Collections.Generic.List[object]]::new()
$script:Status = "failed"
$script:Failure = $null
$script:AppProcess = $null
$script:ExpectedDataDirectory = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) "PsychiatricClinic"
$script:PatientName = "Synthetic UI Sandbox Patient"
$script:TestPassword = "ClinicSandboxPassword2026"
$script:StartedUtc = [DateTime]::UtcNow

function Add-StepResult {
    param([string]$Name, [string]$Result, [string]$Details = "")
    $script:Steps.Add([pscustomobject]@{
        name = $Name
        result = $Result
        details = $Details
        timestampUtc = [DateTime]::UtcNow.ToString("o")
    }) | Out-Null
    Write-Host "[$Result] $Name $Details"
}

function Find-Window {
    param([string]$Title)
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Title)
    # Owned WPF dialogs (for example PatientEditorWindow) appear below their owner
    # in the UI Automation tree, not necessarily as direct Desktop children.
    $matches = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants, $condition)
    foreach ($candidate in $matches) {
        try {
            if (-not $candidate.Current.IsOffscreen) { return $candidate }
        }
        catch {
            return $candidate
        }
    }
    return $null
}

function Wait-Window {
    param([string]$Title, [int]$TimeoutSeconds = 40)
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    do {
        if ($script:AppProcess -and $script:AppProcess.HasExited) {
            throw "Application exited before window '$Title' appeared. Exit code: $($script:AppProcess.ExitCode)."
        }
        $window = Find-Window -Title $Title
        if ($null -ne $window) { return $window }
        Start-Sleep -Milliseconds 350
    } while ($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "Timed out waiting for WPF window '$Title'."
}

function Find-ByAutomationId {
    param($Root, [string]$AutomationId, [int]$TimeoutSeconds = 15)
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $AutomationId)
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    do {
        $element = $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($null -ne $element) { return $element }
        Start-Sleep -Milliseconds 200
    } while ($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "UI Automation element '$AutomationId' was not found."
}

function Find-ByName {
    param($Root, [string]$Name, [int]$TimeoutSeconds = 15)
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    do {
        $element = $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($null -ne $element) { return $element }
        Start-Sleep -Milliseconds 200
    } while ($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "UI Automation element named '$Name' was not found."
}

function Set-UiValue {
    param($Element, [string]$Value)
    try {
        $pattern = $Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $pattern.SetValue($Value)
    }
    catch {
        # PasswordBox deliberately does not expose its secret through UIA ValuePattern.
        # Fall back to keyboard input after focusing the real control.
        $Element.SetFocus()
        [System.Windows.Forms.SendKeys]::SendWait($Value)
    }
}

function Get-UiValue {
    param($Element)
    try {
        $pattern = $Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $value = [string]$pattern.Current.Value
        if (-not [string]::IsNullOrWhiteSpace($value)) { return $value }
    }
    catch { }
    try {
        $pattern = $Element.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern)
        $value = [string]$pattern.DocumentRange.GetText(-1)
        if (-not [string]::IsNullOrWhiteSpace($value)) { return $value.Trim() }
    }
    catch { }
    try {
        $pattern = $Element.GetCurrentPattern([System.Windows.Automation.LegacyIAccessiblePattern]::Pattern)
        $value = [string]$pattern.Current.Value
        if ([string]::IsNullOrWhiteSpace($value)) { $value = [string]$pattern.Current.Name }
        if (-not [string]::IsNullOrWhiteSpace($value)) { return $value }
    }
    catch { }
    return [string]$Element.Current.Name
}

function Invoke-UiElement {
    param($Element)
    $pattern = $Element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pattern.Invoke()
}

function Wait-UiText {
    param($Root, [string]$AutomationId, [string]$Expected, [int]$TimeoutSeconds = 15)
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    do {
        $element = $Root.FindFirst(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $AutomationId))
        if ($null -ne $element -and (Get-UiValue -Element $element) -eq $Expected) { return $true }
        if ($null -ne $element -and [string]$element.Current.Name -eq $Expected) { return $true }
        Start-Sleep -Milliseconds 250
    } while ($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "Expected UI element '$AutomationId' to display '$Expected'."
}

try {
    $installer = [IO.Path]::GetFullPath($InstallerPath)
    $installRoot = [IO.Path]::GetFullPath($InstallDirectory)
    $dataRoot = [IO.Path]::GetFullPath($script:ExpectedDataDirectory)
    $localRoot = [IO.Path]::GetFullPath([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData))
    $runnerTemp = [IO.Path]::GetFullPath($env:RUNNER_TEMP)

    Add-Type -AssemblyName UIAutomationClient
    Add-Type -AssemblyName UIAutomationTypes
    Add-Type -AssemblyName System.Windows.Forms

    if (-not (Test-Path -LiteralPath $installer -PathType Leaf)) { throw "Installer not found: $installer" }
    if (-not $dataRoot.StartsWith($localRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Resolved app data directory is outside the runner's LocalAppData folder."
    }
    if (-not $installRoot.StartsWith($runnerTemp + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Install directory must be isolated under RUNNER_TEMP."
    }
    if (Test-Path -LiteralPath $dataRoot) {
        throw "Expected a clean disposable runner profile; existing app data was found."
    }

    $installResult = Start-Process -FilePath $installer -ArgumentList @(
        "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/DIR=$installRoot"
    ) -Wait -PassThru
    if ($installResult.ExitCode -ne 0) { throw "Installer returned exit code $($installResult.ExitCode)." }
    $exe = Join-Path $installRoot "PsychiatricClinic.exe"
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Installed application executable is missing." }
    Add-StepResult "Install per-user Windows x64 package" "passed" "Installer completed and the app executable exists."

    $script:AppProcess = Start-Process -FilePath $exe -WorkingDirectory $installRoot -PassThru
    $setupWindow = Wait-Window -Title "الإعداد الأول"
    Add-StepResult "Launch installed WPF application" "passed" "First-run setup window appeared."

    Set-UiValue -Element (Find-ByAutomationId -Root $setupWindow -AutomationId "PasswordInput") -Value $script:TestPassword
    Set-UiValue -Element (Find-ByAutomationId -Root $setupWindow -AutomationId "ConfirmInput") -Value $script:TestPassword
    Invoke-UiElement -Element (Find-ByAutomationId -Root $setupWindow -AutomationId "CreateButton")

    $recoveryBox = Find-ByAutomationId -Root $setupWindow -AutomationId "RecoveryCodeText"
    $recoveryCode = Get-UiValue -Element $recoveryBox
    if ([string]::IsNullOrWhiteSpace($recoveryCode) -or $recoveryCode.Length -lt 8) {
        throw "First-run did not display a usable recovery code."
    }
    $confirmation = $recoveryCode.Substring($recoveryCode.Length - 8).ToUpperInvariant()
    Set-UiValue -Element (Find-ByAutomationId -Root $setupWindow -AutomationId "RecoveryConfirmation") -Value $confirmation
    Invoke-UiElement -Element (Find-ByName -Root $setupWindow -Name "حفظ المفتاح والمتابعة")
    $null = Wait-Window -Title "Psychiatric Clinic | إدارة العيادة" -TimeoutSeconds 45
    Add-StepResult "First-run password and recovery confirmation" "passed" "Synthetic password accepted; recovery code was confirmed without logging its value."

    $main = Wait-Window -Title "Psychiatric Clinic | إدارة العيادة"
    $patientsTab = Find-ByName -Root $main -Name "المرضى"
    $selection = $patientsTab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    $selection.Select()
    Invoke-UiElement -Element (Find-ByName -Root $main -Name "+ مريض جديد")
    $patientDialog = Wait-Window -Title "بيانات المريض"
    Set-UiValue -Element (Find-ByAutomationId -Root $patientDialog -AutomationId "FullNameInput") -Value $script:PatientName
    Invoke-UiElement -Element (Find-ByName -Root $patientDialog -Name "حفظ")
    $dashboardTab = Find-ByName -Root $main -Name "لوحة التحكم"
    $dashboardTab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-UiText -Root $main -AutomationId "ActivePatientsCount" -Expected "1" -TimeoutSeconds 25
    Add-StepResult "Create synthetic patient through WPF UI" "passed" "The dashboard patient count changed to one."

    Invoke-UiElement -Element (Find-ByName -Root $main -Name "قفل الآن")
    $loginWindow = Wait-Window -Title "تسجيل الدخول"
    Set-UiValue -Element (Find-ByAutomationId -Root $loginWindow -AutomationId "PasswordInput") -Value "DefinitelyWrongPassword2026"
    Invoke-UiElement -Element (Find-ByName -Root $loginWindow -Name "دخول")
    $loginWindowAfterWrong = Wait-Window -Title "تسجيل الدخول" -TimeoutSeconds 5
    if ($null -eq $loginWindowAfterWrong) {
        throw "The login window closed after an invalid password; the invalid password may have been accepted."
    }
    $errorElement = Find-ByAutomationId -Root $loginWindowAfterWrong -AutomationId "ErrorText"
    $wrongPasswordError = ""
    $errorClock = [Diagnostics.Stopwatch]::StartNew()
    do {
        $wrongPasswordError = (Get-UiValue -Element $errorElement).Trim()
        if (-not [string]::IsNullOrWhiteSpace($wrongPasswordError)) { break }
        Start-Sleep -Milliseconds 200
    } while ($errorClock.Elapsed.TotalSeconds -lt 5)
    if ([string]::IsNullOrWhiteSpace($wrongPasswordError)) {
        throw "Login remained open but the visible invalid-password message was not exposed to UI Automation."
    }
    Add-StepResult "Reject invalid login password" "passed" "Login remained open and exposed a non-empty rejection message."

    Set-UiValue -Element (Find-ByAutomationId -Root $loginWindow -AutomationId "PasswordInput") -Value $script:TestPassword
    Invoke-UiElement -Element (Find-ByName -Root $loginWindow -Name "دخول")
    $mainAfterUnlock = Wait-Window -Title "Psychiatric Clinic | إدارة العيادة" -TimeoutSeconds 45
    $dashboardAfterUnlock = Find-ByName -Root $mainAfterUnlock -Name "لوحة التحكم"
    $dashboardAfterUnlock.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-UiText -Root $mainAfterUnlock -AutomationId "ActivePatientsCount" -Expected "1" -TimeoutSeconds 20
    Add-StepResult "Unlock and confirm synthetic data persistence" "passed" "The same patient remained present after lock and successful re-authentication."

    $backupDirectory = Join-Path $dataRoot "Backups"
    $backupClock = [Diagnostics.Stopwatch]::StartNew()
    $dailyBackup = $null
    do {
        $dailyBackup = Get-ChildItem -LiteralPath $backupDirectory -Filter "Automatic-*.pcbackup" -File -ErrorAction SilentlyContinue |
            Select-Object -First 1
        if ($dailyBackup) { break }
        Start-Sleep -Milliseconds 500
    } while ($backupClock.Elapsed.TotalSeconds -lt 30)
    if ($null -eq $dailyBackup -or $dailyBackup.Length -le 0) {
        throw "No non-empty automatic daily .pcbackup archive appeared during the UI session."
    }
    Add-StepResult "Observe automatic backup in running app" "passed" "A non-empty daily .pcbackup archive was created."

    $mainAfterUnlock.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    if (-not $script:AppProcess.WaitForExit(15000)) {
        Stop-Process -Id $script:AppProcess.Id -Force
        $script:AppProcess.WaitForExit()
    }
    $script:AppProcess = $null

    $databasePath = Join-Path $dataRoot "clinic.db"
    $securityPath = Join-Path $dataRoot "security-state.json"
    if (-not (Test-Path -LiteralPath $databasePath -PathType Leaf)) { throw "Encrypted database file is missing." }
    if (-not (Test-Path -LiteralPath $securityPath -PathType Leaf)) { throw "Security state file is missing." }

    $dbBytes = [IO.File]::ReadAllBytes($databasePath)
    if ($dbBytes.Length -lt 32) { throw "Database file is unexpectedly short." }
    $header = [Text.Encoding]::ASCII.GetString($dbBytes[0..15])
    if ($header.StartsWith("SQLite format 3", [StringComparison]::Ordinal)) {
        throw "Database has a plaintext SQLite header instead of an encrypted SQLCipher header."
    }
    $dbText = [Text.Encoding]::UTF8.GetString($dbBytes)
    if ($dbText.Contains($script:PatientName)) { throw "Synthetic patient name appeared in plaintext in the database file." }
    $stateText = Get-Content -LiteralPath $securityPath -Raw
    if ($stateText.Contains($script:TestPassword)) { throw "The synthetic password appeared in the persisted security state." }
    Add-StepResult "Check encrypted local data after app shutdown" "passed" "Database header is not plaintext SQLite; synthetic patient name and password were not found in plaintext."

    $preservationMarker = Join-Path $dataRoot "ui-sandbox-preserve-marker.txt"
    Set-Content -LiteralPath $preservationMarker -Value "synthetic data marker for uninstall acceptance" -Encoding UTF8
    $uninstaller = Join-Path $installRoot "unins000.exe"
    if (-not (Test-Path -LiteralPath $uninstaller -PathType Leaf)) { throw "Installed uninstaller is missing." }
    $uninstallResult = Start-Process -FilePath $uninstaller -ArgumentList @(
        "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART"
    ) -Wait -PassThru
    if ($uninstallResult.ExitCode -ne 0) { throw "Uninstaller returned exit code $($uninstallResult.ExitCode)." }
    if (Test-Path -LiteralPath $installRoot) { throw "Program installation directory remains after uninstall." }
    if (-not (Test-Path -LiteralPath $preservationMarker) -or -not (Test-Path -LiteralPath $databasePath)) {
        throw "Uninstall removed user data or the synthetic preservation marker."
    }
    Add-StepResult "Uninstall without deleting user data" "passed" "Program files were removed; the database and external user-data marker remained."

    $script:Status = "passed"
}
catch {
    $script:Failure = $_.Exception.Message
    Add-StepResult "Windows UI sandbox" "failed" $script:Failure
    throw
}
finally {
    if ($script:AppProcess -and -not $script:AppProcess.HasExited) {
        try {
            Stop-Process -Id $script:AppProcess.Id -Force -ErrorAction SilentlyContinue
            [void]$script:AppProcess.WaitForExit(15000)
        }
        catch { }
    }

    if ($env:GITHUB_ACTIONS -eq "true") {
        foreach ($path in @($script:ExpectedDataDirectory, $InstallDirectory)) {
            if ([string]::IsNullOrWhiteSpace($path)) { continue }
            try {
                $full = [IO.Path]::GetFullPath($path)
                if ($full.StartsWith($localRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -and
                    (Test-Path -LiteralPath $full)) {
                    Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction Stop
                }
                elseif ($full.StartsWith($runnerTemp + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -and
                    (Test-Path -LiteralPath $full)) {
                    Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction Stop
                }
            }
            catch {
                Write-Warning ("Sandbox cleanup could not remove {0}: {1}" -f $path, $_.Exception.Message)
            }
        }
    }

    New-Item -ItemType Directory -Path $ReportDirectory -Force | Out-Null
    $report = [ordered]@{
        status = $script:Status
        startedUtc = $script:StartedUtc.ToString("o")
        finishedUtc = [DateTime]::UtcNow.ToString("o")
        runner = $env:RUNNER_NAME
        os = [Environment]::OSVersion.VersionString
        appVersion = "0.5.4-preview"
        dataMode = "Synthetic data only; ephemeral GitHub-hosted Windows VM"
        steps = @($script:Steps)
        failure = $script:Failure
    }
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $ReportDirectory "ui-sandbox-result.json") -Encoding UTF8
}
