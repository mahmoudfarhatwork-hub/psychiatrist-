using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace Clinic.Desktop.Localization;

public sealed class LocalizationManager : INotifyPropertyChanged
{
    private const string DefaultLanguage = "ar-EG";
    private const string DefaultTheme = "system";
    private string _languageCode = DefaultLanguage;
    private string _themeCode = DefaultTheme;
    private bool _systemThemeNotificationsSubscribed;
    private UserPreferenceChangedEventHandler? _systemPreferenceHandler;
    private PropertyChangedEventHandler? _systemParametersHandler;
    private CultureInfo _culture = CultureInfo.GetCultureInfo(DefaultLanguage);

    public static LocalizationManager Current { get; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;
    public string LanguageCode { get => _languageCode; set => SetLanguage(value); }
    public string ThemeCode { get => _themeCode; set => SetTheme(value); }
    public CultureInfo Culture => _culture;
    public FlowDirection FlowDirection => _languageCode == "ar-EG" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    public XmlLanguage XmlLanguage => XmlLanguage.GetLanguage(_culture.IetfLanguageTag);
    public string this[string key] => GetPhrase(key, key);
    public static System.Windows.Data.IValueConverter TokenConverter { get; } = new LocalizationTokenConverter();

    private LocalizationManager() { }

    public static string TranslateToken(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        if (!StatusTokens.TryGetValue(value, out var labels)) return value;
        return Current.LanguageCode == "en-US" ? labels.English : labels.Arabic;
    }

    public void Initialize()
    {
        UiPreferences? preferences = null;
        try
        {
            if (File.Exists(PreferencesPath))
            {
                using var stream = File.OpenRead(PreferencesPath);
                preferences = JsonSerializer.Deserialize<UiPreferences>(stream);
            }
        }
        catch
        {
            // Invalid UI preferences must never prevent access to the encrypted clinic database.
        }

        var language = preferences?.Language is "ar-EG" or "en-US"
            ? preferences.Language
            : DefaultLanguage;
        var theme = IsKnownTheme(preferences?.Theme)
            ? preferences!.Theme!
            : DefaultTheme;

        ApplyLanguage(language, persist: false);
        ApplyTheme(theme, persist: false);
        SubscribeToSystemThemeChanges();
    }

    public void SetLanguage(string languageCode)
    {
        if (languageCode is not ("ar-EG" or "en-US") || _languageCode == languageCode) return;
        ApplyLanguage(languageCode, persist: true);
    }


    public void SetTheme(string themeCode)
    {
        if (!IsKnownTheme(themeCode) || _themeCode == themeCode) return;
        ApplyTheme(themeCode, persist: true);
    }

    private static bool IsKnownTheme(string? value) =>
        value is "system" or "light" or "dark" or "high-contrast";

    private void ApplyTheme(string themeCode, bool persist)
    {
        _themeCode = IsKnownTheme(themeCode) ? themeCode : DefaultTheme;
        ApplyThemeResources();
        if (persist) SavePreferences();
        OnPropertyChanged(nameof(ThemeCode));
    }

    private void ApplyThemeResources()
    {
        var application = System.Windows.Application.Current;
        if (application is null) return;

        var effectiveTheme = _themeCode == "system"
            ? (IsSystemDarkMode() ? "dark" : "light")
            : _themeCode;
        var palette = SystemParameters.HighContrast
            ? GetSystemHighContrastPalette()
            : GetPalette(effectiveTheme);

        foreach (var item in palette)
        {
            var hex = item.Value.AsSpan(1);
            var color = Color.FromRgb(
                Convert.ToByte(hex[..2].ToString(), 16),
                Convert.ToByte(hex.Slice(2, 2).ToString(), 16),
                Convert.ToByte(hex.Slice(4, 2).ToString(), 16));
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            application.Resources[item.Key] = brush;
        }
    }

    private static bool IsSystemDarkMode()
    {
        try
        {
            var setting = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",
                1);
            return Convert.ToInt32(setting, CultureInfo.InvariantCulture) == 0;
        }
        catch
        {
            return false;
        }
    }

    private void SubscribeToSystemThemeChanges()
    {
        if (!OperatingSystem.IsWindows() || _systemThemeNotificationsSubscribed) return;

        try
        {
            _systemPreferenceHandler = OnSystemUserPreferenceChanged;
            _systemParametersHandler = OnSystemParametersPropertyChanged;
            SystemEvents.UserPreferenceChanged += _systemPreferenceHandler;
            SystemParameters.StaticPropertyChanged += _systemParametersHandler;
            _systemThemeNotificationsSubscribed = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            // A failed system notification hook must not prevent the clinic from starting.
            if (_systemPreferenceHandler is not null)
                SystemEvents.UserPreferenceChanged -= _systemPreferenceHandler;
            if (_systemParametersHandler is not null)
                SystemParameters.StaticPropertyChanged -= _systemParametersHandler;
            _systemPreferenceHandler = null;
            _systemParametersHandler = null;
        }
    }

    private void OnSystemUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
            RefreshSystemTheme();
    }

    private void OnSystemParametersPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
            RefreshSystemTheme();
    }

    public void Shutdown()
    {
        if (!_systemThemeNotificationsSubscribed) return;

        if (_systemPreferenceHandler is not null)
            SystemEvents.UserPreferenceChanged -= _systemPreferenceHandler;
        if (_systemParametersHandler is not null)
            SystemParameters.StaticPropertyChanged -= _systemParametersHandler;

        _systemPreferenceHandler = null;
        _systemParametersHandler = null;
        _systemThemeNotificationsSubscribed = false;
    }

    private void RefreshSystemTheme()
    {
        // Re-apply the selected palette when Windows settings change.
        // ApplyThemeResources gives the OS accessibility palette precedence.
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            return;

        try
        {
            dispatcher.BeginInvoke(new Action(ApplyThemeResources));
        }
        catch (InvalidOperationException)
        {
            // A preference-change notification racing application shutdown is harmless.
        }
    }

    private static IReadOnlyDictionary<string, string> GetSystemHighContrastPalette()
    {
        static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

        var window = Hex(SystemColors.WindowColor);
        var windowText = Hex(SystemColors.WindowTextColor);
        var control = Hex(SystemColors.ControlColor);
        var controlText = Hex(SystemColors.ControlTextColor);
        var highlight = Hex(SystemColors.HighlightColor);
        var highlightText = Hex(SystemColors.HighlightTextColor);

        return new Dictionary<string, string>
        {
            ["ThemeWindowBackgroundBrush"] = window,
            ["ThemeSurfaceBrush"] = window,
            ["ThemeSubtleSurfaceBrush"] = control,
            ["ThemePrimaryBrush"] = highlight,
            ["ThemePrimaryHoverBrush"] = highlight,
            ["ThemeSecondaryButtonBrush"] = highlight,
            ["ThemeMutedButtonBrush"] = highlight,
            ["ThemeOnPrimaryBrush"] = highlightText,
            ["ThemeTextBrush"] = windowText,
            ["ThemeMutedTextBrush"] = windowText,
            ["ThemeAccentTextBrush"] = windowText,
            ["ThemeWarningTextBrush"] = windowText,
            ["ThemeWarningSurfaceBrush"] = window,
            ["ThemeWarningBorderBrush"] = windowText,
            ["ThemeDangerTextBrush"] = windowText,
            ["ThemeDangerSurfaceBrush"] = highlight,
            ["ThemeBorderBrush"] = controlText,
            ["ThemeControlBorderBrush"] = controlText,
            ["ThemeGridBorderBrush"] = controlText,
            ["ThemeInputBackgroundBrush"] = window,
            ["ThemeFocusBrush"] = highlight
        };
    }

    private static IReadOnlyDictionary<string, string> GetPalette(string theme) =>
        theme switch
        {
            "dark" => new Dictionary<string, string>
            {
                ["ThemeWindowBackgroundBrush"] = "#111B19",
                ["ThemeSurfaceBrush"] = "#1B2926",
                ["ThemeSubtleSurfaceBrush"] = "#243632",
                ["ThemePrimaryBrush"] = "#28594F",
                ["ThemePrimaryHoverBrush"] = "#377568",
                ["ThemeSecondaryButtonBrush"] = "#405B54",
                ["ThemeMutedButtonBrush"] = "#4A5954",
                ["ThemeOnPrimaryBrush"] = "#FFFFFF",
                ["ThemeTextBrush"] = "#EAF2EF",
                ["ThemeMutedTextBrush"] = "#B9C9C4",
                ["ThemeAccentTextBrush"] = "#A8D5C8",
                ["ThemeWarningTextBrush"] = "#F0D58B",
                ["ThemeWarningSurfaceBrush"] = "#3A301A",
                ["ThemeWarningBorderBrush"] = "#8D763D",
                ["ThemeDangerTextBrush"] = "#FFB4AB",
                ["ThemeDangerSurfaceBrush"] = "#63332E",
                ["ThemeBorderBrush"] = "#40534C",
                ["ThemeControlBorderBrush"] = "#52645D",
                ["ThemeGridBorderBrush"] = "#354740",
                ["ThemeInputBackgroundBrush"] = "#202D29",
                ["ThemeFocusBrush"] = "#F4D35E"
            },
            "high-contrast" => new Dictionary<string, string>
            {
                ["ThemeWindowBackgroundBrush"] = "#000000",
                ["ThemeSurfaceBrush"] = "#000000",
                ["ThemeSubtleSurfaceBrush"] = "#000000",
                ["ThemePrimaryBrush"] = "#FFFF00",
                ["ThemePrimaryHoverBrush"] = "#FFFF00",
                ["ThemeSecondaryButtonBrush"] = "#FFFF00",
                ["ThemeMutedButtonBrush"] = "#FFFF00",
                ["ThemeOnPrimaryBrush"] = "#000000",
                ["ThemeTextBrush"] = "#FFFFFF",
                ["ThemeMutedTextBrush"] = "#FFFFFF",
                ["ThemeAccentTextBrush"] = "#FFFF00",
                ["ThemeWarningTextBrush"] = "#FFFF00",
                ["ThemeWarningSurfaceBrush"] = "#000000",
                ["ThemeWarningBorderBrush"] = "#FFFF00",
                ["ThemeDangerTextBrush"] = "#FFFFFF",
                ["ThemeDangerSurfaceBrush"] = "#FFFF00",
                ["ThemeBorderBrush"] = "#FFFFFF",
                ["ThemeControlBorderBrush"] = "#FFFFFF",
                ["ThemeGridBorderBrush"] = "#FFFFFF",
                ["ThemeInputBackgroundBrush"] = "#000000",
                ["ThemeFocusBrush"] = "#FFFF00"
            },
            _ => new Dictionary<string, string>
            {
                ["ThemeWindowBackgroundBrush"] = "#F3F7F5",
                ["ThemeSurfaceBrush"] = "#FFFFFF",
                ["ThemeSubtleSurfaceBrush"] = "#E7EEEC",
                ["ThemePrimaryBrush"] = "#173F3A",
                ["ThemePrimaryHoverBrush"] = "#315D55",
                ["ThemeSecondaryButtonBrush"] = "#47635E",
                ["ThemeMutedButtonBrush"] = "#65736F",
                ["ThemeOnPrimaryBrush"] = "#FFFFFF",
                ["ThemeTextBrush"] = "#20312E",
                ["ThemeMutedTextBrush"] = "#60716D",
                ["ThemeAccentTextBrush"] = "#173F3A",
                ["ThemeWarningTextBrush"] = "#66501F",
                ["ThemeWarningSurfaceBrush"] = "#FFF8E7",
                ["ThemeWarningBorderBrush"] = "#E6C56B",
                ["ThemeDangerTextBrush"] = "#B42318",
                ["ThemeDangerSurfaceBrush"] = "#8D5B44",
                ["ThemeBorderBrush"] = "#DCE7E3",
                ["ThemeControlBorderBrush"] = "#CBD8D4",
                ["ThemeGridBorderBrush"] = "#DCE5E2",
                ["ThemeInputBackgroundBrush"] = "#FFFFFF",
                ["ThemeFocusBrush"] = "#173F3A"
            }
        };

    public static string Translate(string source)
    {
        if (string.IsNullOrEmpty(source)) return source;
        return Current.GetPhrase(Hash(source), source);
    }

    public static string Format(FormattableString source)
    {
        var normalizedFormat = NormalizeFormat(source.Format);
        var translatedFormat = Translate(normalizedFormat);
        return string.Format(Current.Culture, translatedFormat, source.GetArguments());
    }

    private static string NormalizeFormat(string format)
    {
        var index = 0;
        return System.Text.RegularExpressions.Regex.Replace(format, @"\{([^{}]+)\}", match =>
        {
            var expression = match.Groups[1].Value;
            var colon = expression.IndexOf(':');
            var formatSpecifier = colon >= 0 ? expression[colon..] : string.Empty;
            return $"{{{index++}{formatSpecifier}}}";
        });
    }

    private string GetPhrase(string key, string fallback) =>
        Phrases.TryGetValue(key, out var phrase)
            ? _languageCode == "en-US" ? phrase.English : phrase.Arabic
            : fallback;

    private void ApplyLanguage(string languageCode, bool persist)
    {
        _languageCode = languageCode;
        _culture = CultureInfo.GetCultureInfo(languageCode);
        CultureInfo.DefaultThreadCurrentCulture = _culture;
        CultureInfo.DefaultThreadCurrentUICulture = _culture;
        CultureInfo.CurrentCulture = _culture;
        CultureInfo.CurrentUICulture = _culture;
        if (persist) SavePreferences();
        OnPropertyChanged(nameof(LanguageCode));
        OnPropertyChanged(nameof(Culture));
        OnPropertyChanged(nameof(FlowDirection));
        OnPropertyChanged(nameof(XmlLanguage));
        OnPropertyChanged("Item[]");
    }

    private static string PreferencesPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PsychiatricClinic", "ui-preferences.json");

    private static void SavePreferences()
    {
        try
        {
            var path = PreferencesPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(
                new UiPreferences(Current._languageCode, Current._themeCode)));
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            // A UI preference failure must not block access to encrypted clinic data.
        }
    }

    public static string Hash(string value)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (var character in value)
            {
                hash ^= character;
                hash *= 16777619;
            }
            return hash.ToString("x8", CultureInfo.InvariantCulture);
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private sealed record UiPreferences(string Language, string? Theme = null);

    private static readonly IReadOnlyDictionary<string, (string Arabic, string English)> StatusTokens =
        new Dictionary<string, (string Arabic, string English)>
        {
            ["Active"] = ("نشط", "Active"),
            ["Paused"] = ("متوقف مؤقتًا", "Paused"),
            ["Archived"] = ("مؤرشف", "Archived"),
            ["Booked"] = ("محجوز", "Booked"),
            ["Attended"] = ("حضر", "Attended"),
            ["NoShow"] = ("لم يحضر", "Did Not Attend"),
            ["Cancelled"] = ("ملغي", "Cancelled"),
            ["Rescheduled"] = ("أعيدت جدولته", "Rescheduled"),
            ["Draft"] = ("مسودة", "Draft"),
            ["Completed"] = ("مكتمل", "Completed"),
            ["Discontinued"] = ("متوقف", "Discontinued"),
            ["Historical"] = ("تاريخي", "Historical"),
            ["RuledOut"] = ("مستبعد", "Ruled Out"),
            ["NotStarted"] = ("لم يبدأ", "Not Started"),
            ["InProgress"] = ("جارٍ العمل", "In Progress"),
            ["Achieved"] = ("تحقق", "Achieved"),
            ["PaperSignature"] = ("توقيع ورقي", "Paper Signature"),
            ["LocalElectronic"] = ("موافقة إلكترونية محلية", "Local Electronic Consent"),
            ["DocumentedVerbal"] = ("موافقة شفهية موثقة", "Documented Verbal Consent"),
            ["Cash"] = ("نقدي", "Cash"),
            ["BankTransfer"] = ("تحويل بنكي", "Bank Transfer"),
            ["Card"] = ("بطاقة", "Card"),
            ["Other"] = ("أخرى", "Other"),
            ["Unknown"] = ("غير معروف", "Unknown"),
            ["جلسة متابعة"] = ("جلسة متابعة", "Follow-up Session"),
            ["جلسة أولى"] = ("جلسة أولى", "Initial Session"),
            ["جلسة تقييم"] = ("جلسة تقييم", "Assessment Session"),
            ["أخرى"] = ("أخرى", "Other")
        };

    private static readonly IReadOnlyDictionary<string, (string Arabic, string English)> Phrases =
        new Dictionary<string, (string Arabic, string English)>
        {
            ["dd116fa6"] = ("Psychiatric Clinic | إدارة العيادة", "Psychiatric Clinic | Clinic Management"),
            ["8a0d5eec"] = ("نظام إدارة العيادة الطبية والنفسية", "Psychiatric and Medical Clinic Management System"),
            ["ae1cc2f6"] = ("تشغيل محلي على هذا الجهاز", "Runs locally on this device"),
            ["feef3407"] = ("قفل الآن", "Lock now"),
            ["353124d7"] = ("لوحة التحكم", "Dashboard"),
            ["8e16a750"] = ("ملخص العيادة", "Clinic Overview"),
            ["c531f06f"] = ("ملفات المرضى النشطة", "Active Patient Records"),
            ["a42c7c18"] = ("جلسات مسجلة", "Recorded Sessions"),
            ["b9856f23"] = ("مواعيد اليوم", "Today's Appointments"),
            ["9b2ef1d0"] = ("تنبيه الخصوصية", "Privacy Notice"),
            ["cccd82cb"] = ("لا تستخدم بيانات مرضى حقيقية قبل استكمال اختبار التشفير ومفتاح الاستعادة والنسخ الاحتياطي، ومراجعة متطلبات الخصوصية القانونية. لا تُعد هذه النسخة معتمدة للاستخدام السريري بعد.", "Do not enter real patient data until encryption, recovery-key and backup testing is complete and local privacy requirements have been reviewed. This version is not approved for clinical use."),
            ["d2c3a407"] = ("الوحدات الحالية", "Current Modules"),
            ["2566c489"] = ("إدارة المرضى · التاريخ الطبي والنفسي بإصداراته · توثيق الجلسات ومراجعة الإصدارات · المواعيد ومنع التعارض · النسخ المشفر والاستعادة.", "Patient management · Versioned medical and psychiatric history · Session documentation and version history · Appointments and conflict prevention · Encrypted backups and recovery."),
            ["ec87aff9"] = ("المرضى", "Patients"),
            ["dd5dd4e2"] = ("+ مريض جديد", "+ New Patient"),
            ["a5a618c2"] = ("تعديل الملف", "Edit Record"),
            ["5ddd97d2"] = ("السجل الطبي والنفسي", "Clinical Record"),
            ["38f39ad0"] = ("التقييمات", "Assessments"),
            ["825b7429"] = ("الوصفات", "Prescriptions"),
            ["00403332"] = ("حقول مخصصة", "Custom Fields"),
            ["3fcf4751"] = ("أرشفة", "Archive"),
            ["0ab589ba"] = ("بحث بالاسم أو رقم الملف أو الهاتف", "Search by name, record number, or phone"),
            ["95440de4"] = ("رقم الملف", "Record Number"),
            ["73c3863b"] = ("اسم المريض", "Patient Name"),
            ["30996b19"] = ("الهاتف", "Phone"),
            ["91bcb55f"] = ("تاريخ الميلاد", "Date of Birth"),
            ["eea72941"] = ("الحالة", "Status"),
            ["19e6b999"] = ("آخر تحديث", "Last Updated"),
            ["8aa58d58"] = ("افتح السجل الطبي والنفسي لإضافة التاريخ السريري بإصدارات محفوظة، وتسجيل التشخيصات والأدوية الموثقة بواسطة الطبيب.", "Open the clinical record to add versioned history and document clinician-entered diagnoses and medications."),
            ["6c55637e"] = ("الجلسات", "Sessions"),
            ["9f9f4d5a"] = ("+ جلسة جديدة للمريض المحدد", "+ New Session for Selected Patient"),
            ["22a591eb"] = ("مراجعة الجلسة المحددة", "Revise Selected Session"),
            ["4e3998fa"] = ("إكمال الجلسة", "Complete Session"),
            ["2f90eed1"] = ("إلغاء الجلسة", "Cancel Session"),
            ["8c3fd462"] = ("عرض إصدارات الملاحظات", "View Note Versions"),
            ["fc4c3aea"] = ("تحديث القائمة", "Refresh List"),
            ["b11c298a"] = ("اختر المريض من تبويب المرضى أولًا.", "Select a patient in the Patients tab first."),
            ["3b14c4e8"] = ("التاريخ", "Date"),
            ["566bee40"] = ("المريض", "Patient"),
            ["a2a12893"] = ("النوع", "Type"),
            ["70b1f9f1"] = ("المدة", "Duration"),
            ["0eba12cb"] = ("إصدار الملاحظات", "Note Version"),
            ["2c074ef8"] = ("كل تعديل على ملاحظات جلسة محفوظة يُنشئ إصدارًا جديدًا؛ لا يتم استبدال النص السابق بصمت.", "Each edit to a saved session note creates a new version; previous text is never silently overwritten."),
            ["d1d6dad0"] = ("المواعيد", "Appointments"),
            ["6ac800c4"] = ("+ حجز موعد", "+ Book Appointment"),
            ["a82a032b"] = ("تقويم اليوم/الأسبوع/الشهر", "Day / Week / Month Calendar"),
            ["fc8534e1"] = ("حضر", "Attended"),
            ["46a291c2"] = ("لم يحضر", "Did Not Attend"),
            ["b3d77e9a"] = ("إلغاء", "Cancel"),
            ["8a4881ea"] = ("تحديث", "Refresh"),
            ["b099ebda"] = ("بداية الموعد", "Appointment Start"),
            ["bcb7f25c"] = ("نهاية الموعد", "Appointment End"),
            ["600fb8de"] = ("ملاحظات إدارية", "Administrative Notes"),
            ["4751dcd1"] = ("يمنع النظام حجز فترتين متداخلتين للطبيب، ويخزن الأوقات بالتوقيت العالمي ويعرضها محليًا.", "The system prevents overlapping appointments for the clinician. Times are stored in UTC and displayed in local time."),
            ["9552eee8"] = ("الحسابات", "Finance"),
            ["f1ab8b51"] = ("الإدارة المالية للعيادة", "Clinic Finance Management"),
            ["d7c322ee"] = ("تسجيل التحصيلات والمصروفات، أرقام إيصالات محلية، وملخص شهري بالجنيه المصري. لا توجد بوابة دفع أو اتصال خارجي.", "Record payments and expenses, generate local receipt numbers, and view monthly summaries in Egyptian pounds. No payment gateway or external connection is used."),
            ["87475353"] = ("فتح إدارة الحسابات", "Open Finance"),
            ["fcac5f4e"] = ("هذه الوحدة تسجل الحركات المالية فقط؛ تصدير الإيصالات والتقارير PDF ما زال ضمن الأعمال القادمة.", "This module records financial transactions only. Receipt and PDF report export are still planned."),
            ["5d4c12b6"] = ("النسخ والاستعادة", "Backup & Recovery"),
            ["d6419ab5"] = ("مركز النسخ الاحتياطي", "Backup Center"),
            ["91202aaf"] = ("إنشاء نسخة احتياطية", "Create Backup"),
            ["0b349536"] = ("تتضمن النسخة قاعدة SQLCipher المشفرة، المرفقات المشفرة، وملف استعادة مفتاح قاعدة البيانات المغلف بمفتاح الاستعادة. احفظ نسخة على وسيط خارجي منفصل.", "The backup includes the encrypted SQLCipher database, encrypted attachments, and the database-key recovery envelope. Keep a copy on a separate external device."),
            ["3b7257fe"] = ("نسخة تلقائية مشفرة يوميًا أثناء تشغيل التطبيق، مع الاحتفاظ بآخر 30 يومًا. النسخ التلقائي لا يعمل إذا كان التطبيق مغلقًا؛ احتفظ أيضًا بنسخة خارج الجهاز.", "An encrypted backup is created daily while the app is running, with 30 days of retention. Automatic backups do not run when the app is closed. Keep an additional off-device copy."),
            ["657b8c96"] = ("إنشاء نسخة احتياطية الآن", "Create Backup Now"),
            ["80d35998"] = ("التحقق من نسخة", "Verify Backup"),
            ["b32cbf54"] = ("يمكن التحقق من النسخة أو استعادتها. الاستعادة تتطلب أن تكون النسخة من نفس مفتاح قاعدة البيانات الحالي؛ ينشأ ملف أمان قبل الاستبدال وتُفحص قاعدة البيانات والمرفقات بعد الاستعادة.", "A backup can be verified or restored. Restore requires a backup made with the current database key. A safety copy is created before replacement, then the database and attachments are checked."),
            ["f2839501"] = ("اختيار نسخة والتحقق منها", "Select and Verify Backup"),
            ["45dc6968"] = ("استعادة هذه النسخة", "Restore This Backup"),
            ["df2ed2bb"] = ("تحذير: لا تضع النسخ الاحتياطية على نفس القرص فقط. احتفظ بمفتاح الاستعادة منفصلًا عن الجهاز والنسخ.", "Warning: Do not keep backups only on the same drive. Store the recovery key separately from the device and backups."),
            ["3bccafd5"] = ("نسخة تطوير أولية 0.5.4 — لا تستخدم مع بيانات مرضى حقيقية حتى إكمال بوابات الأمان والاختبار.", "Development Preview 0.5.4 — Do not use with real patient data until security and testing gates are complete."),
            ["675a23b3"] = ("تقويم المواعيد", "Appointment Calendar"),
            ["8ede06e5"] = ("تقويم مواعيد العيادة", "Clinic Appointment Calendar"),
            ["c14890f1"] = ("عرض محلي للمواعيد اليومية والأسبوعية والشهرية. التوقيت المعروض هو توقيت Windows المحلي.", "Local day, week, and month appointment views. Displayed times use the Windows local time zone."),
            ["cd65ffb2"] = ("اختر التاريخ", "Select Date"),
            ["982cd297"] = ("الفترة", "Range"),
            ["ff8256b3"] = ("اليوم", "Day"),
            ["0812fde7"] = ("الأسبوع", "Week"),
            ["02d35076"] = ("الشهر", "Month"),
            ["75d24257"] = ("النهاية", "End"),
            ["012855bb"] = ("حجز موعد", "Book Appointment"),
            ["69816c0b"] = ("حجز موعد جديد", "New Appointment"),
            ["7ec10589"] = ("الوقت (HH:mm)", "Time (HH:mm)"),
            ["a3d54758"] = ("المدة بالدقائق", "Duration (minutes)"),
            ["b2a49da3"] = ("ملاحظات إدارية غير سريرية", "Administrative Notes (Non-clinical)"),
            ["be70629c"] = ("سيتم رفض الحجز إذا تداخل مع موعد آخر للطبيب.", "The booking will be rejected if it overlaps another clinician appointment."),
            ["f1cb2141"] = ("حفظ الموعد", "Save Appointment"),
            ["79b60a2f"] = ("التقييمات السريرية", "Clinical Assessments"),
            ["0e19c273"] = ("القوالب والإجابات تحفظ بإصدارات مستقلة. لا ينفذ البرنامج تشخيصًا أو احتسابًا آليًا للدرجات.", "Templates and answers are saved as separate versions. The application does not diagnose or calculate scores automatically."),
            ["2be0caea"] = ("منشئ القوالب", "Template Builder"),
            ["95c8fd2e"] = ("القوالب النشطة", "Active Templates"),
            ["457b679e"] = ("اسم القالب", "Template Name"),
            ["d089b6c9"] = ("الإصدار", "Version"),
            ["bfa5dbb3"] = ("إنشاء قالب أو إصدار جديد", "Create Template or New Version"),
            ["3e363b3b"] = ("وصف القالب", "Template Description"),
            ["8009cf5a"] = ("ملاحظات طريقة التصحيح (توثيق فقط، لا ينفذها البرنامج)", "Scoring Notes (Documentation Only; Not Executed by the App)"),
            ["bc1c775d"] = ("الأسئلة", "Questions"),
            ["11a7b912"] = ("السؤال", "Question"),
            ["cb838c42"] = ("نوع الإجابة", "Answer Type"),
            ["49423f28"] = ("الخيارات (كل خيار بسطر)", "Options (one per line)"),
            ["ac53e776"] = ("للأسئلة من نوع اختيار واحد، اكتب خيارين على الأقل، كل خيار في سطر منفصل.", "For single-choice questions, enter at least two options, one per line."),
            ["b0c611df"] = ("حفظ كإصدار جديد", "Save as New Version"),
            ["740ccc84"] = ("إجراء تقييم", "Conduct Assessment"),
            ["e5931494"] = ("إصدار القالب", "Template Version"),
            ["dca8694d"] = ("ملاحظات الطبيب", "Clinician Notes"),
            ["d57176df"] = ("الدرجة الإجمالية اليدوية (اختياري)", "Manual Total Score (Optional)"),
            ["d642c497"] = ("أدخلها كما يحددها الطبيب. لا يوجد حساب أو تفسير تلقائي.", "Enter the score as determined by the clinician. No automatic calculation or interpretation is performed."),
            ["5a3d5442"] = ("حفظ نتيجة التقييم", "Save Assessment Result"),
            ["045b9e4d"] = ("سجل التقييمات", "Assessment History"),
            ["4a1074a7"] = ("تاريخ التقييم", "Assessment Date"),
            ["00b90225"] = ("القالب", "Template"),
            ["71215bd4"] = ("الدرجة اليدوية", "Manual Score"),
            ["6e4a3aa6"] = ("كل تقييم مرتبط بإصدار القالب الذي استُخدم وقت تسجيله، ولا يؤدي تعديل القالب إلى تغيير النتائج السابقة.", "Each assessment is linked to the template version used when it was recorded. Editing a template does not change previous results."),
            ["291901bb"] = ("معاينة المرفق", "Attachment Preview"),
            ["6e93b6ee"] = ("المعاينة تتم من الذاكرة فقط. لا يتم إنشاء نسخة مؤقتة غير مشفرة على القرص.", "Previewing uses memory only. No unencrypted temporary copy is created on disk."),
            ["14d4498e"] = ("تم التحقق من التشفير وبصمة SHA-256 قبل العرض.", "Encryption and SHA-256 hash were verified before display."),
            ["7d6d03fb"] = ("إغلاق", "Close"),
            ["6cf31340"] = ("استعادة نسخة احتياطية على جهاز جديد", "Restore Backup on a New Device"),
            ["2f7ed3b5"] = ("استعادة العيادة على هذا الجهاز", "Restore Clinic on This Device"),
            ["c2bb39b3"] = ("سيتم فحص النسخة المشفرة أولًا. لن تُستبدل أي بيانات موجودة. ستحتاج إلى مفتاح الاستعادة القديم وكلمة مرور جديدة لهذا الجهاز.", "The encrypted backup will be verified first. Existing data will not be overwritten. You will need the old recovery key and a new password for this device."),
            ["2a99c6b8"] = ("ملف النسخة الاحتياطية (.pcbackup)", "Backup File (.pcbackup)"),
            ["cefd3248"] = ("اختيار ملف", "Choose File"),
            ["c09c9791"] = ("مفتاح الاستعادة من الجهاز القديم", "Recovery Key from the Previous Device"),
            ["c14e3c28"] = ("كلمة مرور جديدة لهذا الجهاز (12 حرفًا على الأقل)", "New Password for This Device (at least 12 characters)"),
            ["43c1c4ad"] = ("تأكيد كلمة المرور الجديدة", "Confirm New Password"),
            ["3a04c2e3"] = ("فحص النسخة وتجهيز الاستعادة", "Verify Backup and Prepare Restore"),
            ["6d956f3a"] = ("تم فحص النسخة. احفظ مفتاح الاستعادة الجديد قبل المتابعة.", "Backup verified. Save the new recovery key before continuing."),
            ["c43d8678"] = ("المفتاح القديم أصبح مخصصًا للنسخة القديمة؛ هذا هو المفتاح الجديد اللازم لاستعادة النسخة على هذا الجهاز مستقبلًا.", "The old key remains associated with the old backup. This new key is required for future restores on this device."),
            ["ea2ccff4"] = ("للتأكيد، اكتب آخر 8 رموز من المفتاح الجديد:", "To confirm, enter the last 8 characters of the new key:"),
            ["fbda5157"] = ("تأكيد الاستعادة وتثبيت البيانات", "Confirm Restore and Install Data"),
            ["209e1917"] = ("إصدارات التاريخ الطبي والنفسي", "Medical and Psychiatric History Versions"),
            ["d60829f6"] = ("تاريخ الحفظ", "Saved Date"),
            ["8cd45972"] = ("الشكوى الأساسية", "Chief Complaint"),
            ["f559f99a"] = ("التاريخ النفسي السابق", "Previous Psychiatric History"),
            ["1290efd6"] = ("مسار الأعراض", "Symptom Course"),
            ["7ceea67e"] = ("التاريخ العائلي والاجتماعي", "Family and Social History"),
            ["d2609d3a"] = ("التاريخ الطبي", "Medical History"),
            ["d3402b10"] = ("عمليات / أمراض مزمنة / حساسية", "Surgeries / Chronic Conditions / Allergies"),
            ["ef96b1b5"] = ("الأدوية الحالية والسابقة", "Current and Previous Medications"),
            ["9d94c1f3"] = ("السجل السريري للمريض", "Patient Clinical Record"),
            ["dbe3f70b"] = ("طباعة الملخص السريري / PDF", "Print Clinical Summary / PDF"),
            ["562a2af5"] = ("التاريخ الطبي والنفسي", "Medical and Psychiatric History"),
            ["808158f4"] = ("مسار الأعراض وتطورها", "Symptom Course and Progression"),
            ["31f89b16"] = ("التاريخ العائلي والاجتماعي والتعليمي والمهني", "Family, Social, Educational, and Occupational History"),
            ["53c7c27c"] = ("ملخص التاريخ الطبي", "Medical History Summary"),
            ["3abe5466"] = ("العمليات والتدخلات السابقة", "Previous Surgeries and Procedures"),
            ["435638ce"] = ("الأمراض المزمنة", "Chronic Conditions"),
            ["2e3649f5"] = ("الحساسية", "Allergies"),
            ["c8b4089d"] = ("الأدوية الحالية", "Current Medications"),
            ["846ffe8b"] = ("الأدوية السابقة", "Previous Medications"),
            ["5c881776"] = ("عرض الإصدارات السابقة", "View Previous Versions"),
            ["9cea13ae"] = ("حفظ إصدار جديد للتاريخ", "Save New History Version"),
            ["9b37f304"] = ("التشخيصات المسجلة", "Recorded Diagnoses"),
            ["609c655f"] = ("وصف التشخيص *", "Diagnosis Description *"),
            ["c0511246"] = ("الكود (اختياري)", "Code (Optional)"),
            ["777adfc0"] = ("نشط", "Active"),
            ["97076e61"] = ("تاريخي", "Historical"),
            ["07709f93"] = ("مستبعد", "Ruled Out"),
            ["509e4f89"] = ("ملاحظات", "Notes"),
            ["10a5a4bf"] = ("التشخيص", "Diagnosis"),
            ["d7b812ce"] = ("الكود", "Code"),
            ["e93547d0"] = ("تسجيل التشخيص", "Record Diagnosis"),
            ["37a10a0c"] = ("سجل الأدوية", "Medication History"),
            ["6124aee0"] = ("اسم الدواء *", "Medication Name *"),
            ["82183ddf"] = ("الجرعة", "Dose"),
            ["730eddcf"] = ("تاريخ البداية", "Start Date"),
            ["8498138e"] = ("تعليمات الطبيب", "Clinician Instructions"),
            ["c402cfa1"] = ("الدواء", "Medication"),
            ["c8627906"] = ("بداية التسجيل", "Record Start"),
            ["20558ea3"] = ("إضافة سجل دواء", "Add Medication Record"),
            ["852e6f3b"] = ("إيقاف الدواء المحدد", "Discontinue Selected Medication"),
            ["d9273a2e"] = ("الخطة العلاجية والأهداف", "Treatment Plan and Goals"),
            ["5f738886"] = ("وصف الخطة", "Plan Description"),
            ["65d82605"] = ("حالة الخطة", "Plan Status"),
            ["ff6509cb"] = ("نشطة", "Active"),
            ["53b0f72d"] = ("متوقفة مؤقتًا", "Paused"),
            ["760b96cb"] = ("مكتملة", "Completed"),
            ["5ddecaae"] = ("متوقفة", "Discontinued"),
            ["dde2cb5b"] = ("تاريخ المراجعة", "Review Date"),
            ["e9669cd9"] = ("إنشاء الخطة", "Create Plan"),
            ["13eb739d"] = ("البداية", "Start"),
            ["bd38e935"] = ("المراجعة", "Review"),
            ["9002bd07"] = ("هدف جديد للخطة المختارة", "New Goal for Selected Plan"),
            ["a824e6d5"] = ("حالة الهدف المحدد", "Selected Goal Status"),
            ["27148256"] = ("لم يبدأ", "Not Started"),
            ["81ca26d9"] = ("جارٍ العمل", "In Progress"),
            ["efc840dc"] = ("تحقق", "Achieved"),
            ["9dd33cce"] = ("متوقف مؤقتًا", "Paused"),
            ["3599c6c6"] = ("ملاحظات المتابعة", "Follow-up Notes"),
            ["2314896d"] = ("إضافة الهدف", "Add Goal"),
            ["045237dd"] = ("تحديث حالة الهدف", "Update Goal Status"),
            ["34ad3bcf"] = ("الهدف", "Goal"),
            ["cf060626"] = ("التقدم", "Progress"),
            ["1fa4f0ac"] = ("الموافقات والإقرارات", "Consents and Acknowledgements"),
            ["695148df"] = ("نوع الموافقة *", "Consent Type *"),
            ["a330d998"] = ("مثل: موافقة على بدء المتابعة أو مشاركة تقرير", "Example: consent to begin follow-up or share a report"),
            ["4929e144"] = ("إصدار النموذج *", "Form Version *"),
            ["a99faf8e"] = ("طريقة التسجيل", "Recording Method"),
            ["8c35fa51"] = ("توقيع ورقي", "Paper Signature"),
            ["fd40738e"] = ("موافقة إلكترونية محلية", "Local Electronic Consent"),
            ["ea6f3abb"] = ("موافقة شفهية موثقة", "Documented Verbal Consent"),
            ["09916d23"] = ("ملاحظات التوثيق", "Documentation Notes"),
            ["58ef49eb"] = ("مستند الموافقة الموقع (اختياري — يجب إضافته أولًا في تبويب المرفقات)", "Signed Consent Document (Optional — Add It First in Attachments)"),
            ["a3939707"] = ("يربط مستند PDF أو صورة بالموافقة في سجل غير قابل للحذف.", "Links a PDF or image document to the consent record, which cannot be deleted."),
            ["1d85b155"] = ("نوع الموافقة", "Consent Type"),
            ["7d3ad782"] = ("إصدار النموذج", "Form Version"),
            ["2e93e427"] = ("تاريخ التسجيل", "Recorded Date"),
            ["58f3a9ff"] = ("مسحوبة", "Withdrawn"),
            ["b8d325de"] = ("مستند التوقيع", "Signed Document"),
            ["8179e030"] = ("تسجيل موافقة", "Record Consent"),
            ["ba55853c"] = ("سحب الموافقة المحددة", "Withdraw Selected Consent"),
            ["c0c992da"] = ("مرفقات المريض", "Patient Attachments"),
            ["b496b4ea"] = ("مرفقات الملف الطبي", "Clinical Record Attachments"),
            ["b11ada6b"] = ("تُشفّر الملفات عند الحفظ ولا تُنشأ نسخة مؤقتة مكشوفة للمعاينة. المعاينة داخل التطبيق حاليًا لصور PNG وJPG فقط؛ ملفات PDF وWEBP تظل محفوظة ومشفرة دون فتح خارجي. الأنواع المقبولة: PDF وPNG وJPG وWEBP، بحد أقصى 50 ميجابايت للملف.", "Files are encrypted when saved and no exposed temporary preview copy is created. In-app preview currently supports PNG and JPG only; PDF and WEBP files remain encrypted and are not opened externally. Accepted types: PDF, PNG, JPG, and WEBP, up to 50 MB per file."),
            ["e391ecbc"] = ("إضافة مرفق مشفّر", "Add Encrypted Attachment"),
            ["f800e6c3"] = ("اسم الملف", "File Name"),
            ["8162f0f2"] = ("الحجم (بايت)", "Size (bytes)"),
            ["0c6ad1da"] = ("تاريخ الإضافة", "Date Added"),
            ["5c452192"] = ("معاينة المحدد", "Preview Selected"),
            ["20cd0a9f"] = ("السجلات التاريخية لا تُستبدل بصمت. تسجيل التشخيصات والأدوية هنا هو توثيق لقرار الطبيب وليس توصية آلية.", "Historical records are never silently overwritten. Diagnoses and medications recorded here document the clinician's decision; they are not automated recommendations."),
            ["d253ee60"] = ("الحقول المخصصة", "Custom Fields"),
            ["c0a2f509"] = ("الحقول المخصصة لملف المريض", "Patient Custom Fields"),
            ["1b2b13aa"] = ("القيم تحفظ كسجلات إضافية بإصدارات مستقلة، ولا تغيّر بيانات الملف الأساسية أو السجلات الطبية السابقة.", "Values are saved as separately versioned additional records and do not change core patient data or previous clinical records."),
            ["f7606f18"] = ("بيانات المريض", "Patient Data"),
            ["de4624c3"] = ("حفظ القيم", "Save Values"),
            ["34d49550"] = ("إدارة الحقول", "Manage Fields"),
            ["a46ccd6d"] = ("إنشاء حقل أو إصدار جديد", "Create Field or New Version"),
            ["7b53a858"] = ("القسم", "Section"),
            ["4644ba83"] = ("بيانات إضافية", "Additional Data"),
            ["bc3aa87a"] = ("اسم الحقل", "Field Name"),
            ["f0182d9f"] = ("نوع القيمة", "Value Type"),
            ["12d47de4"] = ("نص", "Text"),
            ["aa3066ad"] = ("رقم", "Number"),
            ["c2ed9ef1"] = ("تاريخ", "Date"),
            ["8df604bf"] = ("نعم / لا", "Yes / No"),
            ["25d356a5"] = ("ترتيب الظهور", "Display Order"),
            ["2fd906cb"] = ("حقل إلزامي", "Required Field"),
            ["872d9a10"] = ("حفظ تعريف الحقل", "Save Field Definition"),
            ["0276253e"] = ("الحقول النشطة", "Active Fields"),
            ["3f6a9c24"] = ("إلزامي", "Required"),
            ["4bc8e153"] = ("ملاحظة: إصدار تعريف جديد لا يعيد تفسير قيم الإصدار السابق ولا ينسخها تلقائيًا إلى الحقل الجديد.", "Note: A new field definition does not reinterpret previous values or automatically copy them to the new field."),
            ["ca89b575"] = ("إدارة الحسابات", "Finance Management"),
            ["6f615949"] = ("تسجيل التحصيلات والمصروفات ومراجعة الملخص المالي المحلي. جميع المبالغ بالجنيه المصري.", "Record payments and expenses and review the local financial summary. All amounts are in Egyptian pounds."),
            ["fc5f239d"] = ("إجمالي التحصيل", "Total Payments"),
            ["037b5baa"] = ("0.00 ج.م", "EGP 0.00"),
            ["c95b6340"] = ("إجمالي المصروفات", "Total Expenses"),
            ["64c5c701"] = ("الصافي", "Net"),
            ["35bc5ea8"] = ("الفترة من:", "Date From:"),
            ["c5825f5f"] = ("إلى:", "To:"),
            ["2beafc04"] = ("تطبيق الفترة", "Apply Range"),
            ["4e275421"] = ("الفترة شاملة ليوم البداية والنهاية.", "The range includes both the start and end dates."),
            ["48bd78b1"] = ("التحصيلات", "Payments"),
            ["54e0bf3d"] = ("ربط بجلسة (اختياري)", "Link to Session (Optional)"),
            ["d43be91d"] = ("المبلغ (ج.م)", "Amount (EGP)"),
            ["1c38b126"] = ("طريقة الدفع", "Payment Method"),
            ["75cf4f40"] = ("نقدي", "Cash"),
            ["54aaf8b1"] = ("تحويل بنكي", "Bank Transfer"),
            ["35f5f5c4"] = ("بطاقة", "Card"),
            ["9f9fd9e2"] = ("أخرى", "Other"),
            ["fb9c95f7"] = ("تسجيل التحصيل", "Record Payment"),
            ["fc9f6550"] = ("سجل التحصيلات", "Payment History"),
            ["b36d62b8"] = ("طباعة الإيصال المحدد", "Print Selected Receipt"),
            ["adb38f01"] = ("رقم الإيصال", "Receipt Number"),
            ["19a72f0d"] = ("المبلغ", "Amount"),
            ["f2ad3db1"] = ("الطريقة", "Method"),
            ["de3bb621"] = ("المصروفات", "Expenses"),
            ["763f458a"] = ("التصنيف", "Category"),
            ["c04e42e4"] = ("الوصف", "Description"),
            ["50f9309b"] = ("تسجيل المصروف", "Record Expense"),
            ["4603190c"] = ("سجل المصروفات", "Expense History"),
            ["3bbfd266"] = ("تسجيل الدخول", "Sign In"),
            ["e1d71d9b"] = ("إدارة العيادة - دخول الطبيب", "Clinic Management — Clinician Sign In"),
            ["9665431a"] = ("كلمة المرور", "Password"),
            ["cc5fe464"] = ("دخول", "Sign In"),
            ["d0527b3d"] = ("نسيت كلمة المرور؟ استعادة بمفتاح الاستعادة", "Forgot your password? Recover using the recovery key"),
            ["002a47bb"] = ("تظل بيانات العيادة على هذا الجهاز فقط.", "Clinic data stays on this device only."),
            ["57f694b7"] = ("ملف مريض جديد", "New Patient Record"),
            ["dff60b2b"] = ("الاسم الكامل *", "Full Name *"),
            ["c6a42690"] = ("غير محدد", "Unspecified"),
            ["8d0ed7ef"] = ("ذكر", "Male"),
            ["1b497a34"] = ("أنثى", "Female"),
            ["342f4e8b"] = ("رقم الهاتف", "Phone Number"),
            ["a36586f4"] = ("وسيلة التواصل المفضلة", "Preferred Contact Method"),
            ["f1251c8e"] = ("هاتف", "Phone"),
            ["46937876"] = ("العنوان", "Address"),
            ["01f0678c"] = ("شخص للتواصل في الطوارئ (عند الحاجة)", "Emergency Contact (if needed)"),
            ["8c0a3699"] = ("ملاحظة: يتم حفظ البيانات الأساسية فقط هنا. التاريخ الطبي والنفسي والموافقات والحقول المخصصة تُستكمل من وحدات الملف الطبي في المراحل التالية.", "Note: Only basic details are saved here. Medical and psychiatric history, consents, and custom fields are completed in the clinical record modules."),
            ["768db979"] = ("حفظ", "Save"),
            ["fae2a4da"] = ("الوصفات الطبية", "Prescriptions"),
            ["33f606c9"] = ("كل إصدار محفوظ كسجل مستقل. الدواء والجرعة وطريقة الاستخدام تدخل بواسطة الطبيب فقط؛ لا توجد اقتراحات أو حسابات جرعات آلية.", "Each version is saved as a separate record. Medication, dose, and directions are entered by the clinician only; there are no automated suggestions or dose calculations."),
            ["760b8707"] = ("الوصفات المسجلة", "Recorded Prescriptions"),
            ["fc991a92"] = ("الإصدارات السابقة", "Previous Versions"),
            ["bf496fbb"] = ("رقم الإصدار", "Version Number"),
            ["550841ff"] = ("تاريخ الإصدار", "Issue Date"),
            ["5a34d105"] = ("وصفة جديدة", "New Prescription"),
            ["e08e2f91"] = ("ملاحظات الوصفة", "Prescription Notes"),
            ["1ad6f983"] = ("الأدوية والبيانات التي أدخلها الطبيب", "Medication and Details Entered by the Clinician"),
            ["990eb6ae"] = ("اسم الدواء", "Medication Name"),
            ["30235802"] = ("الطريق", "Route"),
            ["8b1f1610"] = ("التكرار", "Frequency"),
            ["d9f0edb2"] = ("تعليمات إضافية", "Additional Instructions"),
            ["1fb13851"] = ("يُحفظ إصدار جديد ولا يُستبدل أي إصدار سابق.", "A new version is saved; no previous version is replaced."),
            ["968e98df"] = ("إصدار جديد من المحددة", "New Version from Selected"),
            ["2bf89897"] = ("حفظ الإصدار", "Save Version"),
            ["3e7022f2"] = ("طباعة الإصدار المحدد", "Print Selected Version"),
            ["ffa45ffd"] = ("الطباعة تتم محليًا عبر طابعة Windows؛ يمكن اختيار Microsoft Print to PDF من نافذة الطباعة.", "Printing is performed locally through a Windows printer. Select Microsoft Print to PDF in the print dialog to save a PDF."),
            ["95bab52f"] = ("التحقق من مفتاح الاستعادة", "Verify Recovery Key"),
            ["4ee11d55"] = ("أدخل مفتاح الاستعادة المرفق بالنسخة الاحتياطية لإثبات إمكانية فك تغليف مفتاح قاعدة البيانات.", "Enter the recovery key supplied with the backup to verify that the database key can be unwrapped."),
            ["9d061abd"] = ("استعادة الوصول", "Recover Access"),
            ["816dbe74"] = ("أدخل مفتاح الاستعادة القديم ثم اختر كلمة مرور جديدة.", "Enter the old recovery key, then choose a new password."),
            ["35a888b1"] = ("مفتاح الاستعادة (64 رمزًا)", "Recovery Key (64 characters)"),
            ["b7ac4482"] = ("كلمة المرور الجديدة", "New Password"),
            ["48609e35"] = ("تأكيد كلمة المرور", "Confirm Password"),
            ["b5690a78"] = ("استعادة وإعادة ضبط كلمة المرور", "Recover and Reset Password"),
            ["3be817f9"] = ("مفتاح استعادة جديد - احفظه الآن", "New Recovery Key — Save It Now"),
            ["f1243e05"] = ("اكتب آخر 8 رموز للتأكيد", "Enter the Last 8 Characters to Confirm"),
            ["0145cead"] = ("انتهاء ومتابعة", "Finish and Continue"),
            ["7c05845a"] = ("جلسة سريرية جديدة", "New Clinical Session"),
            ["ec13a90d"] = ("نوع الجلسة", "Session Type"),
            ["71d24fa9"] = ("جلسة متابعة", "Follow-up Session"),
            ["9dde533f"] = ("جلسة أولى", "Initial Session"),
            ["f5b70b12"] = ("جلسة تقييم", "Assessment Session"),
            ["8bc55e83"] = ("شكوى المريض / الملاحظات الذاتية", "Patient Complaint / Subjective Notes"),
            ["e62d73ca"] = ("التقييم السريري للطبيب", "Clinician's Clinical Assessment"),
            ["c0b73aa0"] = ("التطور منذ الجلسة السابقة", "Progress Since Previous Session"),
            ["a1bd3c43"] = ("الأهداف العلاجية", "Treatment Goals"),
            ["d4bd86bc"] = ("الخطة", "Plan"),
            ["ab638ea3"] = ("المتابعة المقبلة", "Next Follow-up"),
            ["d55f47b8"] = ("حفظ مسودة الجلسة", "Save Session Draft"),
            ["e3b9e44a"] = ("إصدارات ملاحظات الجلسة", "Session Note Versions"),
            ["376b3c6d"] = ("سجل إصدارات ملاحظات الجلسة", "Session Note Version History"),
            ["e7fa82c2"] = ("الإصدار الحالي", "Current Version"),
            ["39918369"] = ("معاينة مختصرة", "Short Preview"),
            ["1ae19309"] = ("الملاحظات الذاتية", "Subjective Notes"),
            ["af1fbbfd"] = ("التقييم السريري", "Clinical Assessment"),
            ["dfc6c526"] = ("التطور", "Progress"),
            ["bdef7aa5"] = ("الأهداف", "Goals"),
            ["165042ac"] = ("المتابعة", "Follow-up"),
            ["3cb2c9a7"] = ("الإعداد الأول", "Initial Setup"),
            ["f4325029"] = ("إعداد العيادة لأول مرة", "Set Up Clinic for the First Time"),
            ["be0992f3"] = ("أنشئ كلمة مرور الطبيب واحفظ مفتاح الاستعادة خارج هذا الجهاز.", "Create the clinician password and store the recovery key away from this device."),
            ["b8bf5162"] = ("كلمة مرور الطبيب (12 حرفًا على الأقل)", "Clinician Password (at least 12 characters)"),
            ["5a065f63"] = ("إنشاء الحماية المحلية", "Set Up Local Security"),
            ["ee2052e0"] = ("استعادة نسخة احتياطية من جهاز آخر", "Restore Backup from Another Device"),
            ["f4ba6d9c"] = ("مفتاح الاستعادة - يظهر مرة واحدة", "Recovery Key — Shown Once"),
            ["5f9af15b"] = ("اكتبه واحفظه في مكان آمن خارج الكمبيوتر. من يملكه يستطيع استعادة مفتاح قاعدة البيانات.", "Write it down and store it securely away from this computer. Anyone who has it can recover the database key."),
            ["609d34ed"] = ("للتأكيد، اكتب آخر 8 رموز من المفتاح:", "To confirm, enter the last 8 characters of the key:"),
            ["58a06241"] = ("حفظ المفتاح والمتابعة", "Save Key and Continue"),
            ["9ae00e5a"] = ("لا تستخدم بيانات مرضى حقيقية قبل اكتمال اختبار التشفير والاستعادة ومراجعة الأمان.", "Do not enter real patient data until encryption and recovery testing and the security review are complete"),
            ["a76ce029"] = ("العربية", "Arabic"),
            ["234b0fee"] = ("اختر مريضًا أولًا.", "Select a patient first."),
            ["5a0d1557"] = ("اختر مريضًا من الجدول أولًا.", "Select a patient from the table first."),
            ["6d6dcfcb"] = ("اسم المريض مطلوب.", "Patient name is required."),
            ["4597d4f2"] = ("بيانات ناقصة", "Missing Information"),
            ["0e5c5326"] = ("كلمتا المرور غير متطابقتين.", "The passwords do not match."),
            ["43331350"] = ("رمز التأكيد غير صحيح. تأكد من حفظ مفتاح الاستعادة.", "The confirmation code is incorrect. Make sure you have saved the recovery key."),
            ["05e5eb31"] = ("خطأ في بدء التشغيل", "Startup Error"),
            ["ab05d1e3"] = ("تعذر تشغيل النظام بأمان.", "The system could not start safely."),
            ["0a8e4214"] = ("البرنامج مفتوح بالفعل على هذا الجهاز. استخدم النافذة الحالية بدل فتح نسخة ثانية.", "The application is already open on this device. Use the existing window instead of opening another instance."),
            ["2f24265b"] = ("هذا البرنامج مخصص لنظام Windows.", "This application is designed for Windows."),
            ["55163343"] = ("خطأ", "Error"),
            ["05a584e5"] = ("معلومة", "Information"),
            ["43c829e4"] = ("تأكيد", "Confirm"),
            ["53e5cc51"] = ("تأكيد المفتاح", "Confirm Recovery Key"),
            ["46687a52"] = ("انتظر {0} ثانية قبل المحاولة التالية.", "Wait {0} seconds before the next attempt."),
            ["7550ea36"] = ("كلمة المرور غير صحيحة أو المحاولات مؤجلة. انتظر {0} ثانية.", "The password is incorrect or attempts are delayed. Wait {0} seconds."),
            ["587d068b"] = ("لم يتم الرجوع إلى قاعدة بيانات غير مشفرة.", "The application did not fall back to an unencrypted database."),
            ["d6225023"] = ("تعذر إتمام العملية.", "The operation could not be completed."),
            ["99259f03"] = ("تم الحفظ", "Saved"),
            ["9f0279c5"] = ("تم الإرسال", "Sent"),
            ["8ebd14dc"] = ("تعذر تشغيل النظام بأمان.\n\n{0}: {1}\n\nلم يتم الرجوع إلى قاعدة بيانات غير مشفرة.", "The system could not start safely.\n\n{0}: {1}\n\nThe application did not fall back to an unencrypted database."),
            ["157783c5"] = ("تعذر إعادة فتح العيادة بأمان.\n{0}: {1}", "The clinic could not be reopened safely.\n{0}: {1}"),
            ["e138eded"] = ("سيتم أرشفة الملف وليس حذفه. هل تريد المتابعة؟", "The record will be archived, not deleted. Do you want to continue?"),
            ["fc0e97ab"] = ("تأكيد الأرشفة", "Confirm Archive"),
            ["5a70b86f"] = ("لا يمكن تعديل السجل السريري لملف مؤرشف.", "The clinical record of an archived patient cannot be edited."),
            ["422042c7"] = ("لا يمكن تعديل الحقول لملف مؤرشف.", "Custom fields of an archived patient cannot be edited."),
            ["28aaf09f"] = ("لا يمكن إصدار وصفة لملف مؤرشف.", "A prescription cannot be issued for an archived patient."),
            ["c6d48b90"] = ("لا يمكن إضافة تقييم إلى ملف مؤرشف.", "An assessment cannot be added to an archived patient."),
            ["dc46bc91"] = ("افتح تبويب المرضى وحدد ملف مريض نشط أولًا.", "Open the Patients tab and select an active patient record first."),
            ["8ec1073b"] = ("اختر جلسة من الجدول أولًا.", "Select a session from the table first."),
            ["bed6611e"] = ("تعذر تحميل الجلسة أو ملف المريض.", "The session or patient record could not be loaded."),
            ["ac546085"] = ("لا يمكن تعديل جلسة مرتبطة بملف مريض مؤرشف.", "A session linked to an archived patient cannot be edited."),
            ["c4b132ea"] = ("لا يمكن تعديل جلسة مكتملة أو ملغاة.", "A completed or cancelled session cannot be edited."),
            ["c989a9b6"] = ("تم حفظ إصدار جديد. الملاحظات السابقة ما زالت محفوظة في سجل الإصدارات.", "A new version was saved. Previous notes remain in the version history."),
            ["23fefd5a"] = ("اختر جلسة أولًا.", "Select a session first."),
            ["1fdbcba9"] = ("الجلسة مكتملة أو ملغاة بالفعل.", "The session is already completed or cancelled."),
            ["79d0b077"] = ("إكمال", "Complete"),
            ["09e04573"] = ("هل تريد {0} الجلسة المحددة؟ لن يمكن تعديل ملاحظاتها بعد ذلك.", "Do you want to {0} the selected session? Its notes cannot be edited afterward."),
            ["d2ec2acd"] = (" تم حذف {0} نسخة تلقائية تجاوزت فترة الاحتفاظ.", " {0} automatic backup(s) outside the retention period were removed."),
            ["a74ce119"] = ("تم إنشاء النسخة وفحص {0} ملف بالبصمات ومفتاح التثبيت الحالي. لم يُختبر مفتاح الاستعادة.\n{1}", "The backup was created and {0} files were checked using hashes and the current installation key. The recovery key has not been tested.\n{1}"),
            ["70718c0d"] = ("تم التحقق من البصمات والتشفير ومفتاح الاستعادة. التاريخ: {0:dd/MM/yyyy HH:mm}. الملفات: {1}. لم تُجرَ استعادة فعلية.", "Hashes, encryption, and the recovery key were verified. Date: {0:dd/MM/yyyy HH:mm}. Files: {1}. No actual restore was performed."),
            ["5fbace70"] = ("تمت الاستعادة والتحقق. نسخة ما قبل الاستعادة محفوظة هنا:\n{0}", "Restore and verification completed. The pre-restore safety copy is saved here:\n{0}"),
            ["f4d7babf"] = ("لديك موعد محجوز يبدأ الساعة {0:HH:mm}.", "You have a booked appointment starting at {0:HH:mm}."),
            ["313ff9a4"] = ("تعذر إتمام العملية.\n{0}: {1}", "The operation could not be completed.\n{0}: {1}"),
            ["0630f091"] = ("عدد المواعيد: {0}", "Appointment count: {0}"),
            ["b3eab968"] = ("اختر المريض.", "Select a patient."),
            ["c6e00a68"] = ("أدخل تاريخًا ووقتًا صحيحين بصيغة HH:mm.", "Enter a valid date and time in HH:mm format."),
            ["51a97242"] = ("بيانات غير صحيحة", "Invalid Data"),
            ["ce307356"] = ("مدة الموعد يجب أن تكون من 5 إلى 600 دقيقة.", "Appointment duration must be between 5 and 600 minutes."),
            ["08403525"] = ("اختيار واحد", "Single Choice"),
            ["3a64bdfe"] = ("عدد القوالب النشطة: {0}. حفظ التعديلات ينشئ إصدارًا جديدًا ولا يغير النتائج القديمة.", "Active templates: {0}. Saving edits creates a new version and does not change previous results."),
            ["32e87655"] = ("اختر ملف النسخة الاحتياطية أولًا.", "Select a backup file first."),
            ["4c81e85a"] = ("كلمتا المرور الجديدتان غير متطابقتين.", "The new passwords do not match."),
            ["1bd1ecb7"] = ("جارٍ فحص الأرشيف والبصمات وتشفير قاعدة البيانات والمرفقات...", "Verifying the archive, hashes, database encryption, and attachments..."),
            ["a5f357b2"] = ("الفحص اكتمل. احفظ المفتاح الجديد خارج هذا الجهاز ثم أكد آخر 8 رموز.", "Verification completed. Save the new key away from this device, then confirm its last 8 characters."),
            ["b2e343e8"] = ("تعذر تجهيز الاستعادة: {0} — {1}", "Could not prepare the restore: {0} — {1}"),
            ["5916576c"] = ("لم تكتمل الاستعادة: {0} — {1}", "Restore did not complete: {0} — {1}"),
            ["a301c064"] = ("المريض: {0}  •  رقم الملف: {1}  •  عدد الإصدارات: {2}", "Patient: {0}  •  Record number: {1}  •  Versions: {2}"),
            ["8533e5cb"] = ("العمليات: {0}\nالأمراض المزمنة: {1}\nالحساسية: {2}", "Surgeries: {0}\nChronic conditions: {1}\nAllergies: {2}"),
            ["52973a16"] = ("الحالية: {0}\nالسابقة: {1}", "Current: {0}\nPrevious: {1}"),
            ["ffcd2042"] = ("الإصدار الحالي: {0} — {1:dd/MM/yyyy HH:mm}. أي حفظ سينشئ إصدارًا جديدًا.", "Current version: {0} — {1:dd/MM/yyyy HH:mm}. Saving will create a new version."),
            ["c68943eb"] = ("تم حفظ الإصدار {0}. السجل السابق ما زال محفوظًا.", "Version {0} was saved. The previous record is still preserved."),
            ["9c3b30a0"] = ("{0} — الإصدار {1}", "{0} — Version {1}"),
            ["6d73f778"] = ("الإصدار {0} — {1:dd/MM/yyyy}", "Version {0} — {1:dd/MM/yyyy}"),
            ["5b98327f"] = ("تم حفظ المرفق مشفّرًا: {0} ({1:N0} بايت).", "Attachment encrypted and saved: {0} ({1:N0} bytes)."),
            ["fc755624"] = ("تم تسجيل التحصيل. رقم الإيصال: {0}", "Payment recorded. Receipt number: {0}"),
            ["50ea7161"] = ("الفترة: {0:dd/MM/yyyy} إلى {1:dd/MM/yyyy} — {2} تحصيل و{3} مصروف", "Period: {0:dd/MM/yyyy} to {1:dd/MM/yyyy} — {2} payments and {3} expenses"),
            ["c43d333f"] = ("رقم الإيصال: {0}", "Receipt number: {0}"),
            ["f416909d"] = ("اسم المريض: {0}", "Patient name: {0}"),
            ["9703ede7"] = ("المبلغ المستلم: {0}", "Amount received: {0}"),
            ["4036a4da"] = ("تاريخ التحصيل: {0:dd/MM/yyyy HH:mm}", "Payment date: {0:dd/MM/yyyy HH:mm}"),
            ["ec2e9bb6"] = ("طريقة الدفع: {0}", "Payment method: {0}"),
            ["1cde647f"] = ("مرجع الجلسة: {0:D}", "Session reference: {0:D}"),
            ["c0d090a7"] = ("ملاحظات: {0}", "Notes: {0}"),
            ["f5c51248"] = ("تعديل بيانات المريض", "Edit Patient Details"),
            ["183ea4e5"] = ("إنشاء إصدار جديد — الإصدار التالي بعد {0}", "Create New Version — Next version after {0}"),
            ["1e545762"] = ("تعذر حفظ الوصفة.\n{0}: {1}", "Could not save the prescription.\n{0}: {1}"),
            ["dadc1512"] = ("تعذرت طباعة الوصفة.\n{0}: {1}", "Could not print the prescription.\n{0}: {1}"),
            ["6bf5f590"] = ("المريض: {0}    رقم الملف: {1}", "Patient: {0}    Record number: {1}"),
            ["b11f73de"] = ("تاريخ الإصدار: {0:dd/MM/yyyy HH:mm}    رقم الإصدار: {1}", "Issue date: {0:dd/MM/yyyy HH:mm}    Version: {1}"),
            ["d191b8db"] = ("ملاحظات الطبيب: {0}", "Clinician notes: {0}"),
            ["6f05b6e1"] = ("الجرعة المدخلة: {0}    الطريق: {1}    التكرار: {2}    المدة: {3}", "Entered dose: {0}    Route: {1}    Frequency: {2}    Duration: {3}"),
            ["9abee25e"] = ("تعليمات الطبيب: {0}", "Clinician instructions: {0}"),
            ["0484a9a6"] = ("أدخل مفتاح الاستعادة الكامل.", "Enter the complete recovery key."),
            ["6ba6aefb"] = ("رمز التأكيد غير صحيح. احفظ مفتاح الاستعادة الجديد قبل المتابعة.", "The confirmation code is incorrect. Save the new recovery key before continuing."),
            ["dcef69dc"] = ("المريض: {0} | رقم الملف: {1}", "Patient: {0} | Record number: {1}"),
            ["381d2153"] = ("المريض: {0}  •  نوع الجلسة: {1}  •  عدد الإصدارات: {2}", "Patient: {0}  •  Session type: {1}  •  Versions: {2}"),
            ["c911a892"] = ("استعادة النسخة على جهاز جديد تحتاج إلى ترخيص ومكتبات SQLCipher الرسمية أولًا.", "Restoring a backup on a new device first requires the appropriate license and official SQLCipher libraries."),
            ["9cafc407"] = ("متطلبات الاستعادة", "Restore Requirements"),
            ["0ea6ae96"] = ("إصدار جديد", "New Version"),
            ["f01a31fa"] = ("موافقة شفوية موثقة", "Documented Verbal Consent"),
            ["274e5d84"] = ("الدرجة التي أدخلها الطبيب", "Clinician-entered score"),
            ["dfa34040"] = ("قفل التطبيق", "Lock Application"),
            ["b964b9fe"] = ("تأكيد حالة الجلسة", "Confirm Session Status"),
            ["c61545be"] = ("لا توجد إصدارات ملاحظات لهذه الجلسة.", "No note versions exist for this session."),
            ["0fea0b97"] = ("أضف مريضًا نشطًا أولًا.", "Add an active patient first."),
            ["22a83c67"] = ("اختر موعدًا أولًا.", "Select an appointment first."),
            ["045687c5"] = ("تم إنشاء النسخة التلقائية والتحقق من بصماتها وتشفيرها بمفتاح التثبيت الحالي؛ لم يُختبر مفتاح الاستعادة.", "The automatic backup was created and its hashes and encryption were verified with the current installation key. The recovery key was not tested."),
            ["f4d7e85c"] = ("نسخة اليوم موجودة واجتازت فحص البصمات والتشفير بمفتاح التثبيت الحالي؛ لم يُختبر مفتاح الاستعادة.", "Today's backup already exists and passed hash and encryption checks with the current installation key. The recovery key was not tested."),
            ["6205baa4"] = ("تعذر إكمال النسخ التلقائي. سيُعاد المحاولة لاحقًا؛ استخدم النسخ اليدوي عند الحاجة.", "The automatic backup could not be completed. It will be retried later; use a manual backup when needed."),
            ["35c7ba66"] = ("جارٍ إنشاء نسخة متسقة والتحقق من ملفاتها...", "Creating a consistent backup and verifying its files..."),
            ["fd05fcc8"] = ("فشل إنشاء النسخة: ", "Backup creation failed: "),
            ["e14b7500"] = ("فشل التحقق: ", "Verification failed: "),
            ["1a824812"] = ("سيتم استبدال بيانات العيادة الحالية بمحتويات النسخة المختارة. سيُنشئ البرنامج نسخة أمان من الوضع الحالي أولًا. هل تريد المتابعة؟", "The current clinic data will be replaced with the selected backup. The application will first create a safety copy of the current data. Do you want to continue?"),
            ["a2cef54d"] = ("تأكيد الاستعادة", "Confirm Restore"),
            ["6d8670bb"] = ("جارٍ التحقق وإنشاء نسخة أمان ثم الاستعادة...", "Verifying, creating a safety copy, and restoring..."),
            ["7b5a5ce0"] = ("فشلت الاستعادة ولم يُعلن اكتمالها: ", "Restore failed and was not reported as complete: "),
            ["89d020ca"] = ("تذكير موعد محلي", "Local Appointment Reminder"),
            ["5d99de34"] = ("لا توجد مواعيد في الفترة المحددة.", "There are no appointments in the selected period."),
            ["03987cfb"] = ("محجوز", "Booked"),
            ["6b2974d8"] = ("ملغي", "Cancelled"),
            ["1bb468e6"] = ("أعيدت جدولته", "Rescheduled"),
            ["7996cb5a"] = ("غير معروف", "Unknown"),
            ["4c8de673"] = ("لا توجد قوالب نشطة. أنشئ قالبًا أولًا من الجزء الأيمن.", "There are no active templates. Create a template in the right panel first."),
            ["5982f4d9"] = ("تم حفظ إصدار جديد من القالب. الإصدارات المستخدمة سابقًا لم تتغير.", "A new template version was saved. Previously used versions were not changed."),
            ["1928d33b"] = ("اختر قالبًا نشطًا قبل بدء التقييم.", "Select an active template before starting the assessment."),
            ["0568039f"] = ("نعم", "Yes"),
            ["14d64fdc"] = ("لا", "No"),
            ["4def1fdd"] = ("أنشئ أو اختر قالب تقييم نشط أولًا.", "Create or select an active assessment template first."),
            ["250ca5ac"] = ("الدرجة الإجمالية المدخلة ليست رقمًا صالحًا.", "The entered total score is not a valid number."),
            ["a49657c9"] = ("تم حفظ التقييم وربطه بإصدار القالب المستخدم.", "The assessment was saved and linked to the template version used."),
            ["f39db8a0"] = ("مرحلة تجهيز النسخة غير موجودة. أعد فحص النسخة.", "The prepared backup stage is missing. Verify the backup again."),
            ["0a060d0c"] = ("جارٍ تثبيت قاعدة البيانات والمرفقات والتحقق النهائي...", "Installing the database and attachments and performing final verification..."),
            ["0d0471e6"] = ("لا يوجد تاريخ سريري مسجل بعد. أول حفظ سيُنشئ الإصدار 1.", "No clinical history has been recorded yet. The first save will create version 1."),
            ["22b7e9ad"] = ("لا توجد إصدارات سابقة للتاريخ الطبي والنفسي.", "There are no previous medical and psychiatric history versions."),
            ["8d6f8c60"] = ("تم حفظ إصدار جديد من التاريخ الطبي والنفسي.", "A new medical and psychiatric history version was saved."),
            ["dc76ecb6"] = ("أدخل وصف الخطة العلاجية.", "Enter a description of the treatment plan."),
            ["b62971f4"] = ("تم إنشاء الخطة العلاجية.", "The treatment plan was created."),
            ["2b42a07d"] = ("اختر خطة علاجية أولًا.", "Select a treatment plan first."),
            ["f8838354"] = ("تمت إضافة الهدف للخطة.", "The goal was added to the plan."),
            ["54d791dc"] = ("اختر هدفًا من الجدول أولًا.", "Select a goal from the table first."),
            ["07f16a31"] = ("تم تحديث متابعة الهدف.", "Goal progress was updated."),
            ["d2748f82"] = ("تم تسجيل الموافقة مع الاحتفاظ بنوع النموذج وإصداره وتاريخ التسجيل.", "The consent was recorded with its form type, version, and recorded date."),
            ["e33888e5"] = ("اختر موافقة من السجل أولًا.", "Select a consent record first."),
            ["40a21f50"] = ("تم سحب هذه الموافقة بالفعل.", "This consent has already been withdrawn."),
            ["12e40214"] = ("سيتم تسجيل سحب الموافقة مع الاحتفاظ بسجلها. هل تريد المتابعة؟", "The consent withdrawal will be recorded while retaining its history. Do you want to continue?"),
            ["b51b6d69"] = ("تم تسجيل سحب الموافقة. لم يتم حذف السجل الأصلي.", "The consent withdrawal was recorded. The original record was not deleted."),
            ["2412d423"] = ("تم تسجيل التشخيص.", "The diagnosis was recorded."),
            ["50b20699"] = ("تمت إضافة سجل الدواء. أدخل البيانات كما قررها الطبيب.", "The medication record was added. Details are entered as determined by the clinician."),
            ["bb5f1e35"] = ("حدد سجل دواء أولًا.", "Select a medication record first."),
            ["bda1bf6d"] = ("سيتم تسجيل الدواء كموقوف مع الاحتفاظ بسجله. هل تريد المتابعة؟", "The medication will be marked as discontinued while retaining its history. Do you want to continue?"),
            ["222591aa"] = ("تم تسجيل إيقاف الدواء.", "Medication discontinuation was recorded."),
            ["7a1d4221"] = ("تم إرسال الملخص إلى الطابعة المختارة. يمكن اختيار Microsoft Print to PDF لحفظ نسخة PDF محلية.", "The summary was sent to the selected printer. You can choose Microsoft Print to PDF to save a local PDF copy."),
            ["0e92e6c3"] = ("الملخص الطبي والنفسي", "Medical and Psychiatric Summary"),
            ["712da76c"] = ("تاريخ استخراج التقرير", "Report Generated On"),
            ["787d1599"] = ("لا يوجد تاريخ طبي أو نفسي مسجل.", "No medical or psychiatric history has been recorded."),
            ["3f99073d"] = ("العمليات السابقة", "Previous Surgeries"),
            ["6021d559"] = ("رقم إصدار التاريخ", "History Version"),
            ["c3ee420a"] = ("لا توجد تشخيصات مسجلة.", "No diagnoses have been recorded."),
            ["b0ebe3ca"] = ("لا توجد سجلات أدوية.", "No medication records have been recorded."),
            ["a645e9c5"] = ("الجرعة المسجلة", "Recorded Dose"),
            ["9f1a3fc9"] = ("التعليمات", "Instructions"),
            ["f29b3975"] = ("تاريخ النهاية", "End Date"),
            ["35e7b208"] = ("الخطط العلاجية والأهداف", "Treatment Plans and Goals"),
            ["aaf9bf81"] = ("لا توجد خطط علاجية مسجلة.", "No treatment plans have been recorded."),
            ["b1ad7684"] = ("تاريخ البدء", "Start Date"),
            ["eed5b2bc"] = ("موعد المراجعة", "Review Date"),
            ["a838ea85"] = ("حالة التقدم", "Progress Status"),
            ["e8ce1a93"] = ("ملاحظات المراجعة", "Review Notes"),
            ["1a28ec86"] = ("التقييمات المسجلة", "Recorded Assessments"),
            ["94d07488"] = ("لا توجد تقييمات مسجلة.", "No assessments have been recorded."),
            ["fa53f05c"] = ("اسم التقييم", "Assessment Name"),
            ["9f5e4f3b"] = ("غير مسجلة", "Not Recorded"),
            ["a1f9d12b"] = ("لا توجد وصفات مسجلة.", "No prescriptions have been recorded."),
            ["88364eb7"] = ("الوصفة", "Prescription"),
            ["80b223f3"] = ("الجرعة المدخلة", "Entered Dose"),
            ["2f53d9f6"] = ("لا توجد موافقات مسجلة.", "No consents have been recorded."),
            ["9354d7c3"] = ("تم سحب الموافقة", "Consent Withdrawn"),
            ["26c0b697"] = ("سارية حسب السجل", "Active According to Record"),
            ["eba4819a"] = ("المرفقات", "Attachments"),
            ["b7a615f1"] = ("لا توجد مرفقات.", "There are no attachments."),
            ["e7c33cb7"] = ("ملف", "File"),
            ["23fe8f44"] = ("هذا الملخص يعرض البيانات المسجلة في النظام وقت الطباعة، ولا يضيف تشخيصًا أو توصية طبية تلقائية.", "This summary displays the information recorded in the system at print time. It does not add an automated diagnosis or medical recommendation."),
            ["af58edcd"] = ("ملفات PDF وصور|*.pdf;*.png;*.jpg;*.jpeg;*.webp|كل الملفات|*.*", "PDF and image files|*.pdf;*.png;*.jpg;*.jpeg;*.webp|All files|*.*"),
            ["a407e902"] = ("الملف المحدد غير موجود.", "The selected file does not exist."),
            ["a88a8930"] = ("حجم المرفق يجب أن يكون أكبر من صفر ولا يتجاوز 50 ميجابايت.", "Attachment size must be greater than zero and no more than 50 MB."),
            ["e9b93b23"] = ("جارٍ تشفير المرفق وحفظه...", "Encrypting and saving attachment..."),
            ["9997a25d"] = ("تعذر حفظ المرفق.", "The attachment could not be saved."),
            ["4fbc9a0f"] = ("تم تحديث قائمة المرفقات.", "The attachment list was refreshed."),
            ["c46c63f6"] = ("اختر مرفقًا من القائمة أولًا.", "Select an attachment from the list first."),
            ["e0b72a80"] = ("المعاينة الداخلية متاحة حاليًا لصور PNG وJPG فقط. ملف PDF أو WEBP سيظل مشفرًا داخل النظام ولن يتم فتحه في برنامج خارجي.", "In-app preview currently supports PNG and JPG images only. PDF and WEBP files remain encrypted in the application and are not opened in external software."),
            ["cfb83e2a"] = ("نوع الملف غير مدعوم للمعاينة", "File Type Not Supported for Preview"),
            ["eed6dfd5"] = ("جارٍ فك تشفير الصورة في الذاكرة والتحقق من بصمتها...", "Decrypting the image in memory and verifying its hash..."),
            ["e0fd3730"] = ("انتهت المعاينة. لم يتم إنشاء ملف مؤقت غير مشفر.", "Preview closed. No unencrypted temporary file was created."),
            ["37771849"] = ("تعذر معاينة المرفق أو فشل التحقق منه.", "The attachment could not be previewed or its integrity check failed."),
            ["e7580555"] = ("نوع الصورة غير مدعوم للمعاينة الداخلية.", "This image type is not supported for in-app preview."),
            ["e3d7d2bc"] = ("ملف الصورة لا يحتوي على إطار صالح.", "The image file does not contain a valid frame."),
            ["7e784c9e"] = ("أبعاد الصورة أكبر من حد المعاينة الآمن.", "The image dimensions exceed the safe preview limit."),
            ["9521197c"] = ("لا توجد حقول مخصصة حتى الآن. افتح تبويب إدارة الحقول لإنشاء أول حقل.", "There are no custom fields yet. Open the Manage Fields tab to create the first field."),
            ["779c7181"] = ("تم حفظ القيم كسجل جديد. القيم السابقة ما زالت محفوظة.", "The values were saved as a new record. Previous values are still preserved."),
            ["0eed0253"] = ("تم حفظ الحقول المخصصة.", "Custom fields were saved."),
            ["a6529bce"] = ("اختر نوع الحقل.", "Select a field type."),
            ["5e3a6dd0"] = ("ترتيب الظهور يجب أن يكون رقمًا صحيحًا.", "Display order must be a whole number."),
            ["f7ba9eba"] = ("بيانات غير صالحة", "Invalid Data"),
            ["daedc4b0"] = ("تم إنشاء إصدار جديد. قيم التعريف السابق محفوظة ولن تُنقل تلقائيًا.", "A new version was created. Previous definition values are preserved and will not be copied automatically."),
            ["eb497c1d"] = ("اختر المريض أولًا.", "Select a patient first."),
            ["0da5d9e6"] = ("أدخل مبلغًا صحيحًا أكبر من صفر وبحد أقصى منزلتين عشريتين.", "Enter a valid amount greater than zero with no more than two decimal places."),
            ["dbd0a406"] = ("تم تسجيل المصروف.", "Expense recorded."),
            ["fc856ebe"] = ("تاريخ البداية يجب ألا يكون بعد تاريخ النهاية.", "The start date must not be later than the end date."),
            ["169cf74a"] = ("اختر تاريخ نهاية أسبق بيوم واحد.", "Choose an end date at least one day later."),
            ["f7ab12ad"] = ("اختر إيصالًا من سجل التحصيلات أولًا.", "Select a receipt from the payment history first."),
            ["2e580a3a"] = ("إيصال استلام", "Payment Receipt"),
            ["a066f42e"] = ("عيادة الطبيب النفسي", "Psychiatry Clinic"),
            ["df068970"] = ("توقيع المستلم: ____________________", "Received By: ____________________"),
            ["47f28540"] = (" ج.م", " EGP"),
            ["3134d502"] = ("إنشاء وصفة جديدة", "Create New Prescription"),
            ["a4b8fc10"] = ("اختر وصفة مسجلة أولًا.", "Select a recorded prescription first."),
            ["dabcbafa"] = ("تم تحميل أحدث إصدار. الحفظ سينشئ إصدارًا جديدًا دون تعديل السابق.", "The latest version was loaded. Saving creates a new version without changing the previous one."),
            ["f2ed38b5"] = ("تم إنشاء إصدار جديد. الإصدارات السابقة لم تتغير.", "A new version was created. Previous versions were not changed."),
            ["46a883f1"] = ("تم حفظ الوصفة كإصدار أول.", "The prescription was saved as its first version."),
            ["52539020"] = ("اختر وصفة أو إصدارًا للطباعة.", "Select a prescription or version to print."),
            ["72b6f67a"] = ("تم إرسال الوصفة إلى الطابعة المختارة.", "The prescription was sent to the selected printer."),
            ["6dc799ba"] = ("تعذرت الطباعة.", "Printing failed."),
            ["8f20a16e"] = ("وصفة طبية", "Medical Prescription"),
            ["780d5e99"] = ("هذه الوصفة سجل لما أدخله الطبيب، ولا يتضمن البرنامج توصية دوائية أو مراجعة تلقائية للجرعات.", "This prescription records information entered by the clinician. The application does not provide medication recommendations or automatic dose review."),
            ["9bd65f8e"] = ("مراجعة ملاحظات الجلسة — إصدار جديد", "Revise Session Notes — New Version"),
            ["26c5f06b"] = ("مدة الجلسة يجب أن تكون من 5 إلى 600 دقيقة.", "Session duration must be between 5 and 600 minutes."),
            ["1b9ae0bb"] = ("English", "English"),
            ["d3049dcc"] = ("تعذر إكمال النسخ التلقائي. سيُعاد المحاولة لاحقًا؛ استخدم النسخ اليدوي عند الحاجة. ", "The automatic backup could not be completed. It will be retried later; use a manual backup when needed. "),
            ["db6e6bd7"] = ("المظهر", "Appearance"),
            ["6afc138a"] = ("مطابق للنظام", "Match Windows"),
            ["89b46684"] = ("فاتح", "Light"),
            ["ec4b602a"] = ("داكن", "Dark"),
            ["fb2b76ce"] = ("تباين مرتفع", "High contrast"),
            ["0fd88856"] = ("اختيار المظهر", "Choose appearance"),
            ["f5496a64"] = ("اختيار اللغة", "Choose language"),
            ["67be07fd"] = ("كلمة مرور الطبيب", "Clinician password"),
            ["430b58e2"] = ("مفتاح الاستعادة", "Recovery key"),
            ["aa137ef1"] = ("رمز تأكيد الاستعادة", "Recovery confirmation code"),
            ["c2b3bc62"] = ("قائمة المرضى", "Patient list"),
            ["e7954f57"] = ("قائمة الجلسات", "Session list"),
            ["c1b049a7"] = ("قائمة المواعيد", "Appointment list"),
            ["e0ff4840"] = ("معاينة مستند PDF", "PDF document preview"),
            ["f8994b36"] = ("السابق", "Previous"),
            ["39139437"] = ("التالي", "Next"),
            ["11b5be8c"] = ("صفحة 0 من 0", "Page 0 of 0"),
            ["d5da3e0f"] = ("صفحة 1 من {0}", "Page 1 of {0}"),
            ["1a1c2c0d"] = ("صفحة {0} من {1}", "Page {0} of {1}"),
            ["5584f00d"] = ("المستند يُعرض من الذاكرة دون إنشاء ملف PDF مؤقت غير مشفر.", "The document is rendered in memory without creating an unencrypted temporary PDF file."),
            ["abb1cceb"] = ("معاينة صفحة PDF", "PDF page preview"),
            ["61da4e52"] = ("حجم ملف PDF خارج الحدود المسموح بها للمعاينة.", "The PDF file size is outside the supported preview limits."),
            ["b8203f36"] = ("محتوى المرفق لا يحمل ترويسة PDF صحيحة.", "The attachment does not contain a valid PDF header."),
            ["2c2785d2"] = ("لم يتم نسخ ملف PDF كاملًا إلى الذاكرة.", "The complete PDF could not be copied into memory."),
            ["4b6ae8a0"] = ("حجم نسخة PDF في الذاكرة لا يطابق حجم الملف الأصلي.", "The in-memory PDF size does not match the original file size."),
            ["80ca1839"] = ("ملفات PDF المحمية بكلمة مرور غير مدعومة للمعاينة الداخلية.", "Password-protected PDF files are not supported by the built-in preview."),
            ["1ffd000f"] = ("عدد صفحات PDF يجب أن يكون بين 1 و{0}.", "A PDF must contain between 1 and {0} pages."),
            ["a3409391"] = ("جارٍ فك تشفير الصفحة وعرضها في الذاكرة...", "Decrypting and rendering the page in memory..."),
            ["e3c6c3d4"] = ("أبعاد صفحة PDF غير صالحة.", "The PDF page dimensions are invalid."),
            ["edcd2fdf"] = ("مقياس عرض صفحة PDF خارج الحدود الصالحة.", "The PDF page render scale is outside the valid range."),
            ["33a91fc5"] = ("أبعاد صفحة PDF بعد التحجيم غير صالحة.", "The scaled PDF page dimensions are invalid."),
            ["d5308f0c"] = ("حجم الصفحة الناتجة أكبر من حد المعاينة الآمن.", "The rendered page exceeds the safe preview size limit."),
            ["6254c67d"] = ("انتهى تدفق بيانات صفحة PDF قبل اكتمال القراءة.", "The rendered PDF page stream ended before the read completed."),
            ["14cec2ed"] = ("تم عرض الصفحة من الذاكرة. لم يُنشأ ملف PDF أو صورة مؤقتة على القرص.", "The page was rendered in memory. No temporary PDF or image was written to disk."),
            ["fd885cf7"] = ("تعذرت معاينة صفحة PDF.", "The PDF page could not be previewed."),
            ["8e170f14"] = ("تعذر عرض الصفحة الحالية.\n{0}", "The current page could not be rendered.\n{0}"),
            ["d2d4373a"] = ("خطأ في معاينة PDF", "PDF preview error"),
            ["d0fdf228"] = ("انتظر انتهاء عرض الصفحة الحالية قبل إغلاق المستند.", "Wait for the current page to finish rendering before closing the document."),
            ["02b42b54"] = ("تصدير ملخص CSV", "Export CSV summary"),
            ["34c86973"] = ("سيحتوي ملف التصدير على إجماليات مالية مجمعة فقط، دون أسماء المرضى أو تفاصيل سريرية. احفظ الملف في مجلد محمي. هل تريد المتابعة؟", "The export contains aggregate financial totals only, with no patient names or clinical details. Save it in a protected folder. Continue?"),
            ["b8795313"] = ("تأكيد تصدير الملخص المالي", "Confirm finance summary export"),
            ["b0f43bf9"] = ("حفظ الملخص المالي", "Save finance summary"),
            ["afb91305"] = ("نطاق التاريخ غير صالح. راجع تاريخ البداية والنهاية.", "The date range is invalid. Review the start and end dates."),
            ["8a02d6f1"] = ("المجلد المحدد غير صالح.", "The selected destination folder is invalid."),
            ["e993e38a"] = ("تم تصدير ملخص مجمع للفترة {0} إلى {1}.", "An aggregate summary was exported for {0} through {1}."),
            ["69b77e4f"] = ("المعاينة الداخلية متاحة لصور PNG وJPG وملفات PDF فقط. ملف WEBP يظل مشفرًا داخل النظام ولا يُفتح في برنامج خارجي.", "The built-in preview supports PNG, JPG, and PDF files only. WEBP files remain encrypted in the application and are not opened externally."),
            ["5796997e"] = ("جارٍ فك تشفير المرفق والتحقق منه في الذاكرة...", "Decrypting and verifying the attachment in memory..."),
            ["7bd19d88"] = ("انتهت المعاينة. لم يُنشأ ملف مؤقت غير مشفر.", "Preview completed. No unencrypted temporary file was created."),
            ["fe5dd2d9"] = ("تعذرت معاينة المرفق أو فشل التحقق منه.", "The attachment could not be previewed or its integrity check failed."),
            ["7cc14f59"] = ("جدول البيانات", "Data table"),
        };
}

[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension : MarkupExtension
{
    public string Text { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{LocalizationManager.Hash(Text)}]")
        {
            Source = LocalizationManager.Current,
            Mode = BindingMode.OneWay,
            FallbackValue = Text,
            TargetNullValue = Text
        };

        // Resolve the Binding against this XAML target. Returning the raw Binding
        // object causes Window.Title's string validation to reject it at startup.
        return binding.ProvideValue(serviceProvider);
    }
}


public sealed class LocalizationTokenConverter : System.Windows.Data.IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        LocalizationManager.TranslateToken(value?.ToString());

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        System.Windows.Data.Binding.DoNothing;
}
