using Clinic.Domain.Models;

namespace Clinic.Application.Prescriptions;

/// <summary>
/// Validates only the structure and length of doctor-entered prescription data.
/// It does not check clinical appropriateness, suggest drugs, or calculate doses.
/// </summary>
public static class PrescriptionRules
{
    public static IReadOnlyList<PrescriptionItemDraft> ValidateItems(IEnumerable<PrescriptionItemDraft> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var source = items.ToArray();
        if (source.Length is < 1 or > 50)
            throw new ArgumentException("يجب تسجيل عنصر دوائي واحد على الأقل وبحد أقصى 50 عنصرًا.", nameof(items));

        var validated = new List<PrescriptionItemDraft>(source.Length);
        foreach (var item in source)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.MedicationName) ||
                item.MedicationName.Trim().Length > 200)
                throw new ArgumentException("اسم الدواء مطلوب وبحد أقصى 200 حرف.", nameof(items));
            if (string.IsNullOrWhiteSpace(item.Dose) || item.Dose.Trim().Length > 200)
                throw new ArgumentException("الجرعة التي يحددها الطبيب مطلوبة وبحد أقصى 200 حرف.", nameof(items));
            if (item.Route?.Length > 100 || item.Frequency?.Length > 200 ||
                item.Duration?.Length > 200 || item.Instructions?.Length > 2000)
                throw new ArgumentException("أحد حقول الوصفة يتجاوز الحد المسموح.", nameof(items));

            validated.Add(new PrescriptionItemDraft
            {
                MedicationName = item.MedicationName.Trim(),
                Dose = item.Dose.Trim(),
                Route = Clean(item.Route),
                Frequency = Clean(item.Frequency),
                Duration = Clean(item.Duration),
                Instructions = Clean(item.Instructions)
            });
        }
        return validated;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
