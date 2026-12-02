namespace Clinic.Domain.Models;

public enum SessionStatus { Draft = 0, Completed = 1, Cancelled = 2 }

public sealed record ClinicalSession(
    Guid SessionId,
    Guid PatientId,
    DateTimeOffset StartedAt,
    int DurationMinutes,
    string SessionType,
    SessionStatus Status,
    int CurrentNoteVersion,
    DateTimeOffset CreatedAt);

public sealed record SessionDraft(
    Guid PatientId,
    DateTimeOffset StartedAt,
    int DurationMinutes,
    string SessionType,
    string SubjectiveNotes,
    string ClinicalAssessment,
    string ProgressNotes,
    string Goals,
    string Plan,
    string FollowUp);

public sealed record SessionListItem(Guid SessionId, Guid PatientId, string PatientName,
    DateTimeOffset StartedAt, int DurationMinutes, string SessionType, string Status, int NoteVersion);

public sealed record SessionNoteVersion(
    Guid NoteId,
    Guid SessionId,
    int VersionNo,
    bool IsCurrent,
    string SubjectiveNotes,
    string ClinicalAssessment,
    string ProgressNotes,
    string Goals,
    string Plan,
    string FollowUp,
    DateTimeOffset CreatedAt);
