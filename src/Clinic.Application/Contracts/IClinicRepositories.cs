using Clinic.Domain.Models;

namespace Clinic.Application.Contracts;

public interface IPatientRepository
{
    IReadOnlyList<Patient> Search(string? query = null, bool includeArchived = false);
    Patient? Get(Guid patientId);
    Patient Create(PatientDraft draft);
    void Update(Guid patientId, PatientDraft draft);
    void SetStatus(Guid patientId, PatientStatus status);
}

public interface ISessionRepository
{
    IReadOnlyList<SessionListItem> List(Guid? patientId = null);
    Guid Create(SessionDraft draft);
    void ReviseNotes(Guid sessionId, SessionDraft draft);
}

public interface IAppointmentRepository
{
    IReadOnlyList<Appointment> List(DateTimeOffset from, DateTimeOffset to);
    Guid Create(AppointmentDraft draft);
    void SetStatus(Guid appointmentId, AppointmentStatus status);
}
