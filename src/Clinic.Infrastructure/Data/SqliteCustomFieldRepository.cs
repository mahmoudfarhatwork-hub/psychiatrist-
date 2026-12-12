using Clinic.Application.CustomFields;
using Clinic.Domain.Models;

namespace Clinic.Infrastructure.Data;

/// <summary>
/// Stores versioned patient-field definitions and append-only values.
/// This first UI workflow is patient-scoped; session-scoped fields remain a separate task.
/// </summary>
public sealed class SqliteCustomFieldRepository(SqlCipherDatabase database)
{
    public IReadOnlyList<PatientCustomField> ListForPatient(Guid patientId)
    {
        if (patientId == Guid.Empty) throw new ArgumentException("Patient ID is required.", nameof(patientId));
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT d.FieldId,d.SectionName,d.FieldName,d.DataType,d.IsRequired,d.SortOrder,d.TemplateVersion,
                (SELECT v.ValueJson FROM CustomFieldValues v
                 WHERE v.PatientId=$patient AND v.FieldId=d.FieldId
                 ORDER BY v.CreatedAt DESC,v.ValueId DESC LIMIT 1) AS ValueJson
            FROM CustomFieldDefinitions d
            WHERE d.IsActive=1
            ORDER BY d.SectionName COLLATE NOCASE,d.SortOrder,d.FieldName COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<PatientCustomField>();
        while (reader.Read())
        {
            var dataType = reader.GetString(3);
            var json = reader.IsDBNull(7) ? null : reader.GetString(7);
            rows.Add(new PatientCustomField(
                Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2), dataType,
                reader.GetInt32(4) == 1, reader.GetInt32(5), reader.GetInt32(6),
                json is null ? null : CustomFieldRules.ToEditorValue(dataType, json)));
        }
        return rows;
    }

    public Guid CreatePatientFieldVersion(
        string sectionName,
        string fieldName,
        string dataType,
        bool required,
        int sortOrder = 0)
    {
        CustomFieldRules.ValidateDefinition(sectionName, fieldName, dataType, sortOrder);
        var section = sectionName.Trim();
        var name = fieldName.Trim();
        var id = Guid.NewGuid();
        var createdAt = DateTimeOffset.UtcNow;
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        using var versionCommand = connection.CreateCommand();
        versionCommand.Transaction = transaction;
        versionCommand.CommandText = """
            SELECT COALESCE(MAX(TemplateVersion),0)+1 FROM CustomFieldDefinitions
            WHERE SectionName=$section COLLATE NOCASE AND FieldName=$name COLLATE NOCASE;
            """;
        versionCommand.Parameters.AddWithValue("$section", section);
        versionCommand.Parameters.AddWithValue("$name", name);
        var version = Convert.ToInt32(versionCommand.ExecuteScalar());

        using (var retire = connection.CreateCommand())
        {
            retire.Transaction = transaction;
            retire.CommandText = """
                UPDATE CustomFieldDefinitions SET IsActive=0
                WHERE SectionName=$section COLLATE NOCASE
                  AND FieldName=$name COLLATE NOCASE AND IsActive=1;
                """;
            retire.Parameters.AddWithValue("$section", section);
            retire.Parameters.AddWithValue("$name", name);
            retire.ExecuteNonQuery();
        }

        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO CustomFieldDefinitions(FieldId,SectionName,FieldName,DataType,IsRequired,SortOrder,TemplateVersion,IsActive,CreatedAt)
                VALUES($id,$section,$name,$type,$required,$order,$version,1,$created);
                """;
            insert.Parameters.AddWithValue("$id", id.ToString("D"));
            insert.Parameters.AddWithValue("$section", section);
            insert.Parameters.AddWithValue("$name", name);
            insert.Parameters.AddWithValue("$type", dataType);
            insert.Parameters.AddWithValue("$required", required ? 1 : 0);
            insert.Parameters.AddWithValue("$order", sortOrder);
            insert.Parameters.AddWithValue("$version", version);
            insert.Parameters.AddWithValue("$created", createdAt.ToString("O"));
            insert.ExecuteNonQuery();
        }

        AuditWriter.Write(connection, transaction, "PatientCustomFieldVersionCreated", "CustomField",
            id.ToString("D"), $"TemplateVersion={version};Required={required}");
        transaction.Commit();
        return id;
    }

    public void SavePatientValues(Guid patientId, IReadOnlyDictionary<Guid, string?> values)
    {
        if (patientId == Guid.Empty) throw new ArgumentException("Patient ID is required.", nameof(patientId));
        ArgumentNullException.ThrowIfNull(values);
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        using (var patient = connection.CreateCommand())
        {
            patient.Transaction = transaction;
            patient.CommandText = "SELECT 1 FROM Patients WHERE PatientId=$id AND Status<>$archived;";
            patient.Parameters.AddWithValue("$id", patientId.ToString("D"));
            patient.Parameters.AddWithValue("$archived", (int)PatientStatus.Archived);
            if (patient.ExecuteScalar() is null) throw new KeyNotFoundException("ملف المريض غير موجود أو مؤرشف.");
        }

        var definitions = new List<(Guid Id, string Type, bool Required, int Version)>();
        using (var fields = connection.CreateCommand())
        {
            fields.Transaction = transaction;
            fields.CommandText = """
                SELECT FieldId,DataType,IsRequired,TemplateVersion
                FROM CustomFieldDefinitions WHERE IsActive=1;
                """;
            using var reader = fields.ExecuteReader();
            while (reader.Read())
                definitions.Add((Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetInt32(2) == 1, reader.GetInt32(3)));
        }
        if (values.Count != definitions.Count || definitions.Any(field => !values.ContainsKey(field.Id)))
            throw new ArgumentException("قائمة القيم لا تطابق مجموعة الحقول النشطة الحالية.", nameof(values));

        var normalized = definitions.Select(field => (
            field.Id, field.Version,
            Json: CustomFieldRules.NormalizeValue(field.Type, values[field.Id], field.Required))).ToArray();

        var createdAt = DateTimeOffset.UtcNow;
        foreach (var field in normalized)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO CustomFieldValues(ValueId,PatientId,SessionId,FieldId,TemplateVersion,ValueJson,CreatedAt)
                VALUES($id,$patient,NULL,$field,$version,$value,$created);
                """;
            insert.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
            insert.Parameters.AddWithValue("$patient", patientId.ToString("D"));
            insert.Parameters.AddWithValue("$field", field.Id.ToString("D"));
            insert.Parameters.AddWithValue("$version", field.Version);
            insert.Parameters.AddWithValue("$value", field.Json);
            insert.Parameters.AddWithValue("$created", createdAt.ToString("O"));
            insert.ExecuteNonQuery();
        }

        AuditWriter.Write(connection, transaction, "PatientCustomFieldsSaved", "Patient",
            patientId.ToString("D"), $"FieldCount={normalized.Length}");
        transaction.Commit();
    }
}
