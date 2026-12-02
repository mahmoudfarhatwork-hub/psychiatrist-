# Architecture

## Projects

- Clinic.Domain: patient, clinical history, session, assessment, custom-field, prescription, appointment/calendar, finance, consent, attachment, and treatment-plan models.
- Clinic.Application: repository contracts and application-level validation/rules for assessments, prescriptions, and custom patient fields.
- Clinic.Infrastructure: SQLCipher database boundary/schema, repositories, audit writer, local security bootstrap, SQLCipher license store, encrypted attachment store, backup verification, and same-install restore with rollback.
- Clinic.Desktop: WPF first-run/login/recovery, dashboard, patient and clinical record views, assessment workspace, prescription editor, custom fields, calendar, finance, session history, and recovery/backup windows.
- Clinic.Tests: unit/rule tests for security bootstrap, key lifecycle, encrypted attachments, finance amount handling, assessment/prescription/custom-field validation, and calendar ranges.
- scripts/validate_source.py: XML/XAML-handler and synthetic SQLite schema/constraint checks. It does not compile C# or test SQLCipher.

## Data flow

WPF view -> repository -> SqlCipherDatabase -> Microsoft.Data.Sqlite.Core -> configured SQLitePCLRaw SQLCipher provider.

The application scope is local-only: no cloud, external API, remote authentication, telemetry, or online analytics is required for clinic operation.

## Security/key lifecycle

1. A random 32-byte database key is created on first run.
2. The local copy is protected by Windows DPAPI CurrentUser scope.
3. A separate recovery copy is wrapped with AES-256-GCM using a key derived from a one-time recovery code.
4. The doctor password is stored only as a PBKDF2-HMAC-SHA256 verifier; it is not itself the database key.
5. The SQLCipher license value is imported from a process environment variable and stored locally in a DPAPI-protected file.
6. Database startup requires the selected provider to return a non-empty PRAGMA cipher_version; otherwise startup stops, with no plaintext fallback.

## Backup/restore boundary

Backup archives contain an encrypted database snapshot, already-encrypted attachment blobs, a recovery envelope, and a hash/size manifest. Archive validation checks paths, duplicate/extra entries, limits, lengths, and SHA-256 hashes, then verifies the encrypted database and each attachment. The existing restore method targets the same installation key and performs a pre-restore backup, staging, file replacement, verification, and rollback on failure.

Restoration to a clean Windows profile/device using only recovery material is not implemented yet.

## SQLCipher distribution gate

The current repository references Zetetic's Commercial .NET bundle and has no matching commercial license or native Windows runtime. The startup code is intentionally fail-closed. Do not replace the official binaries with an old third-party e_sqlcipher bundle. A Community Edition route is possible only after selecting an official-source build, documenting its BSD-style attributions/dependency notices, and validating the resulting native library on Windows.

## Release boundary

This is a development baseline. Passing compilation and unit tests does not certify encrypted database files, WPF behavior, backup/restore integrity, or suitability for clinical use.
