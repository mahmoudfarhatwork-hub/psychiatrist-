namespace Clinic.Infrastructure.Data;

internal static class ClinicSchema
{
    public const int Version = 3;

    public const string Sql = """
    CREATE TABLE IF NOT EXISTS Patients (
      PatientId TEXT PRIMARY KEY NOT NULL,
      FileNumber TEXT NOT NULL UNIQUE,
      FullName TEXT NOT NULL CHECK(length(trim(FullName)) > 0),
      DateOfBirth TEXT NULL,
      Sex TEXT NULL,
      Phone TEXT NULL,
      Address TEXT NULL,
      PreferredContact TEXT NULL,
      EmergencyContact TEXT NULL,
      Status INTEGER NOT NULL DEFAULT 0,
      CreatedAt TEXT NOT NULL,
      UpdatedAt TEXT NOT NULL
    );
    CREATE INDEX IF NOT EXISTS IX_Patients_FullName ON Patients(FullName COLLATE NOCASE);
    CREATE INDEX IF NOT EXISTS IX_Patients_Phone ON Patients(Phone);

    CREATE TABLE IF NOT EXISTS PatientContacts (
      ContactId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      ContactType TEXT NOT NULL, ContactValue TEXT NOT NULL, Notes TEXT NULL, CreatedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS Consents (
      ConsentId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      ConsentType TEXT NOT NULL, FormVersion TEXT NOT NULL, RecordedAt TEXT NOT NULL,
      Method TEXT NULL, IsWithdrawn INTEGER NOT NULL DEFAULT 0, Notes TEXT NULL
    );
    CREATE TABLE IF NOT EXISTS MedicalHistory (
      HistoryId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      Summary TEXT NOT NULL, Surgeries TEXT NULL, ChronicConditions TEXT NULL, Allergies TEXT NULL,
      CurrentMedications TEXT NULL, PreviousMedications TEXT NULL, Source TEXT NULL,
      RecordedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS PsychiatricHistory (
      HistoryId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      ChiefComplaint TEXT NULL, PreviousHistory TEXT NULL, SymptomCourse TEXT NULL,
      FamilySocialEducationalWorkHistory TEXT NULL, Source TEXT NULL,
      RecordedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS PatientClinicalHistory (
      HistoryVersionId TEXT PRIMARY KEY NOT NULL,
      PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      VersionNo INTEGER NOT NULL CHECK(VersionNo >= 1),
      IsCurrent INTEGER NOT NULL CHECK(IsCurrent IN (0,1)),
      ChiefComplaint TEXT NULL,
      PsychiatricHistory TEXT NULL,
      SymptomCourse TEXT NULL,
      FamilySocialHistory TEXT NULL,
      MedicalSummary TEXT NULL,
      Surgeries TEXT NULL,
      ChronicConditions TEXT NULL,
      Allergies TEXT NULL,
      CurrentMedications TEXT NULL,
      PreviousMedications TEXT NULL,
      CreatedAt TEXT NOT NULL,
      UNIQUE(PatientId, VersionNo)
    );
    CREATE UNIQUE INDEX IF NOT EXISTS UX_PatientClinicalHistory_Current
      ON PatientClinicalHistory(PatientId) WHERE IsCurrent=1;
    CREATE INDEX IF NOT EXISTS IX_PatientClinicalHistory_PatientVersion
      ON PatientClinicalHistory(PatientId, VersionNo DESC);
    CREATE TRIGGER IF NOT EXISTS TR_PatientClinicalHistory_ImmutableUpdate
      BEFORE UPDATE ON PatientClinicalHistory
      WHEN OLD.HistoryVersionId IS NOT NEW.HistoryVersionId OR OLD.PatientId IS NOT NEW.PatientId OR
           OLD.VersionNo IS NOT NEW.VersionNo OR OLD.ChiefComplaint IS NOT NEW.ChiefComplaint OR
           OLD.PsychiatricHistory IS NOT NEW.PsychiatricHistory OR OLD.SymptomCourse IS NOT NEW.SymptomCourse OR
           OLD.FamilySocialHistory IS NOT NEW.FamilySocialHistory OR OLD.MedicalSummary IS NOT NEW.MedicalSummary OR
           OLD.Surgeries IS NOT NEW.Surgeries OR OLD.ChronicConditions IS NOT NEW.ChronicConditions OR
           OLD.Allergies IS NOT NEW.Allergies OR OLD.CurrentMedications IS NOT NEW.CurrentMedications OR
           OLD.PreviousMedications IS NOT NEW.PreviousMedications OR OLD.CreatedAt IS NOT NEW.CreatedAt
      BEGIN SELECT RAISE(ABORT, 'Clinical history versions are immutable'); END;
    CREATE TRIGGER IF NOT EXISTS TR_PatientClinicalHistory_NoDelete BEFORE DELETE ON PatientClinicalHistory
      BEGIN SELECT RAISE(ABORT, 'Clinical history versions cannot be deleted'); END;
    CREATE TABLE IF NOT EXISTS Diagnoses (
      DiagnosisId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      Description TEXT NOT NULL, Code TEXT NULL, Status TEXT NOT NULL, DiagnosedAt TEXT NOT NULL,
      Notes TEXT NULL, CreatedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS Sessions (
      SessionId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      AppointmentId TEXT NULL REFERENCES Appointments(AppointmentId), StartedAt TEXT NOT NULL, DurationMinutes INTEGER NOT NULL CHECK(DurationMinutes BETWEEN 5 AND 600),
      SessionType TEXT NOT NULL, Status INTEGER NOT NULL, CreatedAt TEXT NOT NULL
    );
    CREATE INDEX IF NOT EXISTS IX_Sessions_Patient_Date ON Sessions(PatientId, StartedAt DESC);
    CREATE TABLE IF NOT EXISTS SessionNotes (
      NoteId TEXT PRIMARY KEY NOT NULL, SessionId TEXT NOT NULL REFERENCES Sessions(SessionId),
      VersionNo INTEGER NOT NULL CHECK(VersionNo >= 1), IsCurrent INTEGER NOT NULL CHECK(IsCurrent IN (0,1)), SubjectiveNotes TEXT NULL,
      ClinicalAssessment TEXT NULL, ProgressNotes TEXT NULL, Goals TEXT NULL, Plan TEXT NULL,
      FollowUp TEXT NULL, CreatedAt TEXT NOT NULL, UNIQUE(SessionId, VersionNo)
    );
    CREATE UNIQUE INDEX IF NOT EXISTS UX_SessionNotes_Current ON SessionNotes(SessionId) WHERE IsCurrent=1;
    CREATE TRIGGER IF NOT EXISTS TR_SessionNotes_ImmutableUpdate
      BEFORE UPDATE ON SessionNotes
      WHEN OLD.NoteId IS NOT NEW.NoteId OR OLD.SessionId IS NOT NEW.SessionId OR
           OLD.VersionNo IS NOT NEW.VersionNo OR OLD.SubjectiveNotes IS NOT NEW.SubjectiveNotes OR
           OLD.ClinicalAssessment IS NOT NEW.ClinicalAssessment OR OLD.ProgressNotes IS NOT NEW.ProgressNotes OR
           OLD.Goals IS NOT NEW.Goals OR OLD.Plan IS NOT NEW.Plan OR OLD.FollowUp IS NOT NEW.FollowUp OR
           OLD.CreatedAt IS NOT NEW.CreatedAt
      BEGIN SELECT RAISE(ABORT, 'Session note versions are immutable'); END;
    CREATE TRIGGER IF NOT EXISTS TR_SessionNotes_NoDelete BEFORE DELETE ON SessionNotes
      BEGIN SELECT RAISE(ABORT, 'Session note versions cannot be deleted'); END;
    CREATE TABLE IF NOT EXISTS TreatmentPlans (
      PlanId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      SessionId TEXT NULL REFERENCES Sessions(SessionId), Description TEXT NOT NULL,
      Status TEXT NOT NULL, StartedAt TEXT NOT NULL, ReviewAt TEXT NULL, CreatedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS TreatmentGoals (
      GoalId TEXT PRIMARY KEY NOT NULL, PlanId TEXT NOT NULL REFERENCES TreatmentPlans(PlanId),
      GoalText TEXT NOT NULL, ProgressStatus TEXT NOT NULL, ReviewNotes TEXT NULL,
      CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS AssessmentTemplates (
      TemplateId TEXT PRIMARY KEY NOT NULL, Name TEXT NOT NULL, VersionNo INTEGER NOT NULL,
      Description TEXT NULL, ScoringMethod TEXT NULL, IsActive INTEGER NOT NULL,
      CreatedAt TEXT NOT NULL, UNIQUE(Name, VersionNo)
    );
    CREATE TABLE IF NOT EXISTS AssessmentQuestions (
      QuestionId TEXT PRIMARY KEY NOT NULL, TemplateId TEXT NOT NULL REFERENCES AssessmentTemplates(TemplateId),
      Prompt TEXT NOT NULL, AnswerType TEXT NOT NULL, OptionsJson TEXT NULL,
      ScoreRuleJson TEXT NULL, SortOrder INTEGER NOT NULL
    );
    CREATE TABLE IF NOT EXISTS Assessments (
      AssessmentId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      TemplateId TEXT NOT NULL REFERENCES AssessmentTemplates(TemplateId), TemplateVersion INTEGER NOT NULL,
      TakenAt TEXT NOT NULL, TotalScore REAL NULL, Notes TEXT NULL, CreatedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS AssessmentResults (
      ResultId TEXT PRIMARY KEY NOT NULL, AssessmentId TEXT NOT NULL REFERENCES Assessments(AssessmentId),
      QuestionId TEXT NOT NULL, AnswerJson TEXT NOT NULL, Score REAL NULL, Notes TEXT NULL
    );
    CREATE TABLE IF NOT EXISTS Medications (
      MedicationId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      Name TEXT NOT NULL, Dose TEXT NULL, Instructions TEXT NULL, Status TEXT NOT NULL,
      StartedAt TEXT NULL, EndedAt TEXT NULL, CreatedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS Prescriptions (
      PrescriptionId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      IssuedAt TEXT NOT NULL, VersionNo INTEGER NOT NULL, Notes TEXT NULL, Status TEXT NOT NULL,
      CreatedAt TEXT NOT NULL
    );

    CREATE TABLE IF NOT EXISTS PrescriptionVersions (
      VersionId TEXT PRIMARY KEY NOT NULL,
      PrescriptionId TEXT NOT NULL REFERENCES Prescriptions(PrescriptionId),
      VersionNo INTEGER NOT NULL CHECK(VersionNo >= 1),
      IssuedAt TEXT NOT NULL,
      Notes TEXT NULL,
      Status TEXT NOT NULL,
      CreatedAt TEXT NOT NULL,
      UNIQUE(PrescriptionId, VersionNo)
    );
    CREATE TABLE IF NOT EXISTS PrescriptionItems (
      ItemId TEXT PRIMARY KEY NOT NULL,
      VersionId TEXT NOT NULL REFERENCES PrescriptionVersions(VersionId),
      MedicationName TEXT NOT NULL CHECK(length(trim(MedicationName)) > 0),
      Dose TEXT NOT NULL CHECK(length(trim(Dose)) > 0),
      Route TEXT NULL,
      Frequency TEXT NULL,
      Duration TEXT NULL,
      Instructions TEXT NULL,
      SortOrder INTEGER NOT NULL,
      UNIQUE(VersionId, SortOrder)
    );
    CREATE TABLE IF NOT EXISTS Appointments (
      AppointmentId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      StartsAt TEXT NOT NULL, EndsAt TEXT NOT NULL CHECK(EndsAt > StartsAt), Status INTEGER NOT NULL DEFAULT 0,
      AdminNotes TEXT NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL
    );
    CREATE INDEX IF NOT EXISTS IX_Appointments_StartsAt ON Appointments(StartsAt);
    CREATE TABLE IF NOT EXISTS Attachments (
      AttachmentId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NULL REFERENCES Patients(PatientId),
      SessionId TEXT NULL REFERENCES Sessions(SessionId), DisplayName TEXT NOT NULL,
      MediaType TEXT NOT NULL, PlainSize INTEGER NOT NULL, EncryptedPath TEXT NOT NULL,
      Sha256 TEXT NOT NULL, CreatedAt TEXT NOT NULL,
      CHECK((PatientId IS NOT NULL) OR (SessionId IS NOT NULL))
    );
    CREATE TABLE IF NOT EXISTS ConsentEvidence (
      ConsentId TEXT PRIMARY KEY NOT NULL REFERENCES Consents(ConsentId),
      AttachmentId TEXT NOT NULL UNIQUE REFERENCES Attachments(AttachmentId),
      LinkedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS Payments (
      PaymentId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NOT NULL REFERENCES Patients(PatientId),
      SessionId TEXT NULL REFERENCES Sessions(SessionId), AmountMinor INTEGER NOT NULL CHECK(AmountMinor >= 0),
      Currency TEXT NOT NULL DEFAULT 'EGP', PaidAt TEXT NOT NULL, Method TEXT NULL,
      ReceiptNumber TEXT NOT NULL UNIQUE, Notes TEXT NULL, CreatedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS Expenses (
      ExpenseId TEXT PRIMARY KEY NOT NULL, Category TEXT NOT NULL, AmountMinor INTEGER NOT NULL CHECK(AmountMinor >= 0),
      Currency TEXT NOT NULL DEFAULT 'EGP', SpentAt TEXT NOT NULL, Description TEXT NULL,
      CreatedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS CustomFieldDefinitions (
      FieldId TEXT PRIMARY KEY NOT NULL, SectionName TEXT NOT NULL, FieldName TEXT NOT NULL,
      DataType TEXT NOT NULL, IsRequired INTEGER NOT NULL, SortOrder INTEGER NOT NULL,
      TemplateVersion INTEGER NOT NULL, IsActive INTEGER NOT NULL, CreatedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS CustomFieldValues (
      ValueId TEXT PRIMARY KEY NOT NULL, PatientId TEXT NULL REFERENCES Patients(PatientId),
      SessionId TEXT NULL REFERENCES Sessions(SessionId), FieldId TEXT NOT NULL,
      TemplateVersion INTEGER NOT NULL, ValueJson TEXT NOT NULL, CreatedAt TEXT NOT NULL,
      CHECK((PatientId IS NOT NULL) OR (SessionId IS NOT NULL))
    );
    CREATE UNIQUE INDEX IF NOT EXISTS UX_CustomFieldDefinitions_NameVersion
      ON CustomFieldDefinitions(SectionName COLLATE NOCASE,FieldName COLLATE NOCASE,TemplateVersion);
    CREATE TABLE IF NOT EXISTS AuditLogs (
      AuditId TEXT PRIMARY KEY NOT NULL, OccurredAt TEXT NOT NULL, Action TEXT NOT NULL,
      EntityType TEXT NOT NULL, EntityId TEXT NULL, Outcome TEXT NOT NULL,
      ChangeSummary TEXT NULL, AppVersion TEXT NOT NULL
    );
    CREATE INDEX IF NOT EXISTS IX_AuditLogs_OccurredAt ON AuditLogs(OccurredAt DESC);
    CREATE TRIGGER IF NOT EXISTS TR_AuditLogs_NoUpdate BEFORE UPDATE ON AuditLogs
      BEGIN SELECT RAISE(ABORT, 'Audit log entries are append-only'); END;
    CREATE TRIGGER IF NOT EXISTS TR_AuditLogs_NoDelete BEFORE DELETE ON AuditLogs
      BEGIN SELECT RAISE(ABORT, 'Audit log entries are append-only'); END;
    CREATE TABLE IF NOT EXISTS BackupHistory (
      BackupId TEXT PRIMARY KEY NOT NULL, CreatedAt TEXT NOT NULL, Destination TEXT NOT NULL,
      Result TEXT NOT NULL, SizeBytes INTEGER NULL, Sha256 TEXT NULL, SchemaVersion INTEGER NOT NULL
    );
    CREATE TABLE IF NOT EXISTS AppSettings (
      SettingKey TEXT PRIMARY KEY NOT NULL, SettingValue TEXT NOT NULL, UpdatedAt TEXT NOT NULL
    );
    CREATE TABLE IF NOT EXISTS SchemaInfo (
      Id INTEGER PRIMARY KEY CHECK(Id = 1), Version INTEGER NOT NULL, UpdatedAt TEXT NOT NULL
    );
    INSERT INTO SchemaInfo(Id, Version, UpdatedAt)
      VALUES(1, 3, strftime('%Y-%m-%dT%H:%M:%fZ','now'))
      ON CONFLICT(Id) DO NOTHING;

    CREATE TRIGGER IF NOT EXISTS TR_AssessmentTemplates_ImmutableContent
      BEFORE UPDATE ON AssessmentTemplates
      WHEN OLD.TemplateId IS NOT NEW.TemplateId OR OLD.Name IS NOT NEW.Name OR
           OLD.VersionNo IS NOT NEW.VersionNo OR OLD.Description IS NOT NEW.Description OR
           OLD.ScoringMethod IS NOT NEW.ScoringMethod OR OLD.CreatedAt IS NOT NEW.CreatedAt OR
           (OLD.IsActive=0 AND NEW.IsActive=1)
      BEGIN SELECT RAISE(ABORT, 'Assessment template versions are immutable'); END;
    CREATE TRIGGER IF NOT EXISTS TR_AssessmentTemplates_NoDelete
      BEFORE DELETE ON AssessmentTemplates
      BEGIN SELECT RAISE(ABORT, 'Assessment template versions cannot be deleted'); END;
    CREATE TRIGGER IF NOT EXISTS TR_AssessmentQuestions_NoUpdate
      BEFORE UPDATE ON AssessmentQuestions
      BEGIN SELECT RAISE(ABORT, 'Assessment questions are immutable'); END;
    CREATE TRIGGER IF NOT EXISTS TR_AssessmentQuestions_NoDelete
      BEFORE DELETE ON AssessmentQuestions
      BEGIN SELECT RAISE(ABORT, 'Assessment questions cannot be deleted'); END;
    CREATE TRIGGER IF NOT EXISTS TR_Assessments_TemplateVersionMatch
      BEFORE INSERT ON Assessments
      WHEN NOT EXISTS(
        SELECT 1 FROM AssessmentTemplates
        WHERE TemplateId=NEW.TemplateId AND VersionNo=NEW.TemplateVersion
      )
      BEGIN SELECT RAISE(ABORT, 'Assessment template version does not match its template'); END;
    CREATE TRIGGER IF NOT EXISTS TR_Assessments_NoUpdate
      BEFORE UPDATE ON Assessments
      BEGIN SELECT RAISE(ABORT, 'Recorded assessments are immutable'); END;
    CREATE TRIGGER IF NOT EXISTS TR_Assessments_NoDelete
      BEFORE DELETE ON Assessments
      BEGIN SELECT RAISE(ABORT, 'Recorded assessments cannot be deleted'); END;
    CREATE TRIGGER IF NOT EXISTS TR_AssessmentResults_QuestionMatchesTemplate
      BEFORE INSERT ON AssessmentResults
      WHEN NOT EXISTS(
        SELECT 1
        FROM Assessments a
        INNER JOIN AssessmentQuestions q ON q.TemplateId=a.TemplateId
        WHERE a.AssessmentId=NEW.AssessmentId AND q.QuestionId=NEW.QuestionId
      )
      BEGIN SELECT RAISE(ABORT, 'Assessment result question must belong to the recorded template'); END;
    CREATE TRIGGER IF NOT EXISTS TR_AssessmentResults_NoUpdate
      BEFORE UPDATE ON AssessmentResults
      BEGIN SELECT RAISE(ABORT, 'Assessment responses are immutable'); END;
    CREATE TRIGGER IF NOT EXISTS TR_AssessmentResults_NoDelete
      BEFORE DELETE ON AssessmentResults
      BEGIN SELECT RAISE(ABORT, 'Assessment responses cannot be deleted'); END;

    CREATE TRIGGER IF NOT EXISTS TR_Prescriptions_NoUpdate
      BEFORE UPDATE ON Prescriptions
      BEGIN SELECT RAISE(ABORT, 'Prescription records cannot be edited'); END;
    CREATE TRIGGER IF NOT EXISTS TR_Prescriptions_NoDelete
      BEFORE DELETE ON Prescriptions
      BEGIN SELECT RAISE(ABORT, 'Prescription records cannot be deleted'); END;
    CREATE TRIGGER IF NOT EXISTS TR_PrescriptionVersions_Sequential
      BEFORE INSERT ON PrescriptionVersions
      WHEN NEW.VersionNo <> (
        SELECT COALESCE(MAX(VersionNo),0)+1 FROM PrescriptionVersions
        WHERE PrescriptionId=NEW.PrescriptionId
      )
      BEGIN SELECT RAISE(ABORT, 'Prescription version number must be sequential'); END;
    CREATE TRIGGER IF NOT EXISTS TR_PrescriptionVersions_NoUpdate
      BEFORE UPDATE ON PrescriptionVersions
      BEGIN SELECT RAISE(ABORT, 'Prescription versions are immutable'); END;
    CREATE TRIGGER IF NOT EXISTS TR_PrescriptionVersions_NoDelete
      BEFORE DELETE ON PrescriptionVersions
      BEGIN SELECT RAISE(ABORT, 'Prescription versions cannot be deleted'); END;
    CREATE TRIGGER IF NOT EXISTS TR_PrescriptionItems_NoUpdate
      BEFORE UPDATE ON PrescriptionItems
      BEGIN SELECT RAISE(ABORT, 'Prescription items are immutable'); END;
    CREATE TRIGGER IF NOT EXISTS TR_PrescriptionItems_NoDelete
      BEFORE DELETE ON PrescriptionItems
      BEGIN SELECT RAISE(ABORT, 'Prescription items cannot be deleted'); END;

    CREATE TRIGGER IF NOT EXISTS TR_CustomFieldDefinitions_ImmutableContent
      BEFORE UPDATE ON CustomFieldDefinitions
      WHEN OLD.FieldId IS NOT NEW.FieldId OR OLD.SectionName IS NOT NEW.SectionName OR
           OLD.FieldName IS NOT NEW.FieldName OR OLD.DataType IS NOT NEW.DataType OR
           OLD.IsRequired IS NOT NEW.IsRequired OR OLD.SortOrder IS NOT NEW.SortOrder OR
           OLD.TemplateVersion IS NOT NEW.TemplateVersion OR OLD.CreatedAt IS NOT NEW.CreatedAt OR
           (OLD.IsActive=0 AND NEW.IsActive=1)
      BEGIN SELECT RAISE(ABORT, 'Custom field definitions are immutable'); END;
    CREATE TRIGGER IF NOT EXISTS TR_CustomFieldDefinitions_NoDelete
      BEFORE DELETE ON CustomFieldDefinitions
      BEGIN SELECT RAISE(ABORT, 'Custom field definitions cannot be deleted'); END;
    CREATE TRIGGER IF NOT EXISTS TR_CustomFieldValues_FieldVersionMatch
      BEFORE INSERT ON CustomFieldValues
      WHEN NOT EXISTS(
        SELECT 1 FROM CustomFieldDefinitions
        WHERE FieldId=NEW.FieldId AND TemplateVersion=NEW.TemplateVersion
      )
      BEGIN SELECT RAISE(ABORT, 'Custom field value does not match its definition version'); END;
    CREATE TRIGGER IF NOT EXISTS TR_CustomFieldValues_ExclusiveOwner
      BEFORE INSERT ON CustomFieldValues
      WHEN (NEW.PatientId IS NULL AND NEW.SessionId IS NULL) OR
           (NEW.PatientId IS NOT NULL AND NEW.SessionId IS NOT NULL)
      BEGIN SELECT RAISE(ABORT, 'Custom field value must have exactly one owner'); END;
    CREATE TRIGGER IF NOT EXISTS TR_CustomFieldValues_NoUpdate
      BEFORE UPDATE ON CustomFieldValues
      BEGIN SELECT RAISE(ABORT, 'Custom field values are immutable'); END;
    CREATE TRIGGER IF NOT EXISTS TR_CustomFieldValues_NoDelete
      BEFORE DELETE ON CustomFieldValues
      BEGIN SELECT RAISE(ABORT, 'Custom field values cannot be deleted'); END;

    CREATE TRIGGER IF NOT EXISTS TR_Payments_SessionSamePatient
      BEFORE INSERT ON Payments
      WHEN NEW.SessionId IS NOT NULL AND NOT EXISTS(
        SELECT 1 FROM Sessions s
        WHERE s.SessionId=NEW.SessionId
          AND s.PatientId=NEW.PatientId
          AND s.Status<>2
      )
      BEGIN SELECT RAISE(ABORT, 'Payment session must belong to the same patient and not be cancelled'); END;

    CREATE TRIGGER IF NOT EXISTS TR_ConsentEvidence_SamePatientAndType
      BEFORE INSERT ON ConsentEvidence
      WHEN NOT EXISTS(
        SELECT 1
        FROM Consents c
        INNER JOIN Attachments a ON a.AttachmentId=NEW.AttachmentId
        WHERE c.ConsentId=NEW.ConsentId
          AND c.PatientId=a.PatientId
          AND a.MediaType IN ('application/pdf','image/png','image/jpeg')
      )
      BEGIN SELECT RAISE(ABORT, 'Consent evidence must be a PDF/image attachment belonging to the same patient'); END;
    CREATE TRIGGER IF NOT EXISTS TR_ConsentEvidence_NoUpdate
      BEFORE UPDATE ON ConsentEvidence
      BEGIN SELECT RAISE(ABORT, 'Consent evidence links are immutable'); END;
    CREATE TRIGGER IF NOT EXISTS TR_ConsentEvidence_NoDelete
      BEFORE DELETE ON ConsentEvidence
      BEGIN SELECT RAISE(ABORT, 'Consent evidence links cannot be deleted'); END;

    -- Keep persisted status integers aligned with the public domain enums.
    CREATE TRIGGER IF NOT EXISTS TR_Patients_StatusRange_Insert
      BEFORE INSERT ON Patients
      WHEN NEW.Status NOT BETWEEN 0 AND 2
      BEGIN SELECT RAISE(ABORT, 'Patient status is invalid'); END;
    CREATE TRIGGER IF NOT EXISTS TR_Patients_StatusRange_Update
      BEFORE UPDATE OF Status ON Patients
      WHEN NEW.Status NOT BETWEEN 0 AND 2
      BEGIN SELECT RAISE(ABORT, 'Patient status is invalid'); END;

    CREATE TRIGGER IF NOT EXISTS TR_Sessions_StatusRange_Insert
      BEFORE INSERT ON Sessions
      WHEN NEW.Status NOT BETWEEN 0 AND 2
      BEGIN SELECT RAISE(ABORT, 'Session status is invalid'); END;
    CREATE TRIGGER IF NOT EXISTS TR_Sessions_StatusTransition
      BEFORE UPDATE OF Status ON Sessions
      WHEN OLD.Status<>0 OR NEW.Status NOT IN (1,2)
      BEGIN SELECT RAISE(ABORT, 'Only Draft sessions can transition to Completed or Cancelled'); END;

    CREATE TRIGGER IF NOT EXISTS TR_Appointments_StatusRange_Insert
      BEFORE INSERT ON Appointments
      WHEN NEW.Status NOT BETWEEN 0 AND 4
      BEGIN SELECT RAISE(ABORT, 'Appointment status is invalid'); END;
    CREATE TRIGGER IF NOT EXISTS TR_Appointments_StatusTransition
      BEFORE UPDATE OF Status ON Appointments
      WHEN OLD.Status<>0 OR NEW.Status NOT IN (1,2,3,4)
      BEGIN SELECT RAISE(ABORT, 'Only Booked appointments can transition to a final status'); END;
    """;
}
