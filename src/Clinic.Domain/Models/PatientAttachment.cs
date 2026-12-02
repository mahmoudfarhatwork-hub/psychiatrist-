namespace Clinic.Domain.Models;

public sealed record PatientAttachment(
    Guid AttachmentId,
    Guid PatientId,
    string DisplayName,
    string MediaType,
    long PlainSize,
    DateTimeOffset CreatedAt);
