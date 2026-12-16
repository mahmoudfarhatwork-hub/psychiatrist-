using System.Text.Json;
using Clinic.Application.Assessments;
using Clinic.Domain.Models;

namespace Clinic.Infrastructure.Data;

/// <summary>
/// Stores immutable, versioned assessment templates and clinician-entered responses.
/// No automated scoring or diagnostic inference is performed.
/// </summary>
public sealed class SqliteAssessmentRepository(SqlCipherDatabase database)
{
    public IReadOnlyList<AssessmentTemplate> ListActiveTemplates()
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT TemplateId, Name, VersionNo, Description, ScoringMethod, IsActive, CreatedAt
            FROM AssessmentTemplates
            WHERE IsActive=1
            ORDER BY Name COLLATE NOCASE, VersionNo DESC;
            """;
        using var reader = command.ExecuteReader();
        var rows = new List<AssessmentTemplate>();
        while (reader.Read()) rows.Add(ReadTemplate(reader));
        return rows;
    }

    public IReadOnlyList<AssessmentQuestion> ListQuestions(Guid templateId)
    {
        if (templateId == Guid.Empty) throw new ArgumentException("Template ID is required.", nameof(templateId));
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT QuestionId, TemplateId, Prompt, AnswerType, OptionsJson, SortOrder
            FROM AssessmentQuestions
            WHERE TemplateId=$template
            ORDER BY SortOrder, QuestionId;
            """;
        command.Parameters.AddWithValue("$template", templateId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<AssessmentQuestion>();
        while (reader.Read())
        {
            var optionsJson = reader.IsDBNull(4) ? null : reader.GetString(4);
            var options = string.IsNullOrWhiteSpace(optionsJson)
                ? Array.Empty<string>()
                : JsonSerializer.Deserialize<string[]>(optionsJson) ?? Array.Empty<string>();
            rows.Add(new AssessmentQuestion(
                Guid.Parse(reader.GetString(0)),
                Guid.Parse(reader.GetString(1)),
                reader.GetString(2),
                reader.GetString(3),
                options,
                reader.GetInt32(5)));
        }
        return rows;
    }

    public Guid CreateTemplateVersion(
        string name,
        string? description,
        string? scoringMethod,
        IEnumerable<AssessmentQuestionDraft> questions)
    {
        var validated = AssessmentTemplateRules.ValidateTemplate(name, description, scoringMethod, questions);
        var templateName = name.Trim();
        var cleanDescription = Clean(description);
        var cleanScoringMethod = Clean(scoringMethod);
        var templateId = Guid.NewGuid();
        var createdAt = DateTimeOffset.UtcNow;

        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        using var versionCommand = connection.CreateCommand();
        versionCommand.Transaction = transaction;
        versionCommand.CommandText = "SELECT COALESCE(MAX(VersionNo),0)+1 FROM AssessmentTemplates WHERE Name=$name COLLATE NOCASE;";
        versionCommand.Parameters.AddWithValue("$name", templateName);
        var version = Convert.ToInt32(versionCommand.ExecuteScalar());

        using (var retire = connection.CreateCommand())
        {
            retire.Transaction = transaction;
            retire.CommandText = "UPDATE AssessmentTemplates SET IsActive=0 WHERE Name=$name COLLATE NOCASE AND IsActive=1;";
            retire.Parameters.AddWithValue("$name", templateName);
            retire.ExecuteNonQuery();
        }

        using (var insertTemplate = connection.CreateCommand())
        {
            insertTemplate.Transaction = transaction;
            insertTemplate.CommandText = """
                INSERT INTO AssessmentTemplates(TemplateId,Name,VersionNo,Description,ScoringMethod,IsActive,CreatedAt)
                VALUES($id,$name,$version,$description,$scoring,1,$created);
                """;
            insertTemplate.Parameters.AddWithValue("$id", templateId.ToString("D"));
            insertTemplate.Parameters.AddWithValue("$name", templateName);
            insertTemplate.Parameters.AddWithValue("$version", version);
            insertTemplate.Parameters.AddWithValue("$description", (object?)cleanDescription ?? DBNull.Value);
            insertTemplate.Parameters.AddWithValue("$scoring", (object?)cleanScoringMethod ?? DBNull.Value);
            insertTemplate.Parameters.AddWithValue("$created", createdAt.ToString("O"));
            insertTemplate.ExecuteNonQuery();
        }

        for (var index = 0; index < validated.Count; index++)
        {
            var question = validated[index];
            var questionId = Guid.NewGuid();
            var options = question.AnswerType == "SingleChoice"
                ? question.OptionsText.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
                : null;
            using var insertQuestion = connection.CreateCommand();
            insertQuestion.Transaction = transaction;
            insertQuestion.CommandText = """
                INSERT INTO AssessmentQuestions(QuestionId,TemplateId,Prompt,AnswerType,OptionsJson,ScoreRuleJson,SortOrder)
                VALUES($id,$template,$prompt,$type,$options,NULL,$order);
                """;
            insertQuestion.Parameters.AddWithValue("$id", questionId.ToString("D"));
            insertQuestion.Parameters.AddWithValue("$template", templateId.ToString("D"));
            insertQuestion.Parameters.AddWithValue("$prompt", question.Prompt);
            insertQuestion.Parameters.AddWithValue("$type", question.AnswerType);
            insertQuestion.Parameters.AddWithValue("$options", options is null ? DBNull.Value : JsonSerializer.Serialize(options));
            insertQuestion.Parameters.AddWithValue("$order", index);
            insertQuestion.ExecuteNonQuery();
        }

        AuditWriter.Write(connection, transaction, "AssessmentTemplateVersionCreated", "AssessmentTemplate",
            templateId.ToString("D"), $"Version={version};Questions={validated.Count}");
        transaction.Commit();
        return templateId;
    }

    public Guid SaveAssessment(
        Guid patientId,
        Guid templateId,
        IReadOnlyDictionary<Guid, string> answers,
        double? clinicianEnteredTotalScore,
        string? notes)
    {
        if (patientId == Guid.Empty) throw new ArgumentException("Patient ID is required.", nameof(patientId));
        if (templateId == Guid.Empty) throw new ArgumentException("Template ID is required.", nameof(templateId));
        ArgumentNullException.ThrowIfNull(answers);
        if (notes?.Length > 4000) throw new ArgumentException("ملاحظات التقييم تتجاوز 4000 حرفًا.", nameof(notes));
        if (clinicianEnteredTotalScore is { } score && (!double.IsFinite(score) || score < 0 || score > 1_000_000_000))
            throw new ArgumentOutOfRangeException(nameof(clinicianEnteredTotalScore), "الدرجة اليدوية يجب أن تكون رقمًا غير سالب.");

        var questions = ListQuestions(templateId);
        if (questions.Count == 0 || answers.Count != questions.Count)
            throw new ArgumentException("يجب الإجابة عن جميع أسئلة إصدار القالب المحدد.", nameof(answers));

        var normalizedAnswers = new List<(AssessmentQuestion Question, string AnswerJson)>();
        foreach (var question in questions)
        {
            if (!answers.TryGetValue(question.QuestionId, out var raw))
                throw new ArgumentException("توجد إجابة مفقودة في التقييم.", nameof(answers));
            normalizedAnswers.Add((question, AssessmentTemplateRules.NormalizeAnswer(question, raw)));
        }

        var assessmentId = Guid.NewGuid();
        var takenAt = DateTimeOffset.UtcNow;
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        using (var patient = connection.CreateCommand())
        {
            patient.Transaction = transaction;
            patient.CommandText = "SELECT 1 FROM Patients WHERE PatientId=$id AND Status<>$archived;";
            patient.Parameters.AddWithValue("$id", patientId.ToString("D"));
            patient.Parameters.AddWithValue("$archived", (int)PatientStatus.Archived);
            if (patient.ExecuteScalar() is null)
                throw new KeyNotFoundException("ملف المريض غير موجود أو مؤرشف.");
        }

        int templateVersion;
        using (var template = connection.CreateCommand())
        {
            template.Transaction = transaction;
            template.CommandText = "SELECT VersionNo FROM AssessmentTemplates WHERE TemplateId=$id AND IsActive=1;";
            template.Parameters.AddWithValue("$id", templateId.ToString("D"));
            var value = template.ExecuteScalar();
            if (value is null) throw new InvalidOperationException("قالب التقييم لم يعد نشطًا. اختر الإصدار النشط.");
            templateVersion = Convert.ToInt32(value);
        }

        using (var header = connection.CreateCommand())
        {
            header.Transaction = transaction;
            header.CommandText = """
                INSERT INTO Assessments(AssessmentId,PatientId,TemplateId,TemplateVersion,TakenAt,TotalScore,Notes,CreatedAt)
                VALUES($id,$patient,$template,$version,$taken,$score,$notes,$created);
                """;
            header.Parameters.AddWithValue("$id", assessmentId.ToString("D"));
            header.Parameters.AddWithValue("$patient", patientId.ToString("D"));
            header.Parameters.AddWithValue("$template", templateId.ToString("D"));
            header.Parameters.AddWithValue("$version", templateVersion);
            header.Parameters.AddWithValue("$taken", takenAt.ToString("O"));
            header.Parameters.AddWithValue("$score", (object?)clinicianEnteredTotalScore ?? DBNull.Value);
            header.Parameters.AddWithValue("$notes", (object?)Clean(notes) ?? DBNull.Value);
            header.Parameters.AddWithValue("$created", takenAt.ToString("O"));
            header.ExecuteNonQuery();
        }

        foreach (var (question, answerJson) in normalizedAnswers)
        {
            using var result = connection.CreateCommand();
            result.Transaction = transaction;
            result.CommandText = """
                INSERT INTO AssessmentResults(ResultId,AssessmentId,QuestionId,AnswerJson,Score,Notes)
                VALUES($id,$assessment,$question,$answer,NULL,NULL);
                """;
            result.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
            result.Parameters.AddWithValue("$assessment", assessmentId.ToString("D"));
            result.Parameters.AddWithValue("$question", question.QuestionId.ToString("D"));
            result.Parameters.AddWithValue("$answer", answerJson);
            result.ExecuteNonQuery();
        }

        AuditWriter.Write(connection, transaction, "AssessmentRecorded", "Assessment", assessmentId.ToString("D"),
            $"TemplateVersion={templateVersion};QuestionCount={normalizedAnswers.Count}");
        transaction.Commit();
        return assessmentId;
    }

    public IReadOnlyList<PatientAssessment> ListForPatient(Guid patientId)
    {
        if (patientId == Guid.Empty) throw new ArgumentException("Patient ID is required.", nameof(patientId));
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT a.AssessmentId,a.PatientId,a.TemplateId,t.Name,a.TemplateVersion,
                   a.TakenAt,a.TotalScore,a.Notes
            FROM Assessments a
            INNER JOIN AssessmentTemplates t ON t.TemplateId=a.TemplateId
            WHERE a.PatientId=$patient
            ORDER BY a.TakenAt DESC;
            """;
        command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<PatientAssessment>();
        while (reader.Read())
        {
            rows.Add(new PatientAssessment(
                Guid.Parse(reader.GetString(0)),
                Guid.Parse(reader.GetString(1)),
                Guid.Parse(reader.GetString(2)),
                reader.GetString(3),
                reader.GetInt32(4),
                DateTimeOffset.Parse(reader.GetString(5)),
                reader.IsDBNull(6) ? null : reader.GetDouble(6),
                reader.IsDBNull(7) ? null : reader.GetString(7)));
        }
        return rows;
    }

    private static AssessmentTemplate ReadTemplate(Microsoft.Data.Sqlite.SqliteDataReader reader) => new(
        Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetInt32(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.GetInt32(5) == 1, DateTimeOffset.Parse(reader.GetString(6)));

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
