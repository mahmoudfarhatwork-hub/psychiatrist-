namespace Clinic.Domain.Models;

public sealed record PatientConsent(
    Guid ConsentId,
    Guid PatientId,
    string ConsentType,
    string FormVersion,
    DateTimeOffset RecordedAt,
    string? Method,
    bool IsWithdrawn,
    string? Notes,
    Guid? EvidenceAttachmentId = null,
    string? EvidenceDisplayName = null);

public sealed record PatientConsentDraft(
    string ConsentType,
    string FormVersion,
    string? Method,
    string? Notes,
    Guid? EvidenceAttachmentId = null);
