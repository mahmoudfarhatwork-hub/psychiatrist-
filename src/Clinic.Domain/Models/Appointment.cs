namespace Clinic.Domain.Models;

public enum AppointmentStatus { Booked = 0, Attended = 1, NoShow = 2, Cancelled = 3, Rescheduled = 4 }

public sealed record Appointment(Guid AppointmentId, Guid PatientId, string PatientName,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, AppointmentStatus Status, string? AdminNotes);

public sealed record AppointmentDraft(Guid PatientId, DateTimeOffset StartsAt,
    int DurationMinutes, string? AdminNotes);
