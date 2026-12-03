# Architecture

## Projects

- Clinic.Domain: patient, clinical history, session, assessment, custom-field, prescription, appointment/calendar, finance, consent, attachment, and treatment-plan models.
- Clinic.Application: repository contracts and application-level validation/rules.
- Clinic.Infrastructure: SQLCipher database boundary/schema, repositories, audit writer, DPAPI/password/recovery services, encrypted attachment store, backup verification, same-install restore and clean-install recovery.
- Clinic.Desktop: WPF first-run/login/recovery, dashboard, patient and clinical record views, assessment workspace, prescription editor, custom fields, calendar, finance, session history, attachment preview and backup/recovery screens.
- Clinic.Tests: security, SQLCipher, clean-install recovery, attachment/consent, finance and application rule tests.
- scripts/validate_source.py: XML/XAML-handler and synthetic SQLite schema/constraint checks; it does not compile C# or replace SQLCipher tests.

## Data flow

WPF view -> repository -> SqlCipherDatabase -> Microsoft.Data.Sqlite.Core -> configured SQLitePCLRaw dynamic Cdecl SQLCipher provider.

The application scope is local-only and single-doctor. There is no cloud sync, multi-user server, remote authentication, telemetry, or online analytics in the current product.

## Security and key lifecycle

1. Generate a random 32-byte database key on first run.
2. Protect the local key with Windows DPAPI CurrentUser.
3. Wrap a recovery copy of the key in AES-256-GCM using a key derived from the recovery code.
4. Store only a PBKDF2-HMAC-SHA256 verifier for the doctor password.
5. Load pinned SQLCipher Community Edition native runtime and require a successful keyed crypto probe / non-empty `PRAGMA cipher_version`. There is no plaintext database fallback.

## Attachments and consent evidence

Attachments are encrypted individually with AES-256-GCM. Preview supports PNG/JPG only and uses authenticated decrypted bytes in memory after patient ownership and integrity checks. Consent evidence links are append-only, patient-scoped and limited to PDF/PNG/JPG. A PDF can be retained as encrypted evidence but cannot currently be previewed in-app.

## Backup and recovery

Backup archives contain an encrypted SQLCipher snapshot, already encrypted attachment blobs, a recovery envelope and a manifest with SHA-256/size metadata. Verification rejects path traversal, duplicate/unexpected/missing entries, hash/size mismatch, DB integrity failure and attachment authentication failure.

Same-install restore creates a pre-restore safety backup, stages replacement and attempts rollback on failure. Clean-install recovery uses the old recovery code to validate and decrypt the recovery envelope, rewraps the key for the new Windows CurrentUser, sets a new password and rotates recovery code before the new profile is committed.

The release-hardening branch adds verified daily backups with retention while the app is open. It does not run after the WPF app exits.

## SQLCipher native distribution

SQLCipher Community Edition v4.21.0 is built in Windows CI from a pinned official upstream commit. The distribution includes the native SQLCipher library, required imported DLLs, build metadata and license notices. Runtime startup rejects a plain SQLite provider.

## Release boundary

Passing compilation, CI tests or package checks does not certify WPF usability, every Windows data-at-rest surface, regulatory compliance or clinical suitability. Real patient data remains prohibited until manual Windows acceptance and independent review are complete.
