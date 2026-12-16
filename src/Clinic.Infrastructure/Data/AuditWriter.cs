using System.Reflection;
using Microsoft.Data.Sqlite;

namespace Clinic.Infrastructure.Data;

internal static class AuditWriter
{
    public static void Write(SqliteConnection connection, SqliteTransaction transaction,
        string action, string entityType, string? entityId, string? summary = null)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO AuditLogs(AuditId, OccurredAt, Action, EntityType, EntityId, Outcome, ChangeSummary, AppVersion)
            VALUES($id,$at,$action,$type,$entityId,'Success',$summary,$version);
            """;
        cmd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
        cmd.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$action", action);
        cmd.Parameters.AddWithValue("$type", entityType);
        cmd.Parameters.AddWithValue("$entityId", (object?)entityId ?? DBNull.Value);
        // Summaries must contain action metadata only, never clinical text or patient names.
        cmd.Parameters.AddWithValue("$summary", (object?)summary ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$version", typeof(AuditWriter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0");
        cmd.ExecuteNonQuery();
    }
}
