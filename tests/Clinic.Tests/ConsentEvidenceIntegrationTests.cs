using System.Security.Cryptography;
using System.Text;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Data;
using Xunit;

namespace Clinic.Tests;

public sealed class ConsentEvidenceIntegrationTests
{
    [Fact]
    public async Task ConsentEvidenceIsSamePatientImmutableAndRetainedAfterWithdrawal()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicConsentEvidence", Guid.NewGuid().ToString("N"));
        var paths = new ClinicPaths(root);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var database = new SqlCipherDatabase(paths.DatabasePath, key);
            database.Initialize();

            var patients = new SqlitePatientRepository(database);
            var first = patients.Create(new PatientDraft("Synthetic Patient One", null, null, null, null, null, null));
            var second = patients.Create(new PatientDraft("Synthetic Patient Two", null, null, null, null, null, null));

            var attachments = new SqliteAttachmentRepository(database, paths.PatientFilesPath);
            var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\nSynthetic consent signature attachment\n%%EOF");
            PatientAttachment firstEvidence;
            PatientAttachment secondEvidence;

            await using (var firstInput = new MemoryStream(pdfBytes))
                firstEvidence = await attachments.AddForPatientAsync(first.PatientId, "consent-one.pdf", firstInput);
            await using (var secondInput = new MemoryStream(pdfBytes))
                secondEvidence = await attachments.AddForPatientAsync(second.PatientId, "consent-two.pdf", secondInput);

            var consents = new SqliteConsentRepository(database);
            var consentId = consents.Add(first.PatientId, new PatientConsentDraft(
                "Synthetic consent", "1.0", "PaperSignature", "Synthetic integration test", firstEvidence.AttachmentId));

            var saved = Assert.Single(consents.List(first.PatientId));
            Assert.Equal(firstEvidence.AttachmentId, saved.EvidenceAttachmentId);
            Assert.Equal("consent-one.pdf", saved.EvidenceDisplayName);

            var read = await attachments.ReadForPatientAsync(first.PatientId, firstEvidence.AttachmentId);
            try
            {
                Assert.Equal(pdfBytes, read.Content);
                Assert.Equal(firstEvidence.AttachmentId, read.Attachment.AttachmentId);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(read.Content);
            }

            await Assert.ThrowsAsync<KeyNotFoundException>(async () =>
            {
                _ = await attachments.ReadForPatientAsync(first.PatientId, secondEvidence.AttachmentId);
            });

            var originalHash = Convert.ToHexString(SHA256.HashData(pdfBytes));
            using (var connection = database.OpenConnection())
            using (var tamperHash = connection.CreateCommand())
            {
                tamperHash.CommandText = "UPDATE Attachments SET Sha256=$hash WHERE AttachmentId=$id;";
                tamperHash.Parameters.AddWithValue("$hash", new string('0', 64));
                tamperHash.Parameters.AddWithValue("$id", firstEvidence.AttachmentId.ToString("D"));
                tamperHash.ExecuteNonQuery();
            }
            await Assert.ThrowsAsync<CryptographicException>(async () =>
            {
                _ = await attachments.ReadForPatientAsync(first.PatientId, firstEvidence.AttachmentId);
            });
            using (var connection = database.OpenConnection())
            using (var restoreHash = connection.CreateCommand())
            {
                restoreHash.CommandText = "UPDATE Attachments SET Sha256=$hash WHERE AttachmentId=$id;";
                restoreHash.Parameters.AddWithValue("$hash", originalHash);
                restoreHash.Parameters.AddWithValue("$id", firstEvidence.AttachmentId.ToString("D"));
                restoreHash.ExecuteNonQuery();
            }

            Assert.Throws<InvalidOperationException>(() =>
                consents.Add(first.PatientId, new PatientConsentDraft(
                    "Wrong-patient evidence test", "1.0", "PaperSignature", null, secondEvidence.AttachmentId)));
            Assert.Single(consents.List(first.PatientId));

            using (var connection = database.OpenConnection())
            using (var update = connection.CreateCommand())
            {
                update.CommandText = "UPDATE ConsentEvidence SET LinkedAt='tampered' WHERE ConsentId=$id;";
                update.Parameters.AddWithValue("$id", consentId.ToString("D"));
                Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => update.ExecuteNonQuery());
            }

            using (var connection = database.OpenConnection())
            using (var delete = connection.CreateCommand())
            {
                delete.CommandText = "DELETE FROM ConsentEvidence WHERE ConsentId=$id;";
                delete.Parameters.AddWithValue("$id", consentId.ToString("D"));
                Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => delete.ExecuteNonQuery());
            }

            consents.Withdraw(consentId, "Synthetic withdrawal");
            var withdrawn = Assert.Single(consents.List(first.PatientId));
            Assert.True(withdrawn.IsWithdrawn);
            Assert.Equal(firstEvidence.AttachmentId, withdrawn.EvidenceAttachmentId);
            Assert.Equal("consent-one.pdf", withdrawn.EvidenceDisplayName);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
