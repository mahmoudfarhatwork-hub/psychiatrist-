# SQLCipher Windows runtime and licensing gate

The application is deliberately fail-closed: it must not create or open an ordinary, unencrypted SQLite database.

## Required .NET packages

The current project references `Microsoft.Data.Sqlite.Core` and the legacy `SQLitePCLRaw.bundle_zetetic` 2.x batteries package. These references alone do **not** prove that the official SQLCipher native runtime is present.

Zetetic's current .NET integration documentation describes this setup:

1. Use `Microsoft.Data.Sqlite.Core` (not `Microsoft.Data.Sqlite`, which brings a competing native SQLite dependency).
2. Add the official platform-specific native package for the executable project, such as `sqlcipher-windows`.
3. Add the supported SQLCipher SQLitePCLRaw provider. For projects that still use the SQLitePCLRaw 2.x batteries model, use the matching `SQLitePCLRaw.bundle_zetetic` package as described by Zetetic.
4. Initialize the SQLCipher provider early in the application lifecycle and confirm `PRAGMA cipher_version` returns a non-empty value.

Official .NET integration packages are distributed via Zetetic's Commercial Edition / Enterprise licensing and local NuGet package sources. The exact package versions must be selected as a compatible set from the vendor's release package. Do not guess a provider/native package version or substitute a public third-party `e_sqlcipher` bundle.

References:
- https://www.zetetic.net/sqlcipher/sqlcipher-for-dotnet/
- https://www.zetetic.net/sqlcipher/license/

## Licensing

Commercial and Enterprise .NET packages require a valid license code. No license, vendor NuGet package, or native SQLCipher runtime is included in this repository. A trial license is for internal evaluation only; it is not permission to redistribute a production application.

For a development run, set the process-scoped variable before startup:

```powershell
$env:PSYCHIATRIC_CLINIC_SQLCIPHER_LICENSE = Read-Host "SQLCipher license code"
.\scripts\Run-Dev.ps1
```

The application imports the value, protects a local copy with Windows DPAPI for the current user, and clears the process environment variable. Never commit a license code to Git.

## Runtime enforcement

At startup the application applies `PRAGMA cipher_license` on an in-memory connection, checks the SQLCipher provider, and refuses to continue when the licensed runtime is unavailable. It has no plaintext SQLite fallback.

Do not place a standard SQLite `sqlite3.dll` in this directory or rename an unrelated binary to `sqlcipher.dll`.

## Required Windows acceptance tests

After the exact vendor packages are installed:

- Build and publish x64 using the approved distribution terms.
- Confirm the application loads the SQLCipher provider and an encrypted database is created.
- Confirm the database cannot be opened without the database key.
- Inspect the database, WAL/journal, temporary files, backup and restore behavior.
- Test key lifecycle, DPAPI, recovery, abrupt process termination and clean-install recovery.
- Use synthetic records only. Do not test with real patient records.

A successful .NET build alone does not verify that SQLCipher is loaded or that database files are encrypted.
