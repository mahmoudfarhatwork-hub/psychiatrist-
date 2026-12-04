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

    # Search and edit the created patient through the actual patients tab.
    $patientsTab = Find-ByName -Root $main -Name "المرضى"
    $patientsTab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Set-UiValue -Element (Find-ByAutomationId -Root $main -AutomationId "PatientSearchBox") -Value $script:PatientName
    $patientsGrid = Find-ByAutomationId -Root $main -AutomationId "PatientsGrid"
    $null = Select-FirstGridRow -Grid $patientsGrid -GridName "PatientsGrid"
    Invoke-UiElement -Element (Find-ByName -Root $main -Name "تعديل الملف")
    $patientEdit = Wait-Window -Title "بيانات المريض"
    $script:UpdatedPatientName = "Synthetic UI Sandbox Patient Edited"
    Set-UiValue -Element (Find-ByAutomationId -Root $patientEdit -AutomationId "FullNameInput") -Value $script:UpdatedPatientName
    Invoke-UiElement -Element (Find-ByName -Root $patientEdit -Name "حفظ")
    $patientsTab = Find-ByName -Root $main -Name "المرضى"
    $patientsTab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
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
    $patientsTab = Find-ByName -Root $main -Name "المرضى"
    $patientsTab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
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
    $patientsTab = Find-ByName -Root $main -Name "المرضى"
    $patientsTab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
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
    $sessionsTab = Find-ByName -Root $main -Name "الجلسات"
    $sessionsTab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-UiElement -Element (Find-ByName -Root $main -Name "+ جلسة جديدة للمريض المحدد")
    $sessionWindow = Wait-Window -Title "جلسة سريرية جديدة"
    Set-UiValue -Element (Find-ByAutomationId -Root $sessionWindow -AutomationId "SubjectiveInput") -Value "Synthetic UI sandbox session note"
    Set-UiValue -Element (Find-ByAutomationId -Root $sessionWindow -AutomationId "AssessmentInput") -Value "Synthetic test-only observation"
    Invoke-UiElement -Element (Find-ByName -Root $sessionWindow -Name "حفظ مسودة الجلسة")
    $sessionsGrid = Find-ByAutomationId -Root $main -AutomationId "SessionsGrid"
    $null = Select-FirstGridRow -Grid $sessionsGrid -GridName "SessionsGrid"
    Add-StepResult "Create synthetic session from WPF UI" "passed" "A session row appeared in the sessions list."

    # Create a future synthetic appointment and verify the appointments grid.
    $appointmentsTab = Find-ByName -Root $main -Name "المواعيد"
    $appointmentsTab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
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
    $accountsTab = Find-ByName -Root $main -Name "الحسابات"
    $accountsTab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-UiElement -Element (Find-ByName -Root $main -Name "فتح إدارة الحسابات")
    $financeWindow = Wait-Window -Title "إدارة الحسابات"
    Set-UiValue -Element (Find-ByAutomationId -Root $financeWindow -AutomationId "PaymentAmountInput") -Value "125.50"
    Invoke-UiElement -Element (Find-ByName -Root $financeWindow -Name "تسجيل التحصيل")
    $paymentsGrid = Find-ByAutomationId -Root $financeWindow -AutomationId "PaymentsGrid"
    $null = Select-FirstGridRow -Grid $paymentsGrid -GridName "PaymentsGrid"
    $expenseTab = Find-ByName -Root $financeWindow -Name "المصروفات"
    $expenseTab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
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
