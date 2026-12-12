using Clinic.Application.Contracts;
using Clinic.Domain.Models;
using Microsoft.Data.Sqlite;

namespace Clinic.Infrastructure.Data;

public sealed class SqliteAppointmentRepository(SqlCipherDatabase database) : IAppointmentRepository
{
    public IReadOnlyList<Appointment> List(DateTimeOffset from, DateTimeOffset to)
    {
        if (to <= from) throw new ArgumentOutOfRangeException(nameof(to), "End of appointment range must be after its start.");
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT a.AppointmentId,a.PatientId,p.FullName,a.StartsAt,a.EndsAt,a.Status,a.AdminNotes
            FROM Appointments a INNER JOIN Patients p ON p.PatientId=a.PatientId
            WHERE a.EndsAt > $from AND a.StartsAt < $to
            ORDER BY a.StartsAt;
            """;
        command.Parameters.AddWithValue("$from", from.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$to", to.ToUniversalTime().ToString("O"));
        using var reader = command.ExecuteReader();
        var items = new List<Appointment>();
        while (reader.Read()) items.Add(new Appointment(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)),
            reader.GetString(2), DateTimeOffset.Parse(reader.GetString(3)), DateTimeOffset.Parse(reader.GetString(4)),
            (AppointmentStatus)reader.GetInt32(5), reader.IsDBNull(6) ? null : reader.GetString(6)));
        return items;
    }

    public Guid Create(AppointmentDraft draft)
    {
        if (draft.DurationMinutes is < 5 or > 600) throw new ArgumentOutOfRangeException(nameof(draft.DurationMinutes));
        var start = draft.StartsAt.ToUniversalTime();
        var end = start.AddMinutes(draft.DurationMinutes);
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var patient = connection.CreateCommand())
        {
            patient.Transaction = transaction;
            patient.CommandText = "SELECT 1 FROM Patients WHERE PatientId=$id AND Status=$active;";
            patient.Parameters.AddWithValue("$id", draft.PatientId.ToString("D"));
            patient.Parameters.AddWithValue("$active", (int)PatientStatus.Active);
            if (patient.ExecuteScalar() is null) throw new KeyNotFoundException("Active patient was not found.");
        }
        using (var conflict = connection.CreateCommand())
        {
            conflict.Transaction = transaction;
            conflict.CommandText = """
                SELECT COUNT(*) FROM Appointments
                WHERE Status=$booked
                  AND StartsAt < $end AND EndsAt > $start;
                """;
            conflict.Parameters.AddWithValue("$booked", (int)AppointmentStatus.Booked);
            conflict.Parameters.AddWithValue("$start", start.ToString("O"));
            conflict.Parameters.AddWithValue("$end", end.ToString("O"));
            if (Convert.ToInt32(conflict.ExecuteScalar()) > 0)
                throw new InvalidOperationException("هذا الموعد يتعارض مع موعد آخر للطبيب.");
        }
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow.ToString("O");
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO Appointments(AppointmentId,PatientId,StartsAt,EndsAt,Status,AdminNotes,CreatedAt,UpdatedAt)
                VALUES($id,$patient,$start,$end,$status,$notes,$created,$updated);
                """;
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$patient", draft.PatientId.ToString("D"));
            command.Parameters.AddWithValue("$start", start.ToString("O"));
            command.Parameters.AddWithValue("$end", end.ToString("O"));
            command.Parameters.AddWithValue("$status", (int)AppointmentStatus.Booked);
            command.Parameters.AddWithValue("$notes", (object?)draft.AdminNotes ?? DBNull.Value);
            command.Parameters.AddWithValue("$created", now);
            command.Parameters.AddWithValue("$updated", now);
            command.ExecuteNonQuery();
        }
        AuditWriter.Write(connection, transaction, "AppointmentCreated", "Appointment", id.ToString("D"));
        transaction.Commit();
        return id;
    }

    public void SetStatus(Guid appointmentId, AppointmentStatus status)
    {
        if (appointmentId == Guid.Empty)
            throw new ArgumentException("Appointment ID is required.", nameof(appointmentId));
        if (!Enum.IsDefined(status) || status == AppointmentStatus.Booked)
            throw new ArgumentOutOfRangeException(nameof(status), "A booked appointment can transition only to Attended, NoShow, Cancelled, or Rescheduled.");

        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE Appointments
            SET Status=$status, UpdatedAt=$updated
            WHERE AppointmentId=$id
              AND Status=$booked
              AND EXISTS (
                SELECT 1 FROM Patients p
                WHERE p.PatientId=Appointments.PatientId AND p.Status<>$archived
              );
            """;
        command.Parameters.AddWithValue("$status", (int)status);
        command.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", appointmentId.ToString("D"));
        command.Parameters.AddWithValue("$booked", (int)AppointmentStatus.Booked);
        command.Parameters.AddWithValue("$archived", (int)PatientStatus.Archived);
        var changed = command.ExecuteNonQuery();
        if (changed == 0)
        {
            using var find = connection.CreateCommand();
            find.Transaction = transaction;
            find.CommandText = """
                SELECT a.Status,p.Status
                FROM Appointments a INNER JOIN Patients p ON p.PatientId=a.PatientId
                WHERE a.AppointmentId=$id;
                """;
            find.Parameters.AddWithValue("$id", appointmentId.ToString("D"));
            using var reader = find.ExecuteReader();
            if (!reader.Read()) throw new KeyNotFoundException("Appointment was not found.");
            if (reader.GetInt32(1) == (int)PatientStatus.Archived)
                throw new InvalidOperationException("Cannot change an appointment linked to an archived patient.");
            throw new InvalidOperationException("Only a booked appointment can transition to a final status.");
        }

        AuditWriter.Write(connection, transaction, "AppointmentStatusChanged", "Appointment", appointmentId.ToString("D"), status.ToString());
        transaction.Commit();
    }
}
