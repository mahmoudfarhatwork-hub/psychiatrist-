using Microsoft.Data.Sqlite;

namespace Clinic.Infrastructure.Data;

/// <summary>
/// Loads the application-bundled SQLCipher Community Edition native library through
/// SQLitePCLRaw's dynamic Cdecl provider. A normal SQLite library is rejected before use.
/// </summary>
public static class SqlCipherNativeProvider
{
    private static readonly object Gate = new();
    private static bool _initialized;
    private static string? _loadedLibraryPath;
    private static SqlCipherLibraryAdapter? _libraryAdapter;

    public static string Initialize(string? nativeLibraryPath = null)
    {
        lock (Gate)
        {
            var path = Path.GetFullPath(nativeLibraryPath ??
                Path.Combine(AppContext.BaseDirectory, "sqlcipher.dll"));
            if (!File.Exists(path))
                throw new FileNotFoundException(
                    "The SQLCipher Community Edition native runtime is missing. The application will not use plaintext SQLite.",
                    path);

            if (_initialized)
            {
                if (!string.Equals(path, _loadedLibraryPath, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("A different SQLCipher native library is already loaded in this process.");
                return GetCipherVersion();
            }

            _libraryAdapter = new SqlCipherLibraryAdapter(path);
            SQLitePCL.SQLite3Provider_dynamic_cdecl.Setup("sqlite3", _libraryAdapter);
            SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_dynamic_cdecl());

            var version = RunEncryptionProbe();
            _loadedLibraryPath = path;
            _initialized = true;
            return version;
        }
    }

    private static string RunEncryptionProbe()
    {
        using var connection = new SqliteConnection("Data Source=:memory:;Mode=Memory;Cache=Private;Pooling=False");
        connection.Open();

        using (var keyProbe = connection.CreateCommand())
        {
            keyProbe.CommandText = "PRAGMA key = 'PsychiatricClinic-Startup-Probe-v1'; CREATE TABLE _cipher_startup_probe (Id INTEGER PRIMARY KEY); INSERT INTO _cipher_startup_probe(Id) VALUES(1);";
            keyProbe.ExecuteNonQuery();
        }

        var version = GetCipherVersion(connection);
        if (string.IsNullOrWhiteSpace(version))
            throw new InvalidOperationException("The loaded native library does not expose SQLCipher. Plain SQLite is not permitted.");
        using var integrity = connection.CreateCommand();
        integrity.CommandText = "PRAGMA cipher_integrity_check;";
        using var reader = integrity.ExecuteReader();
        // SQLCipher Community Edition may return the single text row "ok" when the
        // encrypted in-memory probe passes; some versions return no rows. Only error text fails.
        while (reader.Read())
        {
            var result = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SQLCipher startup encryption self-check failed: " + result);
        }
        return version;
    }

    private static string GetCipherVersion()
    {
        using var connection = new SqliteConnection("Data Source=:memory:;Mode=Memory;Cache=Private;Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA cipher_version;";
        return Convert.ToString(command.ExecuteScalar()) ?? string.Empty;
    }

    private static string GetCipherVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA cipher_version;";
        return Convert.ToString(command.ExecuteScalar()) ?? string.Empty;
    }

    private sealed class SqlCipherLibraryAdapter : SQLitePCL.IGetFunctionPointer
    {
        private readonly IntPtr _library;

        public SqlCipherLibraryAdapter(string fullPath)
        {
            _library = System.Runtime.InteropServices.NativeLibrary.Load(fullPath);
            if (_library == IntPtr.Zero)
                throw new DllNotFoundException("Unable to load the bundled SQLCipher native library.");
        }

        public IntPtr GetFunctionPointer(string name)
        {
            return System.Runtime.InteropServices.NativeLibrary.TryGetExport(_library, name, out var address)
                ? address
                : IntPtr.Zero;
        }
    }
}
