namespace Clinic.Domain.Models;

public sealed class PrescriptionItemDraft
{
    public string MedicationName { get; set; } = string.Empty;
    public string Dose { get; set; } = string.Empty;
    public string? Route { get; set; } = string.Empty;
    public string? Frequency { get; set; } = string.Empty;
    public string? Duration { get; set; } = string.Empty;
    public string? Instructions { get; set; } = string.Empty;
}

public sealed record PrescriptionVersion(
    Guid PrescriptionId,
    Guid PatientId,
    Guid VersionId,
    int VersionNo,
    DateTimeOffset IssuedAt,
    string? Notes,
    string Status,
    DateTimeOffset CreatedAt);

public sealed record PrescriptionItem(
    Guid ItemId,
    Guid VersionId,
    string MedicationName,
    string Dose,
    string? Route,
    string? Frequency,
    string? Duration,
    string? Instructions,
    int SortOrder);
