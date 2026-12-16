using System.Security.Cryptography;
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

    /// <summary>
    /// Decrypts an attachment for the selected patient only and verifies its database hash and size.
    /// The returned plaintext byte array is owned by the caller and must be zeroed after preview/export.
    /// The encrypted file is resolved from its immutable attachment ID under the current storage root.
    /// Database rows created by older versions may contain an absolute path from another Windows profile;
    /// that path is deliberately not trusted or used during reads.
    /// </summary>
    public async Task<(PatientAttachment Attachment, byte[] Content)> ReadForPatientAsync(
        Guid patientId,
        Guid attachmentId,
        CancellationToken cancellationToken = default)
    {
        if (patientId == Guid.Empty) throw new ArgumentException("Patient ID is required.", nameof(patientId));
        if (attachmentId == Guid.Empty) throw new ArgumentException("Attachment ID is required.", nameof(attachmentId));

        string displayName;
        string mediaType;
        long plainSize;
        string expectedHash;
        DateTimeOffset createdAt;
        using (var connection = _database.OpenConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT DisplayName, MediaType, PlainSize, Sha256, CreatedAt
                FROM Attachments
                WHERE AttachmentId=$attachment AND PatientId=$patient;
                """;
            command.Parameters.AddWithValue("$attachment", attachmentId.ToString("D"));
            command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
            using var reader = command.ExecuteReader();
            if (!reader.Read())
                throw new KeyNotFoundException("المرفق غير موجود ضمن ملف هذا المريض.");
            displayName = reader.GetString(0);
            mediaType = reader.GetString(1);
            plainSize = reader.GetInt64(2);
            expectedHash = reader.GetString(3);
            createdAt = DateTimeOffset.Parse(reader.GetString(4));
        }

        var encryptedPath = Path.Combine(_storageRoot, attachmentId.ToString("N") + ".pcatt");
        using var store = _database.CreateAttachmentStore(_storageRoot);
        var content = await store.ReadAsync(attachmentId, encryptedPath, cancellationToken);
        try
        {
            if (content.LongLength != plainSize)
                throw new InvalidDataException("حجم المرفق بعد فك التشفير لا يطابق الفهرس.");
            byte[] storedDigest;
            try { storedDigest = Convert.FromHexString(expectedHash); }
            catch (FormatException ex) { throw new InvalidDataException("بصمة المرفق في قاعدة البيانات غير صالحة.", ex); }

            var actualDigest = SHA256.HashData(content);
            try
            {
                if (storedDigest.Length != actualDigest.Length ||
                    !CryptographicOperations.FixedTimeEquals(storedDigest, actualDigest))
                    throw new CryptographicException("بصمة المرفق لا تطابق السجل المحفوظ.");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(storedDigest);
                CryptographicOperations.ZeroMemory(actualDigest);
            }

            return (new PatientAttachment(
                attachmentId, patientId, displayName, mediaType, plainSize, createdAt), content);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(content);
            throw;
        }
    }

    private static bool IsExpectedFileSignature(string extension, ReadOnlySpan<byte> header)
    {
        return extension.ToLowerInvariant() switch
        {
            ".pdf" => header.Length >= 5 && header[..5].SequenceEqual("%PDF-"u8),
            ".png" => header.Length >= 8 && header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            ".jpg" or ".jpeg" => header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
            ".webp" => header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8),
            _ => false
        };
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
        if (!source.CanRead || !source.CanSeek)
            throw new InvalidDataException("مصدر الملف يجب أن يكون قابلًا للقراءة والبحث.");

        var originalPosition = source.Position;
        var header = new byte[12];
        try
        {
            var headerLength = await source.ReadAsync(header.AsMemory(), cancellationToken);
            if (!IsExpectedFileSignature(extension, header.AsSpan(0, headerLength)))
                throw new InvalidDataException("امتداد الملف لا يطابق نوع محتواه.");
        }
        finally
        {
            source.Position = originalPosition;
        }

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
                patient.CommandText = "SELECT 1 FROM Patients WHERE PatientId=$id AND Status<>$archived;";
                patient.Parameters.AddWithValue("$id", patientId.ToString("D"));
                patient.Parameters.AddWithValue("$archived", (int)PatientStatus.Archived);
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
            var attachment = new PatientAttachment(saved.AttachmentId, patientId, safeName, mediaType, saved.Size, createdAt);
            transaction.Commit();
            return attachment;
        }
        catch
        {
            try { if (File.Exists(saved.StoredPath)) File.Delete(saved.StoredPath); } catch (IOException) { }
            throw;
        }
    }
}
