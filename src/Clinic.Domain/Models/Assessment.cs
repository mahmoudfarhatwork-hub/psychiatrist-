namespace Clinic.Domain.Models;

public sealed record AssessmentTemplate(
    Guid TemplateId,
    string Name,
    int VersionNo,
    string? Description,
    string? ScoringMethod,
    bool IsActive,
    DateTimeOffset CreatedAt)
{
    public string DisplayTitle => $"{Name} — الإصدار {VersionNo}";
}

public sealed record AssessmentQuestion(
    Guid QuestionId,
    Guid TemplateId,
    string Prompt,
    string AnswerType,
    IReadOnlyList<string> Options,
    int SortOrder);

public sealed class AssessmentQuestionDraft
{
    public string Prompt { get; set; } = string.Empty;
    public string AnswerType { get; set; } = "Text";
    public string OptionsText { get; set; } = string.Empty;
}

public sealed record PatientAssessment(
    Guid AssessmentId,
    Guid PatientId,
    Guid TemplateId,
    string TemplateName,
    int TemplateVersion,
    DateTimeOffset TakenAt,
    double? TotalScore,
    string? Notes);
