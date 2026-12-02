# Architecture

## Current implementation

- `Clinic.Domain`: patient, clinical history, diagnoses, medication, session, appointment, and treatment-plan records.
- `Clinic.Application`: repository contracts.
- `Clinic.Infrastructure`: fail-closed SQLCipher database, initial schema, patient/session/appointment/clinical-record/treatment-plan/finance repositories, audit writer, local security bootstrap, protected SQLCipher license import, encrypted attachment store, backup verification, and same-install restore with rollback.
- `Clinic.Desktop`: WPF first-run, login/recovery, dashboard, patient, clinical-record, session, appointment, finance and backup views.
- `Clinic.Tests`: security and encrypted-attachment tests.
- `scripts/validate_source.py`: offline XML/XAML-handler and synthetic SQLite schema/trigger smoke tests. It does not compile C# or test encryption.

## Data flow

WPF View -> repository -> SQLite repository -> `SqlCipherDatabase` -> SQLCipher native provider.

No HTTP client, telemetry, remote database, remote authentication or cloud storage package is referenced by the application projects.

## Database key lifecycle

1. Generate a cryptographically random 32-byte database key.
2. Protect the local copy using Windows DPAPI CurrentUser scope.
3. Wrap a separate recovery copy using a key derived from a one-time 256-bit recovery code; AES-256-GCM authenticates the wrapped key.
4. The doctor login password has a separate PBKDF2-HMAC-SHA256 verifier and is not itself the SQLCipher key.
5. The database connection string is assembled in memory and is never logged.

## SQLCipher licensing and deployment gate

Official Zetetic SQLCipher .NET packages require Commercial Edition / Enterprise licensing. No license or native library is included. The startup flow imports the process-scoped license once, protects it with DPAPI, applies `PRAGMA cipher_license`, requires `PRAGMA cipher_version`, and stops if the official provider cannot be verified. The provider reference alone is not the native runtime or a license.

## Current boundary

The implementation is a development source baseline, not a production clinical information system. See `IMPLEMENTATION_STATUS.md` and `TEST_PLAN.md` for incomplete work and verification gates.
