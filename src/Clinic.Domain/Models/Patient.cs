namespace Clinic.Domain.Models;

public enum PatientStatus { Active = 0, Paused = 1, Archived = 2 }

public sealed record Patient(
    Guid PatientId,
    string FileNumber,
    string FullName,
    DateOnly? DateOfBirth,
    string? Sex,
    string? Phone,
    string? Address,
    string? PreferredContact,
    string? EmergencyContact,
    PatientStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record PatientDraft(
    string FullName,
    DateOnly? DateOfBirth,
    string? Sex,
    string? Phone,
    string? Address,
    string? PreferredContact,
    string? EmergencyContact);
