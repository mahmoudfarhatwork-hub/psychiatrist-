namespace Clinic.Domain.Models;

public sealed record TreatmentPlan(
    Guid PlanId,
    Guid PatientId,
    string Description,
    string Status,
    DateOnly StartedAt,
    DateOnly? ReviewAt,
    DateTimeOffset CreatedAt);

public sealed record TreatmentPlanDraft(
    string Description,
    string Status,
    DateOnly StartedAt,
    DateOnly? ReviewAt);

public sealed record TreatmentGoal(
    Guid GoalId,
    Guid PlanId,
    string GoalText,
    string ProgressStatus,
    string? ReviewNotes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
