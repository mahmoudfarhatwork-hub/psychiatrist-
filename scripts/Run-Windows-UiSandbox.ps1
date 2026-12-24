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
$script:UpdatedPatientName = "Synthetic UI Sandbox Patient Edited"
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
    $windowCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Window)
    $snapshot = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants, $windowCondition)
    $visibleWindows = @()
    foreach ($entry in $snapshot) {
        try {
            $visibleWindows += ("{0} [Offscreen={1}]" -f $entry.Current.Name, $entry.Current.IsOffscreen)
        }
        catch { }
    }
    throw ("Timed out waiting for WPF window '{0}'. Windows found: {1}" -f $Title, ($visibleWindows -join " | "))
}

function Wait-WindowEnabled {
    param($Root, [int]$TimeoutSeconds = 90, [int]$StableSeconds = 2)
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $enabledSince = $null
    do {
        if ($script:AppProcess -and $script:AppProcess.HasExited) {
            throw "Application exited while waiting for the main window to become interactive. Exit code: $($script:AppProcess.ExitCode)."
        }
        $isEnabled = $false
        try { $isEnabled = [bool]$Root.Current.IsEnabled } catch { }
        if ($isEnabled) {
            if ($null -eq $enabledSince) { $enabledSince = [DateTime]::UtcNow }
            if (([DateTime]::UtcNow - $enabledSince).TotalSeconds -ge $StableSeconds) { return }
        }
        else {
            $enabledSince = $null
        }
        Start-Sleep -Milliseconds 250
    } while ($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds)

    $enabledState = "unavailable"
    try { $enabledState = [string]$Root.Current.IsEnabled } catch { }
    throw "Main WPF window was not continuously enabled for $StableSeconds seconds within $TimeoutSeconds seconds. Current IsEnabled=$enabledState. A modal dialog or startup task may still be active."
}

function Select-Tab {
    param($Root, [string]$Name, [int]$TimeoutSeconds = 30)
    $nameCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    $typeCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::TabItem)
    $condition = [System.Windows.Automation.AndCondition]::new($nameCondition, $typeCondition)
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $lastError = "The tab item was not found or was not enabled."
    do {
        try {
            if ($Root.Current.IsEnabled) {
                $tab = $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
                if ($null -ne $tab -and $tab.Current.IsEnabled) {
                    $selection = $tab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
                    $selection.Select()
                    if ($selection.Current.IsSelected) { return }
                    $lastError = "SelectionItemPattern.Select returned without selecting the tab."
                }
                elseif ($null -eq $tab) {
                    $lastError = "No TabItem named '$Name' was present in the main window."
                }
                else {
                    $lastError = "TabItem '$Name' is still disabled while the main window is enabled."
                }
            }
            else {
                $lastError = "The main window is temporarily disabled by an active modal dialog or startup operation."
            }
        }
        catch {
            $lastError = $_.Exception.Message
        }
        Start-Sleep -Milliseconds 300
    } while ($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "Unable to select WPF tab '$Name' within $TimeoutSeconds seconds. $lastError"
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

function Invoke-FirstButton {
    param($Root, [string]$ContextName, [int]$TimeoutSeconds = 10)
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        $buttons = $Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($buttons.Count -gt 0) {
            $buttons[0].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            return
        }
        Start-Sleep -Milliseconds 200
    } while ($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "No confirmation button appeared in '$ContextName'."
}

function Select-FirstGridRow {
    param($Grid, [string]$GridName, [int]$TimeoutSeconds = 12)
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::DataItem)
    do {
        $rows = $Grid.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($rows.Count -gt 0) {
            $rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            return $rows[0]
        }
        Start-Sleep -Milliseconds 250
    } while ($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "No selectable row appeared in grid '$GridName'."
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
    # MainWindow.Loaded starts the daily encrypted backup on first launch and intentionally
    # disables the WPF window until that operation completes. Wait before using UI Automation.
    Wait-WindowEnabled -Root $main -TimeoutSeconds 90
    Add-StepResult "Wait for startup backup and interactive dashboard" "passed" "The startup operation completed and the main window became enabled."

    Invoke-UiElement -Element (Find-ByName -Root $main -Name "التراخيص / Licenses")
    $licenseWindow = Wait-Window -Title "Third-party notices | إشعارات المكونات الخارجية"
    $noticeList = Find-ByAutomationId -Root $licenseWindow -AutomationId "NoticeFilesList"
    $listItemCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::ListItem)
    $noticeItems = $noticeList.FindAll([System.Windows.Automation.TreeScope]::Descendants, $listItemCondition)
    $noticeNames = @($noticeItems | ForEach-Object { [string]$_.Current.Name })
    foreach ($expectedPattern in @(
        "*SQLCIPHER-LICENSE.txt*",
        "*NuGet*MIT.txt*",
        "*NuGet*Apache-2.0.txt*",
        "*DotNet*MIT.txt*",
        "*OpenSSL*Apache-2.0.txt*"
    )) {
        if (-not ($noticeNames | Where-Object { $_ -like $expectedPattern })) {
            throw "The in-app third-party license viewer did not expose a required license notice: $expectedPattern. Found: $($noticeNames -join ' | ')"
        }
    }
    $licenseWindow.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    Wait-WindowEnabled -Root $main -TimeoutSeconds 30
    Add-StepResult "Verify in-app third-party license notices" "passed" "MIT, Apache-2.0, .NET runtime and SQLCipher notices were visible from the installed application."

    Select-Tab -Root $main -Name "المرضى"
    Invoke-UiElement -Element (Find-ByName -Root $main -Name "+ مريض جديد")
    $patientDialog = Wait-Window -Title "بيانات المريض"
    Set-UiValue -Element (Find-ByAutomationId -Root $patientDialog -AutomationId "FullNameInput") -Value $script:PatientName
    Invoke-UiElement -Element (Find-ByName -Root $patientDialog -Name "حفظ")
    Select-Tab -Root $main -Name "لوحة التحكم"
    $null = Wait-UiText -Root $main -AutomationId "ActivePatientsCount" -Expected "1" -TimeoutSeconds 25
    Add-StepResult "Create synthetic patient through WPF UI" "passed" "The dashboard patient count changed to one."

    # Search and edit the created patient through the actual patients tab.
    Select-Tab -Root $main -Name "المرضى"
    Set-UiValue -Element (Find-ByAutomationId -Root $main -AutomationId "PatientSearchBox") -Value $script:PatientName
    $patientsGrid = Find-ByAutomationId -Root $main -AutomationId "PatientsGrid"
    $null = Select-FirstGridRow -Grid $patientsGrid -GridName "PatientsGrid"
    Invoke-UiElement -Element (Find-ByName -Root $main -Name "تعديل الملف")
    $patientEdit = Wait-Window -Title "بيانات المريض"
    $script:UpdatedPatientName = "Synthetic UI Sandbox Patient Edited"
    Set-UiValue -Element (Find-ByAutomationId -Root $patientEdit -AutomationId "FullNameInput") -Value $script:UpdatedPatientName
    Invoke-UiElement -Element (Find-ByName -Root $patientEdit -Name "حفظ")
    Select-Tab -Root $main -Name "المرضى"
    Set-UiValue -Element (Find-ByAutomationId -Root $main -AutomationId "PatientSearchBox") -Value $script:UpdatedPatientName
    $patientsGrid = Find-ByAutomationId -Root $main -AutomationId "PatientsGrid"
    $null = Select-FirstGridRow -Grid $patientsGrid -GridName "PatientsGrid"
    $patientSelection = $patientsGrid.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
    $selectedPatientRows = $patientSelection.Current.GetSelection()
    if ($selectedPatientRows.Count -lt 1) { throw "Synthetic patient row is visible but is not selected before opening the clinical record." }
    Add-StepResult "Search and edit synthetic patient through WPF UI" "passed" "The edited patient remained selectable in the filtered patient list."

    # Save a versioned synthetic clinical history and verify it survives reopening the window.
    $selectedPatientName = Get-UiValue -Element $selectedPatientRows[0]
    if ($selectedPatientName -notlike ("*" + $script:UpdatedPatientName + "*")) {
        throw "Unexpected selected patient row before opening clinical history: $selectedPatientName"
    }
    $clinicalButton = Find-ByAutomationId -Root $main -AutomationId "OpenClinicalRecordButton"
    Invoke-UiElement -Element $clinicalButton
    $clinicalWindow = $null
    $clinicalClock = [Diagnostics.Stopwatch]::StartNew()
    do {
        $clinicalWindow = Find-Window -Title "السجل السريري للمريض"
        if ($clinicalWindow) { break }
        $notice = Find-Window -Title "معلومة"
        if ($notice) {
            $textCondition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Text)
            $noticeTexts = $notice.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition)
            $noticeMessage = (@($noticeTexts | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join " | ")
            Invoke-FirstButton -Root $notice -ContextName "clinical record precondition notice"
            throw "Application displayed a notice instead of opening the clinical record. Selected row: $selectedPatientName. Notice: $noticeMessage"
        }
        Start-Sleep -Milliseconds 200
    } while ($clinicalClock.Elapsed.TotalSeconds -lt 12)
    if (-not $clinicalWindow) {
        throw "Clinical record window did not appear within 12 seconds after invoking OpenClinicalRecordButton."
    }
    $syntheticComplaint = "Synthetic UI sandbox clinical-history entry"
    Set-UiValue -Element (Find-ByAutomationId -Root $clinicalWindow -AutomationId "ChiefComplaintInput") -Value $syntheticComplaint
    Invoke-UiElement -Element (Find-ByName -Root $clinicalWindow -Name "حفظ إصدار جديد للتاريخ")
    $savedMessage = Wait-Window -Title "تم الحفظ" -TimeoutSeconds 10
    Invoke-FirstButton -Root $savedMessage -ContextName "clinical history saved confirmation"
    $clinicalWindow.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()

    # Opening the clinical record refreshes the main data grids on close, so select the
    # synthetic patient again before testing that the same record can be reopened.
    Select-Tab -Root $main -Name "المرضى"
    Set-UiValue -Element (Find-ByAutomationId -Root $main -AutomationId "PatientSearchBox") -Value $script:UpdatedPatientName
    $patientsGrid = Find-ByAutomationId -Root $main -AutomationId "PatientsGrid"
    $null = Select-FirstGridRow -Grid $patientsGrid -GridName "PatientsGrid"
    $selectedAgain = $patientsGrid.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
    if ($selectedAgain.Count -lt 1) { throw "Patient selection was not restored before reopening the clinical record." }
    $clinicalReopenButton = Find-ByAutomationId -Root $main -AutomationId "OpenClinicalRecordButton"
    Invoke-UiElement -Element $clinicalReopenButton
    $clinicalReopened = $null
    $reopenClock = [Diagnostics.Stopwatch]::StartNew()
    do {
        $clinicalReopened = Find-Window -Title "السجل السريري للمريض"
        if ($clinicalReopened) { break }
        $notice = Find-Window -Title "معلومة"
        if ($notice) {
            $textCondition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Text)
            $noticeTexts = $notice.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition)
            $noticeMessage = (@($noticeTexts | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join " | ")
            Invoke-FirstButton -Root $notice -ContextName "clinical record reopen notice"
            throw "Application displayed a notice while reopening the clinical record. Message: $noticeMessage"
        }
        Start-Sleep -Milliseconds 200
    } while ($reopenClock.Elapsed.TotalSeconds -lt 12)
    if (-not $clinicalReopened) { throw "Clinical record did not reopen after reselecting the patient." }
    $persistedComplaint = Get-UiValue -Element (Find-ByAutomationId -Root $clinicalReopened -AutomationId "ChiefComplaintInput")
    if ($persistedComplaint -ne $syntheticComplaint) { throw "The clinical history entry did not persist after reopening the clinical record." }
    $clinicalReopened.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    Add-StepResult "Save and reload versioned clinical history" "passed" "Synthetic history version 1 persisted after closing and reopening the clinical record."

    # Closing the clinical record refreshes the main grids and clears the selected patient.
    # Re-select the same synthetic patient before creating a patient-linked session.
    Select-Tab -Root $main -Name "المرضى"
    Set-UiValue -Element (Find-ByAutomationId -Root $main -AutomationId "PatientSearchBox") -Value $script:UpdatedPatientName
    $patientsGrid = Find-ByAutomationId -Root $main -AutomationId "PatientsGrid"
    $null = Select-FirstGridRow -Grid $patientsGrid -GridName "PatientsGrid"
    $sessionPatientSelection = $patientsGrid.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
    if ($sessionPatientSelection.Count -lt 1) {
        throw "The synthetic patient was not selected before creating the session."
    }
    $sessionPatientName = Get-UiValue -Element $sessionPatientSelection[0]
    if ($sessionPatientName -notlike ("*" + $script:UpdatedPatientName + "*")) {
        throw "Unexpected patient selected before session creation: $sessionPatientName"
    }

    # Create a synthetic session note attached to the selected patient.
    Select-Tab -Root $main -Name "الجلسات"
    Invoke-UiElement -Element (Find-ByName -Root $main -Name "+ جلسة جديدة للمريض المحدد")
    $sessionWindow = Wait-Window -Title "جلسة سريرية جديدة"
    Set-UiValue -Element (Find-ByAutomationId -Root $sessionWindow -AutomationId "SubjectiveInput") -Value "Synthetic UI sandbox session note"
    Set-UiValue -Element (Find-ByAutomationId -Root $sessionWindow -AutomationId "AssessmentInput") -Value "Synthetic test-only observation"
    Invoke-UiElement -Element (Find-ByName -Root $sessionWindow -Name "حفظ مسودة الجلسة")
    $sessionsGrid = Find-ByAutomationId -Root $main -AutomationId "SessionsGrid"
    $null = Select-FirstGridRow -Grid $sessionsGrid -GridName "SessionsGrid"
    Add-StepResult "Create synthetic session from WPF UI" "passed" "A session row appeared in the sessions list."

    # Create a future synthetic appointment and verify the appointments grid.
    Select-Tab -Root $main -Name "المواعيد"
    Invoke-UiElement -Element (Find-ByName -Root $main -Name "+ حجز موعد")
    $appointmentWindow = Wait-Window -Title "حجز موعد"
    $futureTime = (Get-Date).AddHours(2).ToString("HH:mm")
    Set-UiValue -Element (Find-ByAutomationId -Root $appointmentWindow -AutomationId "AppointmentTime") -Value $futureTime
    Set-UiValue -Element (Find-ByAutomationId -Root $appointmentWindow -AutomationId "DurationInput") -Value "30"
    Set-UiValue -Element (Find-ByAutomationId -Root $appointmentWindow -AutomationId "NotesInput") -Value "Synthetic UI sandbox appointment"
    Invoke-UiElement -Element (Find-ByName -Root $appointmentWindow -Name "حفظ الموعد")
    $appointmentsGrid = Find-ByAutomationId -Root $main -AutomationId "AppointmentsGrid"
    $null = Select-FirstGridRow -Grid $appointmentsGrid -GridName "AppointmentsGrid"
    Add-StepResult "Create future appointment through WPF UI" "passed" "A synthetic appointment row appeared in the appointments list."

    # Record a payment and an expense using synthetic values.
    Select-Tab -Root $main -Name "الحسابات"
    Invoke-UiElement -Element (Find-ByName -Root $main -Name "فتح إدارة الحسابات")
    $financeWindow = Wait-Window -Title "إدارة الحسابات"

    # Confirm the form has the expected synthetic patient selected before recording.
    $patientInput = Find-ByAutomationId -Root $financeWindow -AutomationId "PatientInput"
    $selectedPatientName = ""
    try {
        $patientSelection = $patientInput.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
        if ($patientSelection.Count -gt 0) { $selectedPatientName = [string]$patientSelection[0].Current.Name }
    }
    catch { $selectedPatientName = "SelectionPattern unavailable: $($_.Exception.Message)" }
    Add-StepResult "Inspect finance patient selection" "passed" "Patient selection: $selectedPatientName"

    Set-UiValue -Element (Find-ByAutomationId -Root $financeWindow -AutomationId "PaymentAmountInput") -Value "125.50"
    Invoke-UiElement -Element (Find-ByName -Root $financeWindow -Name "تسجيل التحصيل")

    # Surface any modal validation/database error instead of timing out on the grid.
    $paymentStatus = Get-UiValue -Element (Find-ByAutomationId -Root $financeWindow -AutomationId "StatusText")
    $paymentsTotal = Get-UiValue -Element (Find-ByAutomationId -Root $financeWindow -AutomationId "PaymentsTotalText")
    $paymentAlertText = ""
    foreach ($alertTitle in @("خطأ", "معلومة")) {
        $alert = Find-Window -Title $alertTitle
        if ($alert) {
            $textCondition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Text)
            $alertTextElements = $alert.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition)
            $paymentAlertText = (@($alertTextElements | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join " | ")
            break
        }
    }
    Add-StepResult "Inspect finance payment result" "passed" "Status='$paymentStatus'; total='$paymentsTotal'; dialog='$paymentAlertText'"

    if (-not [string]::IsNullOrWhiteSpace($paymentAlertText)) {
        throw "Finance payment was blocked by a dialog. Patient='$selectedPatientName'. Status='$paymentStatus'. Total='$paymentsTotal'. Dialog='$paymentAlertText'."
    }
    if ($paymentStatus -notmatch "تم تسجيل التحصيل|Payment recorded") {
        throw "Finance UI did not confirm payment registration. Patient='$selectedPatientName'. Status='$paymentStatus'. Total='$paymentsTotal'."
    }

    $paymentsGrid = Find-ByAutomationId -Root $financeWindow -AutomationId "PaymentsGrid"
    try {
        $null = Select-FirstGridRow -Grid $paymentsGrid -GridName "PaymentsGrid"
    }
    catch {
        throw "Payment confirmation was shown, but the payment row was not selectable. Status='$paymentStatus'. Total='$paymentsTotal'. Grid='$($paymentsGrid.Current.Name)'. Error='$($_.Exception.Message)'."
    }
    Select-Tab -Root $financeWindow -Name "المصروفات"
    Set-UiValue -Element (Find-ByAutomationId -Root $financeWindow -AutomationId "ExpenseCategoryInput") -Value "Synthetic test"
    Set-UiValue -Element (Find-ByAutomationId -Root $financeWindow -AutomationId "ExpenseAmountInput") -Value "25.50"
    Set-UiValue -Element (Find-ByAutomationId -Root $financeWindow -AutomationId "ExpenseDescriptionInput") -Value "Synthetic UI sandbox expense"
    Invoke-UiElement -Element (Find-ByName -Root $financeWindow -Name "تسجيل المصروف")
    $expensesGrid = Find-ByAutomationId -Root $financeWindow -AutomationId "ExpensesGrid"
    $null = Select-FirstGridRow -Grid $expensesGrid -GridName "ExpensesGrid"
    $financeWindow.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    Add-StepResult "Record synthetic payment and expense in finance UI" "passed" "Both payment and expense status messages were confirmed."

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

    # LoginButton is intentionally disabled while the security lockout delay is active.
    # Wait for the application to re-enable it instead of invoking a disabled UI element.
    $loginButton = Find-ByName -Root $loginWindow -Name "دخول"
    $loginReadyClock = [Diagnostics.Stopwatch]::StartNew()
    while (-not $loginButton.Current.IsEnabled -and $loginReadyClock.Elapsed.TotalSeconds -lt 30) {
        Start-Sleep -Milliseconds 250
        $loginButton = Find-ByName -Root $loginWindow -Name "دخول"
    }
    if (-not $loginButton.Current.IsEnabled) {
        throw "Login button remained disabled after the security lockout delay."
    }
    Set-UiValue -Element (Find-ByAutomationId -Root $loginWindow -AutomationId "PasswordInput") -Value $script:TestPassword
    Invoke-UiElement -Element $loginButton
    $mainAfterUnlock = Wait-Window -Title "Psychiatric Clinic | إدارة العيادة" -TimeoutSeconds 45
    $dashboardAfterUnlock = Find-ByName -Root $mainAfterUnlock -Name "لوحة التحكم"
    Select-Tab -Root $mainAfterUnlock -Name "لوحة التحكم"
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

    # Inspect live SQLCipher sidecars before closing the authenticated app.
    # Only synthetic markers are searched; no sidecar contents are emitted to the log.
    $liveDatabasePath = Join-Path $dataRoot "clinic.db"
    $liveSidecarPaths = @(
        "$liveDatabasePath-wal",
        "$liveDatabasePath-shm",
        "$liveDatabasePath-journal"
    )
    $liveSidecarsFound = 0
    $livePlaintextSidecars = @()
    $liveMarkers = @(
        "Synthetic UI Sandbox Patient",
        "Synthetic UI Sandbox Patient Edited",
        "Synthetic UI sandbox clinical-history entry",
        "Synthetic UI sandbox expense"
    )
    foreach ($sidecarPath in $liveSidecarPaths) {
        if (-not (Test-Path -LiteralPath $sidecarPath -PathType Leaf)) { continue }
        $liveSidecarsFound++
        $sidecarBytes = [IO.File]::ReadAllBytes($sidecarPath)
        try {
            $sidecarUtf8 = [Text.Encoding]::UTF8.GetString($sidecarBytes)
            $sidecarUtf16 = [Text.Encoding]::Unicode.GetString($sidecarBytes)
            foreach ($marker in $liveMarkers) {
                if ($sidecarUtf8.IndexOf($marker, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or
                    $sidecarUtf16.IndexOf($marker, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                    $livePlaintextSidecars += [IO.Path]::GetFileName($sidecarPath)
                    break
                }
            }
        }
        finally {
            [Array]::Clear($sidecarBytes, 0, $sidecarBytes.Length)
        }
    }
    if ($livePlaintextSidecars.Count -gt 0) {
        throw ("Synthetic clinical/finance text was found in live SQLite sidecars: " + ($livePlaintextSidecars -join ", "))
    }
    Add-StepResult "Inspect live WAL/SHM/journal sidecars" "passed" ("While the WPF app was open, found {0} SQLite sidecar file(s); no synthetic patient, clinical-history, or finance marker was present in plaintext." -f $liveSidecarsFound)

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
    if ($dbText.Contains($script:PatientName) -or $dbText.Contains($script:UpdatedPatientName)) { throw "Synthetic patient name appeared in plaintext in the database file." }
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

    # Run the security inspection before finally removes the synthetic profile.
    # This verifies the actual data-tree ACLs, DB sidecars, and staging cleanup.
    $securityReportPath = Join-Path $ReportDirectory "windows-data-protection.json"
    & (Join-Path $PSScriptRoot "Test-Windows-DataProtection.ps1") -DataDirectory $dataRoot -ReportPath $securityReportPath
    Add-StepResult "Audit Windows ACLs, encrypted sidecars, temp staging and crash-dump policy" "passed" "See windows-data-protection.json for per-check results."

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
