using System.Security.Cryptography;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Data;
using Xunit;

namespace Clinic.Tests;

public sealed class FinanceSessionAndReceiptIntegrationTests
{
    [Fact]
    public void PaymentCanLinkOnlyToAnActiveSessionOwnedByTheSamePatient()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicFinanceTests", Guid.NewGuid().ToString("N"));
        var paths = new ClinicPaths(root);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var database = new SqlCipherDatabase(paths.DatabasePath, key);
            database.Initialize();

            var patients = new SqlitePatientRepository(database);
            var first = patients.Create(new PatientDraft("Synthetic Finance Patient One", null, null, null, null, null, null));
            var second = patients.Create(new PatientDraft("Synthetic Finance Patient Two", null, null, null, null, null, null));

            var sessions = new SqliteSessionRepository(database);
            var validSession = sessions.Create(new SessionDraft(
                first.PatientId, DateTimeOffset.UtcNow, 50, "Consultation",
                "Synthetic note", "Synthetic assessment", "Synthetic progress", "Synthetic goal", "Synthetic plan", "Synthetic follow-up"));
            var otherPatientSession = sessions.Create(new SessionDraft(
                second.PatientId, DateTimeOffset.UtcNow, 50, "Consultation",
                "Synthetic note", "Synthetic assessment", "Synthetic progress", "Synthetic goal", "Synthetic plan", "Synthetic follow-up"));

            var finance = new SqliteFinanceRepository(database);
            var receipt = finance.RecordPayment(new PaymentDraft(
                first.PatientId, 12550, "EGP", "Cash", "Synthetic test payment", validSession));

            var now = DateTimeOffset.UtcNow;
            var payments = finance.ListPayments(now.AddDays(-1), now.AddDays(1));
            var saved = Assert.Single(payments);
            Assert.Equal(receipt, saved.ReceiptNumber);
            Assert.Equal(first.PatientId, saved.PatientId);
            Assert.Equal(validSession, saved.SessionId);
            Assert.Equal(12550L, saved.AmountMinor);

            Assert.Throws<InvalidOperationException>(() => finance.RecordPayment(new PaymentDraft(
                first.PatientId, 5000, "EGP", "Cash", "Wrong patient session", otherPatientSession)));

            var afterRejected = finance.ListPayments(now.AddDays(-1), now.AddDays(1));
            Assert.Single(afterRejected);

            var summary = finance.GetSummary(now.AddDays(-1), now.AddDays(1));
            Assert.Equal(12550L, summary.PaymentsMinor);
            Assert.Equal(1, summary.PaymentCount);

            Assert.Empty(finance.ListPayments(now.AddYears(-2), now.AddYears(-1)));

            using var connection = database.OpenConnection();
            using var direct = connection.CreateCommand();
            direct.CommandText = """
                INSERT INTO Payments(PaymentId,PatientId,SessionId,AmountMinor,Currency,PaidAt,Method,ReceiptNumber,Notes,CreatedAt)
                VALUES($id,$patient,$session,100,'EGP',$now,'Cash','RCPT-TEST-TRIGGER',NULL,$now);
                """;
            direct.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
            direct.Parameters.AddWithValue("$patient", first.PatientId.ToString("D"));
            direct.Parameters.AddWithValue("$session", otherPatientSession.ToString("D"));
            direct.Parameters.AddWithValue("$now", now.ToUniversalTime().ToString("O"));
            Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => direct.ExecuteNonQuery());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
