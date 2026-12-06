using System.Security.Cryptography;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Data;
using Xunit;

namespace Clinic.Tests;

public sealed class CoreRepositoryIntegrationTests
{
    [Fact]
    public void CoreClinicWorkflowsPersistAndReadBackThroughSqlCipher()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicCoreRepositoryTests", Guid.NewGuid().ToString("N"));
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var paths = new ClinicPaths(root);
            using var database = new SqlCipherDatabase(paths.DatabasePath, key);
            database.Initialize();

            // Patient create/search/update and stable identity.
            var patients = new SqlitePatientRepository(database);
            var patient = patients.Create(new PatientDraft(
                "Synthetic Core Patient", new DateOnly(1995, 4, 12), "NotSpecified",
                "01000000000", "Synthetic address", "Phone", null));
            Assert.Equal(patient.PatientId, patients.Get(patient.PatientId)?.PatientId);
            Assert.Contains(patients.Search("Synthetic Core Patient"), x => x.PatientId == patient.PatientId);
            patients.Update(patient.PatientId, new PatientDraft(
                "Synthetic Core Patient Updated", new DateOnly(1995, 4, 12), "NotSpecified",
                "01000000001", "Updated address", "Phone", null));
            Assert.Equal("Synthetic Core Patient Updated", patients.Get(patient.PatientId)?.FullName);

            // Versioned clinical history, diagnosis, and medication lifecycle.
            var clinical = new SqliteClinicalRecordRepository(database);
            var history1 = clinical.SaveHistoryVersion(patient.PatientId,
                new PatientClinicalHistoryDraft("Synthetic complaint", "Synthetic history", "Initial course",
                    "Synthetic social history", "Synthetic medical summary", null, null, null, null, null));
            var history2 = clinical.SaveHistoryVersion(patient.PatientId,
                new PatientClinicalHistoryDraft("Updated synthetic complaint", "Synthetic history", "Updated course",
                    "Synthetic social history", "Synthetic medical summary", null, null, null, null, null));
            Assert.Equal(1, history1);
            Assert.Equal(2, history2);
            Assert.Equal(2, clinical.GetCurrentHistory(patient.PatientId)?.VersionNo);
            Assert.Equal(new[] { 2, 1 }, clinical.ListHistoryVersions(patient.PatientId).Select(x => x.VersionNo));

            clinical.AddDiagnosis(patient.PatientId,
                new PatientDiagnosisDraft("Clinician-entered synthetic diagnosis", "TEST-CODE", "Active", "Test note"));
            Assert.Contains(clinical.ListDiagnoses(patient.PatientId), x => x.Description == "Clinician-entered synthetic diagnosis");

            var medicationId = clinical.AddMedication(patient.PatientId,
                new PatientMedicationDraft("Synthetic medication entry", "Clinician entered", "Synthetic instruction", DateOnly.FromDateTime(DateTime.Today)));
            Assert.Contains(clinical.ListMedications(patient.PatientId), x => x.MedicationId == medicationId && x.Status == "Active");
            clinical.DiscontinueMedication(medicationId);
            Assert.Contains(clinical.ListMedications(patient.PatientId), x => x.MedicationId == medicationId && x.Status == "Discontinued");

            // Session notes append versions without overwriting the prior note.
            var sessions = new SqliteSessionRepository(database);
            var sessionDraft = new SessionDraft(patient.PatientId, DateTimeOffset.UtcNow, 50,
                "Synthetic consultation", "Subjective v1", "Assessment v1", "Progress v1",
                "Goal v1", "Plan v1", "Follow-up v1");
            var sessionId = sessions.Create(sessionDraft);
            sessions.ReviseNotes(sessionId, sessionDraft with
            {
                SubjectiveNotes = "Subjective v2",
                ClinicalAssessment = "Assessment v2",
                ProgressNotes = "Progress v2"
            });
            var noteVersions = sessions.ListNoteVersions(sessionId);
            Assert.Equal(new[] { 2, 1 }, noteVersions.Select(x => x.VersionNo));
            Assert.Equal("Subjective v2", sessions.GetCurrentDraft(sessionId)?.SubjectiveNotes);
            Assert.Single(sessions.List(patient.PatientId));

            // Appointment conflict prevention and cancelled-slot reuse.
            var appointments = new SqliteAppointmentRepository(database);
            var start = DateTimeOffset.UtcNow.AddDays(3);
            var appointmentId = appointments.Create(new AppointmentDraft(patient.PatientId, start, 40, "Synthetic admin note"));
            Assert.Throws<InvalidOperationException>(() =>
                appointments.Create(new AppointmentDraft(patient.PatientId, start.AddMinutes(10), 30, "Overlapping synthetic appointment")));
            appointments.SetStatus(appointmentId, AppointmentStatus.Cancelled);
            var replacementId = appointments.Create(new AppointmentDraft(patient.PatientId, start, 40, "Replacement synthetic appointment"));
            Assert.NotEqual(appointmentId, replacementId);
            Assert.Contains(appointments.List(start.AddHours(-1), start.AddHours(2)), x => x.AppointmentId == replacementId);

            // Treatment plan and goal progress lifecycle.
            var plans = new SqliteTreatmentPlanRepository(database);
            var planId = plans.CreatePlan(patient.PatientId,
                new TreatmentPlanDraft("Synthetic plan entered by clinician", "Active",
                    DateOnly.FromDateTime(DateTime.Today), DateOnly.FromDateTime(DateTime.Today.AddDays(14))));
            var goalId = plans.AddGoal(planId, "Synthetic treatment goal");
            plans.UpdateGoal(goalId, "InProgress", "Synthetic follow-up note");
            var savedGoal = Assert.Single(plans.ListGoals(planId));
            Assert.Equal("InProgress", savedGoal.ProgressStatus);
            Assert.Equal("Synthetic follow-up note", savedGoal.ReviewNotes);
            Assert.Single(plans.ListPlans(patient.PatientId));

            // Assessment template version and clinician-entered answers (no computed score).
            var assessments = new SqliteAssessmentRepository(database);
            var templateId = assessments.CreateTemplateVersion(
                "Synthetic assessment template", "Synthetic test template", "Manual score only",
                new[]
                {
                    new AssessmentQuestionDraft { Prompt = "Synthetic free-text question", AnswerType = "Text" },
                    new AssessmentQuestionDraft { Prompt = "Synthetic choice question", AnswerType = "SingleChoice", OptionsText = "Mild\nModerate\nSevere" }
                });
            var questions = assessments.ListQuestions(templateId);
            Assert.Equal(2, questions.Count);
            var answers = questions.ToDictionary(
                q => q.QuestionId,
                q => q.AnswerType == "Text" ? "Synthetic response" : "Moderate");
            var assessmentId = assessments.SaveAssessment(patient.PatientId, templateId, answers, 12.5, "Synthetic clinician note");
            var savedAssessment = Assert.Single(assessments.ListForPatient(patient.PatientId));
            Assert.Equal(assessmentId, savedAssessment.AssessmentId);
            Assert.Equal(1, savedAssessment.TemplateVersion);
            Assert.Equal(12.5, savedAssessment.TotalScore);

            // Versioned doctor-entered prescription.
            var prescriptions = new SqlitePrescriptionRepository(database);
            var prescriptionId = prescriptions.CreateFirst(patient.PatientId, "Synthetic prescription note",
                new[]
                {
                    new PrescriptionItemDraft
                    {
                        MedicationName = "Synthetic medicine entry",
                        Dose = "Clinician entered dose",
                        Route = "Oral",
                        Frequency = "Clinician entered frequency",
                        Duration = "Clinician entered duration",
                        Instructions = "Synthetic instruction"
                    }
                });
            var nextVersion = prescriptions.CreateNextVersion(prescriptionId, "Updated synthetic prescription",
                new[]
                {
                    new PrescriptionItemDraft
                    {
                        MedicationName = "Synthetic medicine entry updated",
                        Dose = "Updated clinician entered dose"
                    }
                });
            Assert.Equal(2, nextVersion);
            Assert.Equal(new[] { 2, 1 }, prescriptions.ListVersions(prescriptionId).Select(x => x.VersionNo));
            var latestPrescription = prescriptions.GetLatestVersion(prescriptionId);
            Assert.NotNull(latestPrescription);
            Assert.Equal("Synthetic medicine entry updated", Assert.Single(prescriptions.ListItems(latestPrescription!.VersionId)).MedicationName);

            // Patient-scoped custom fields and typed values.
            var customFields = new SqliteCustomFieldRepository(database);
            var textFieldId = customFields.CreatePatientFieldVersion("Synthetic section", "Synthetic text field", "Text", required: true);
            var dateFieldId = customFields.CreatePatientFieldVersion("Synthetic section", "Synthetic date field", "Date", required: false);
            customFields.SavePatientValues(patient.PatientId, new Dictionary<Guid, string?>
            {
                [textFieldId] = "Synthetic custom value",
                [dateFieldId] = "2026-12-03"
            });
            var customValues = customFields.ListForPatient(patient.PatientId).ToDictionary(x => x.FieldId);
            Assert.Equal("Synthetic custom value", customValues[textFieldId].ValueText);
            Assert.Equal("2026-12-03", customValues[dateFieldId].ValueText);

            // Archive hides the patient from the default search but retains the record.
            patients.SetStatus(patient.PatientId, PatientStatus.Archived);
            Assert.DoesNotContain(patients.Search(), x => x.PatientId == patient.PatientId);
            Assert.Contains(patients.Search(includeArchived: true), x => x.PatientId == patient.PatientId);
            Assert.Equal("Synthetic Core Patient Updated", patients.Get(patient.PatientId)?.FullName);
            Assert.Throws<KeyNotFoundException>(() => clinical.AddDiagnosis(patient.PatientId,
                new PatientDiagnosisDraft("Should be rejected", null, "Active", null)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
