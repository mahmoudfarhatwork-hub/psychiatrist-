namespace Clinic.Domain.Models;

public sealed record PatientCustomField(
    Guid FieldId,
    string SectionName,
    string FieldName,
    string DataType,
    bool IsRequired,
    int SortOrder,
    int TemplateVersion,
    string? ValueText);
