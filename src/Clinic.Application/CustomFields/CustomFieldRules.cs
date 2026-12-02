using System.Globalization;
using System.Text.Json;

namespace Clinic.Application.CustomFields;

/// <summary>
/// Validates user-defined patient field metadata and values.
/// Values are normalized as JSON without changing or interpreting clinical meaning.
/// </summary>
public static class CustomFieldRules
{
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.Ordinal)
    {
        "Text", "Number", "Date", "Boolean"
    };

    public static void ValidateDefinition(string sectionName, string fieldName, string dataType, int sortOrder)
    {
        if (string.IsNullOrWhiteSpace(sectionName) || sectionName.Trim().Length > 80)
            throw new ArgumentException("اسم القسم مطلوب وبحد أقصى 80 حرفًا.", nameof(sectionName));
        if (string.IsNullOrWhiteSpace(fieldName) || fieldName.Trim().Length > 120)
            throw new ArgumentException("اسم الحقل مطلوب وبحد أقصى 120 حرفًا.", nameof(fieldName));
        if (!AllowedTypes.Contains(dataType?.Trim() ?? string.Empty))
            throw new ArgumentException("نوع الحقل غير مدعوم.", nameof(dataType));
        if (sortOrder is < 0 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(sortOrder), "ترتيب الحقل يجب أن يكون بين صفر و10000.");
    }

    public static string NormalizeValue(string dataType, string? rawValue, bool required)
    {
        var value = rawValue?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            if (required) throw new ArgumentException("هذا الحقل مطلوب.");
            return "null";
        }

        return dataType switch
        {
            "Text" when value.Length <= 2000 => JsonSerializer.Serialize(value),
            "Text" => throw new ArgumentException("القيمة النصية تتجاوز 2000 حرف."),
            "Number" when decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                          && Math.Abs(number) <= 1_000_000_000_000m => JsonSerializer.Serialize(number),
            "Number" => throw new ArgumentException("أدخل رقمًا صالحًا باستخدام النقطة العشرية عند الحاجة."),
            "Date" when DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                        => JsonSerializer.Serialize(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            "Date" => throw new ArgumentException("أدخل التاريخ بصيغة YYYY-MM-DD."),
            "Boolean" when bool.TryParse(value, out var boolean) => JsonSerializer.Serialize(boolean),
            "Boolean" => throw new ArgumentException("قيمة نعم/لا غير صالحة."),
            _ => throw new InvalidOperationException("نوع الحقل غير معروف.")
        };
    }

    public static string? ToEditorValue(string dataType, string valueJson)
    {
        using var document = JsonDocument.Parse(valueJson);
        var value = document.RootElement;
        if (value.ValueKind == JsonValueKind.Null) return null;

        return dataType switch
        {
            "Text" or "Date" when value.ValueKind == JsonValueKind.String => value.GetString(),
            "Number" when value.ValueKind == JsonValueKind.Number =>
                value.GetDecimal().ToString(CultureInfo.InvariantCulture),
            "Boolean" when value.ValueKind is JsonValueKind.True or JsonValueKind.False =>
                value.GetBoolean() ? "true" : "false",
            _ => throw new InvalidDataException("قيمة الحقل المحفوظة لا تطابق نوع تعريف الحقل.")
        };
    }
}
