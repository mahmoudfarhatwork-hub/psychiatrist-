using System.Reflection;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Data;
using Xunit;

namespace Clinic.Tests;

/// <summary>
/// Exercises the main data repositories against the actual SQLCipher provider using synthetic data.
/// These are database workflow tests, not WPF UI or clinical validation.
/// </summary>
public sealed class CoreRepositoryWorkflowIntegrationTests
{
    [Fact]
    public void CorePatientClinicalSessionAppointmentAssessmentPrescriptionPlanAndCustomFieldWorkflowsPersist()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicCoreWorkflow", Guid.NewGuid().ToString("N"));
        byte[]? databaseKey = null;
        try
        {
            var paths = new ClinicPaths(root);
            var security = new Clinic.Infrastructure.Security.SecurityBootstrap(paths);
            using (var setup = security.PrepareFirstRun("Clinic-Core-Workflow-Password-2026"))
            {
                databaseKey = setup.Result.DatabaseKey.ToArray();
                security.CommitFirstRun(setup);
            }

            using var database = new SqlCipherDatabase(paths.DatabasePath, databaseKey);
            database.Initialize();

            // Patient create, search, update, archive, and stable file identity.
            var patients = new SqlitePatientRepository(database);
            var patient = patients.Create(new PatientDraft("Synthetic Workflow Patient", null, "NotSpecified", null, null, null, null));
            Assert.Contains(patients.Search("Synthetic Workflow"), x => x.PatientId == patient.PatientId);
            patients.Update(patient.PatientId, new PatientDraft("Synthetic Workflow Patient Updated", null, "NotSpecified", null, null, null, null));
            Assert.Equal(patient.FileNumber, patients.Get(patient.PatientId)?.FileNumber);
            Assert.Equal("Synthetic Workflow Patient Updated", patients.Get(patient.PatientId)?.FullName);

            var otherPatient = patients.Create(new PatientDraft("Synthetic Other Patient", null, null, null, null, null, null));

            // Clinical history versioning, diagnosis entry, and medication discontinuation.
            var clinical = new SqliteClinicalRecordRepository(database);
            var firstHistory = clinical.SaveHistoryVersion(patient.PatientId,
                new PatientClinicalHistoryDraft("Initial synthetic complaint", "Synthetic history", null, null, null, null, null, null, null, null));
            var secondHistory = clinical.SaveHistoryVersion(patient.PatientId,
                new PatientClinicalHistoryDraft("Updated synthetic complaint", "Synthetic history", "Updated course", null, null, null, null, null, null, null));
            Assert.Equal(1, firstHistory);
            Assert.Equal(2, secondHistory);
            Assert.Equal(2, clinical.ListHistoryVersions(patient.PatientId).Count);
            Assert.Equal("Updated synthetic complaint", clinical.GetCurrentHistory(patient.PatientId)?.ChiefComplaint);
            var diagnosisId = clinical.AddDiagnosis(patient.PatientId,
                new PatientDiagnosisDraft("Synthetic clinician-entered diagnosis", null, "Active", "Synthetic test only"));
            Assert.Contains(clinical.ListDiagnoses(patient.PatientId), x => x.DiagnosisId == diagnosisId);
            var medicationId = clinical.AddMedication(patient.PatientId,
                new PatientMedicationDraft("Synthetic medication entry", "As recorded by clinician", null, DateOnly.FromDateTime(DateTime.Today)));
            Assert.Contains(clinical.ListMedications(patient.PatientId), x => x.MedicationId == medicationId && x.Status == "Active");
            clinical.DiscontinueMedication(medicationId);
            Assert.Contains(clinical.ListMedications(patient.PatientId), x => x.MedicationId == medicationId && x.Status == "Discontinued");

            // Session creation and append-only note revision, including patient ownership protection.
            var sessions = new SqliteSessionRepository(database);
            var sessionId = sessions.Create(new SessionDraft(patient.PatientId, DateTimeOffset.UtcNow,
                50, "Synthetic follow-up", "Subjective v1", "Assessment v1", "Progress v1", "Goal", "Plan", "Follow-up"));
            var currentDraft = sessions.GetCurrentDraft(sessionId)
                ?? throw new InvalidOperationException("Synthetic session draft was not reloaded.");
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                sessions.SetStatus(sessionId, (SessionStatus)999));
            sessions.ReviseNotes(sessionId, currentDraft with
            {
                SubjectiveNotes = "Subjective v2",
                ProgressNotes = "Progress v2"
            });
            var noteVersions = sessions.ListNoteVersions(sessionId);
            Assert.Equal(2, noteVersions.Count);
            Assert.Equal(2, noteVersions[0].VersionNo);
            Assert.Equal("Subjective v1", noteVersions.Single(x => x.VersionNo == 1).SubjectiveNotes);
            Assert.Throws<InvalidOperationException>(() => sessions.ReviseNotes(sessionId, currentDraft with
            {
                PatientId = otherPatient.PatientId
            }));

            // A completed session is terminal and cannot be silently revised or cancelled again.
            sessions.SetStatus(sessionId, SessionStatus.Completed);
            Assert.Equal(SessionStatus.Completed.ToString(), Assert.Single(sessions.List(patient.PatientId)).Status);
            Assert.Throws<InvalidOperationException>(() => sessions.ReviseNotes(sessionId, currentDraft with
            {
                SubjectiveNotes = "Attempted post-completion edit"
            }));
            Assert.Throws<InvalidOperationException>(() => sessions.SetStatus(sessionId, SessionStatus.Cancelled));

            // Archived patients cannot have their existing session notes revised.
            var archivedPatient = patients.Create(new PatientDraft("Synthetic Archived Session Patient", null, null, null, null, null, null));
            var archivedSessionId = sessions.Create(new SessionDraft(archivedPatient.PatientId, DateTimeOffset.UtcNow,
                30, "Synthetic archived test", "Original", "Assessment", "Progress", "Goal", "Plan", "Follow-up"));
            var archivedDraft = sessions.GetCurrentDraft(archivedSessionId)!;
            var archivedAppointments = new SqliteAppointmentRepository(database);
            var archivedAppointmentId = archivedAppointments.Create(new AppointmentDraft(
                archivedPatient.PatientId, DateTimeOffset.Now.AddDays(20), 30, "Synthetic archived appointment"));
            patients.SetStatus(archivedPatient.PatientId, PatientStatus.Archived);
            Assert.Throws<InvalidOperationException>(() => sessions.ReviseNotes(archivedSessionId, archivedDraft with
            {
                SubjectiveNotes = "Attempted archived edit"
            }));
            Assert.Throws<InvalidOperationException>(() =>
                sessions.SetStatus(archivedSessionId, SessionStatus.Completed));
            Assert.Throws<InvalidOperationException>(() =>
                archivedAppointments.SetStatus(archivedAppointmentId, AppointmentStatus.Attended));

            // Archived patient demographics cannot be silently edited either.
            Assert.Throws<InvalidOperationException>(() => patients.Update(
                archivedPatient.PatientId,
                new PatientDraft("Attempted archived patient edit", null, null, null, null, null, null)));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                patients.SetStatus(patient.PatientId, (PatientStatus)999));

            // Appointment overlap prevention and state transition.
            var appointments = new SqliteAppointmentRepository(database);
            var appointmentStart = DateTimeOffset.Now.Date.AddDays(2).AddHours(11);
            var appointmentId = appointments.Create(new AppointmentDraft(patient.PatientId, appointmentStart, 45, "Synthetic appointment"));
            Assert.Throws<InvalidOperationException>(() => appointments.Create(
                new AppointmentDraft(otherPatient.PatientId, appointmentStart.AddMinutes(15), 30, "Synthetic overlap")));
            Assert.Contains(appointments.List(appointmentStart.AddHours(-1), appointmentStart.AddHours(2)),
                x => x.AppointmentId == appointmentId);
            Assert.Contains(appointments.List(appointmentStart.AddMinutes(30), appointmentStart.AddHours(1)),
                x => x.AppointmentId == appointmentId); // starts before range but overlaps it.
            Assert.Throws<ArgumentOutOfRangeException>(() => appointments.List(appointmentStart, appointmentStart));
            appointments.SetStatus(appointmentId, AppointmentStatus.Attended);
            Assert.Equal(AppointmentStatus.Attended,
                Assert.Single(appointments.List(appointmentStart.AddHours(-1), appointmentStart.AddHours(2))).Status);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                appointments.SetStatus(appointmentId, (AppointmentStatus)999));
            Assert.Throws<InvalidOperationException>(() =>
                appointments.SetStatus(appointmentId, AppointmentStatus.Cancelled));

            // Completed/no-show/cancelled/rescheduled appointments no longer occupy a booking slot.
            var replacementAfterAttendance = appointments.Create(new AppointmentDraft(
                otherPatient.PatientId, appointmentStart, 30, "Synthetic replacement after attendance"));
            Assert.NotEqual(appointmentId, replacementAfterAttendance);

            // Paused patients may retain/read existing records but cannot receive a new booking or session.
            var pausedPatient = patients.Create(new PatientDraft("Synthetic Paused Patient", null, null, null, null, null, null));
            patients.SetStatus(pausedPatient.PatientId, PatientStatus.Paused);
            Assert.Throws<KeyNotFoundException>(() => appointments.Create(
                new AppointmentDraft(pausedPatient.PatientId, appointmentStart.AddDays(1), 30, "Paused patient booking")));
            Assert.Throws<KeyNotFoundException>(() => sessions.Create(new SessionDraft(
                pausedPatient.PatientId, DateTimeOffset.UtcNow, 30, "Paused patient session",
                "Subjective", "Assessment", "Progress", "Goal", "Plan", "Follow-up")));
            var finance = new SqliteFinanceRepository(database);
            var pausedPatientReceipt = finance.RecordPayment(new PaymentDraft(
                pausedPatient.PatientId, 1_000, "EGP", "Cash", "Synthetic paused-patient balance settlement", null));
            Assert.False(string.IsNullOrWhiteSpace(pausedPatientReceipt));

            // Clinician-authored assessment template and answers; no inferred diagnosis or automated score.
            var assessments = new SqliteAssessmentRepository(database);
            var templateId = assessments.CreateTemplateVersion("Synthetic assessment template", "Test template", null,
                [new AssessmentQuestionDraft { Prompt = "Synthetic question", AnswerType = "Text" }]);
            var question = Assert.Single(assessments.ListQuestions(templateId));
            var assessmentId = assessments.SaveAssessment(patient.PatientId, templateId,
                new Dictionary<Guid, string> { [question.QuestionId] = "Synthetic answer" }, null, "Synthetic assessment note");
            Assert.Contains(assessments.ListForPatient(patient.PatientId), x => x.AssessmentId == assessmentId);

            // Prescription versioning and line-item persistence, using clinician-entered synthetic text.
            var prescriptions = new SqlitePrescriptionRepository(database);
            var prescriptionId = prescriptions.CreateFirst(patient.PatientId, "Synthetic prescription note",
                [new PrescriptionItemDraft { MedicationName = "Synthetic medicine", Dose = "As entered by clinician" }]);
            var firstPrescription = Assert.Single(prescriptions.ListVersions(prescriptionId));
            Assert.Single(prescriptions.ListItems(firstPrescription.VersionId));
            var nextVersion = prescriptions.CreateNextVersion(prescriptionId, "Updated synthetic note",
                [new PrescriptionItemDraft { MedicationName = "Synthetic medicine revised", Dose = "As entered by clinician" }]);
            Assert.Equal(2, nextVersion);
            Assert.Equal(2, prescriptions.ListVersions(prescriptionId).Count);

            // Treatment-plan goals and patient-defined fields.
            var plans = new SqliteTreatmentPlanRepository(database);
            var planId = plans.CreatePlan(patient.PatientId,
                new TreatmentPlanDraft("Synthetic treatment plan", "Active", DateOnly.FromDateTime(DateTime.Today), DateOnly.FromDateTime(DateTime.Today.AddDays(14))));
            var goalId = plans.AddGoal(planId, "Synthetic treatment goal");
            plans.UpdateGoal(goalId, "InProgress", "Synthetic review note");
            Assert.Equal("InProgress", Assert.Single(plans.ListGoals(planId)).ProgressStatus);

            var customFields = new SqliteCustomFieldRepository(database);
            var fieldId = customFields.CreatePatientFieldVersion("Synthetic section", "Synthetic numeric field", "Number", required: true);
            customFields.SavePatientValues(patient.PatientId, new Dictionary<Guid, string?> { [fieldId] = "12.5" });
            Assert.Equal("12.5", Assert.Single(customFields.ListForPatient(patient.PatientId)).ValueText);

            using (var connection = database.OpenConnection())
            using (var audit = connection.CreateCommand())
            {
                audit.CommandText = "SELECT COUNT(*) FROM AuditLogs WHERE EntityType IN ('Patient','Session','Appointment','Prescription','TreatmentPlan','CustomField');";
                Assert.True(Convert.ToInt32(audit.ExecuteScalar()) >= 10);
                audit.CommandText = "SELECT COUNT(*) FROM AuditLogs WHERE AppVersion=$version;";
                audit.Parameters.AddWithValue("$version", typeof(SqlCipherDatabase).Assembly.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0");
                Assert.True(Convert.ToInt32(audit.ExecuteScalar()) >= 1);
            }

            database.VerifyEncryptedDatabase(paths.DatabasePath);
        }
        finally
        {
            if (databaseKey is not null)
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(databaseKey);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
