namespace Clinic.Domain.Models;

public sealed record PatientClinicalHistory(
    Guid HistoryVersionId,
    Guid PatientId,
    int VersionNo,
    string? ChiefComplaint,
    string? PsychiatricHistory,
    string? SymptomCourse,
    string? FamilySocialHistory,
    string? MedicalSummary,
    string? Surgeries,
    string? ChronicConditions,
    string? Allergies,
    string? CurrentMedications,
    string? PreviousMedications,
    DateTimeOffset CreatedAt);

public sealed record PatientClinicalHistoryDraft(
    string? ChiefComplaint,
    string? PsychiatricHistory,
    string? SymptomCourse,
    string? FamilySocialHistory,
    string? MedicalSummary,
    string? Surgeries,
    string? ChronicConditions,
    string? Allergies,
    string? CurrentMedications,
    string? PreviousMedications);

public sealed record PatientDiagnosis(
    Guid DiagnosisId,
    Guid PatientId,
    string Description,
    string? Code,
    string Status,
    DateTimeOffset DiagnosedAt,
    string? Notes);

public sealed record PatientDiagnosisDraft(string Description, string? Code, string Status, string? Notes);

public sealed record PatientMedication(
    Guid MedicationId,
    Guid PatientId,
    string Name,
    string? Dose,
    string? Instructions,
    string Status,
    DateOnly? StartedAt,
    DateOnly? EndedAt,
    DateTimeOffset CreatedAt);

public sealed record PatientMedicationDraft(
    string Name,
    string? Dose,
    string? Instructions,
    DateOnly? StartedAt);
