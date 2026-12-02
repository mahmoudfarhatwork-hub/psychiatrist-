using Clinic.Domain.Models;
using Microsoft.Data.Sqlite;

namespace Clinic.Infrastructure.Data;

/// <summary>
/// Registers patient attachments only after the file has been encrypted with the installation key.
/// The original source is never copied to the clinic storage directory.
/// </summary>
public sealed class SqliteAttachmentRepository
{
    private static readonly IReadOnlyDictionary<string, string> AllowedMediaTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = "application/pdf",
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".webp"] = "image/webp"
        };

    private readonly SqlCipherDatabase _database;
    private readonly string _storageRoot;

    public SqliteAttachmentRepository(SqlCipherDatabase database, string storageDirectory)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _storageRoot = Path.GetFullPath(storageDirectory ?? throw new ArgumentNullException(nameof(storageDirectory)));
        Directory.CreateDirectory(_storageRoot);
    }

    public IReadOnlyList<PatientAttachment> ListForPatient(Guid patientId)
    {
        if (patientId == Guid.Empty) throw new ArgumentException("Patient ID is required.", nameof(patientId));
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT AttachmentId, PatientId, DisplayName, MediaType, PlainSize, CreatedAt
            FROM Attachments
            WHERE PatientId=$patient
            ORDER BY CreatedAt DESC;
            """;
        command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<PatientAttachment>();
        while (reader.Read())
        {
            rows.Add(new PatientAttachment(
                Guid.Parse(reader.GetString(0)),
                Guid.Parse(reader.GetString(1)),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt64(4),
                DateTimeOffset.Parse(reader.GetString(5))));
        }
        return rows;
    }

    public async Task<PatientAttachment> AddForPatientAsync(
        Guid patientId,
        string displayName,
        Stream source,
        CancellationToken cancellationToken = default)
    {
        if (patientId == Guid.Empty) throw new ArgumentException("Patient ID is required.", nameof(patientId));
        ArgumentNullException.ThrowIfNull(source);

        var safeName = Path.GetFileName(displayName?.Trim());
        if (string.IsNullOrWhiteSpace(safeName) || safeName.Length > 200 ||
            safeName.Any(char.IsControl) || safeName is "." or "..")
            throw new ArgumentException("اسم المرفق غير صالح أو أطول من 200 حرف.", nameof(displayName));

        var extension = Path.GetExtension(safeName);
        if (!AllowedMediaTypes.TryGetValue(extension, out var mediaType))
            throw new InvalidDataException("الأنواع المسموحة حاليًا: PDF وPNG وJPG وWEBP فقط.");

        using var store = _database.CreateAttachmentStore(_storageRoot);
        var saved = await store.SaveAsync(source, cancellationToken);
        try
        {
            var createdAt = DateTimeOffset.UtcNow;
            using var connection = _database.OpenConnection();
            using var transaction = connection.BeginTransaction();

            using (var patient = connection.CreateCommand())
            {
                patient.Transaction = transaction;
                patient.CommandText = "SELECT 1 FROM Patients WHERE PatientId=$id AND Status<>2;";
                patient.Parameters.AddWithValue("$id", patientId.ToString("D"));
                if (patient.ExecuteScalar() is null)
                    throw new KeyNotFoundException("ملف المريض غير موجود أو مؤرشف.");
            }

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO Attachments(
                        AttachmentId, PatientId, SessionId, DisplayName, MediaType,
                        PlainSize, EncryptedPath, Sha256, CreatedAt)
                    VALUES($id, $patient, NULL, $name, $type, $size, $path, $sha, $created);
                    """;
                command.Parameters.AddWithValue("$id", saved.AttachmentId.ToString("D"));
                command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
                command.Parameters.AddWithValue("$name", safeName);
                command.Parameters.AddWithValue("$type", mediaType);
                command.Parameters.AddWithValue("$size", saved.Size);
                command.Parameters.AddWithValue("$path", saved.StoredPath);
                command.Parameters.AddWithValue("$sha", saved.Sha256);
                command.Parameters.AddWithValue("$created", createdAt.ToString("O"));
                command.ExecuteNonQuery();
            }

            AuditWriter.Write(connection, transaction, "PatientAttachmentAdded", "Attachment",
                saved.AttachmentId.ToString("D"), $"MediaType={mediaType};SizeBytes={saved.Size}");
            transaction.Commit();

            return new PatientAttachment(saved.AttachmentId, patientId, safeName, mediaType, saved.Size, createdAt);
        }
        catch
        {
            try { if (File.Exists(saved.StoredPath)) File.Delete(saved.StoredPath); } catch (IOException) { }
            throw;
        }
    }
}
