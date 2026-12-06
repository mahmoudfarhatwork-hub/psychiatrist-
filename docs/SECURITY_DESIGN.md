# Security design — implemented controls and release gates

## Implemented controls

- Master-password verifier: PBKDF2-HMAC-SHA256, 600,000 iterations, random 16-byte salt, 32-byte verifier, fixed-time comparison.
- Database key: random 256-bit value.
- Local key storage: Windows DPAPI CurrentUser scope with application-specific entropy.
- Recovery: 64-character hex recovery code; PBKDF2-HMAC-SHA256 key derivation and AES-256-GCM recovery envelope with a distinct nonce and authentication tag.
- Database: SQLCipher Community Edition v4.21.0 built from pinned official upstream source in Windows CI; SQLitePCLRaw dynamic Cdecl provider. Startup requires SQLCipher's non-empty `PRAGMA cipher_version` and an actual keyed crypto probe. There is no plaintext SQLite fallback.
- SQLCipher Community Edition notices and OpenSSL dependency notices are bundled with the Windows native output. A complete generated inventory for every managed/transitive/native dependency is still required before production distribution.
- Attachments: AES-256-GCM, derived key per attachment, random nonce, authenticated attachment identifier, bounded file size, opaque GUID filenames.
- In-app PNG/JPG preview checks patient ownership, authenticated decryption, expected length and SHA-256; decoded image is loaded in memory. PDF and WEBP are not opened externally or previewed in-app.
- Database connection enables foreign keys, secure delete, cipher memory security, WAL, full synchronous behavior and in-memory temporary storage.
- Audit metadata avoids intentionally storing patient names, notes, passwords, or keys; triggers protect selected immutable history/audit/evidence records.
- Single-instance mutex prevents two local app processes opening the same clinic profile concurrently.
- Idle lock is designed for 10 minutes, closes the active modal editor, clears dashboard collections, disposes the key-bearing DB object and returns to login.
- Backup archives contain a SQLCipher DB snapshot, already-encrypted attachments and a recovery envelope. Validation checks archive limits, path traversal, exact file list, sizes, hashes, DB integrity and attachment authentication. Same-install restore takes a safety backup and stages rollback. Clean-install restore verifies with the recovery code-derived key before installing and rotates the recovery material.

## Daily backup branch

The release-hardening branch adds one verified encrypted automatic backup per local day, retaining 30 days of app-managed `Automatic-yyyyMMdd.pcbackup` files. Its timer runs only while the WPF app is open. It is not a Windows background service or Task Scheduler job; the app being closed, Windows sleeping, or power being off prevents the timer from running. Manual and external/off-device backups are still required. This branch is pending its own CI/merge.

## Fail-closed rules

- If the SQLCipher runtime is missing, the crypto probe fails, or the encrypted DB cannot be authenticated, the application must stop.
- Never create or open an ordinary SQLite database as a fallback.
- Never put a plaintext patient attachment in a temporary disk file for preview.
- Do not overwrite an existing configured clinic during clean-install restore.

## Required before real patient data

1. Verify DB, WAL, SHM, journal, temporary files, backups and attachment files on an actual Windows device.
2. Run clean-install recovery and same-install restore/rollback with failure injection, including interruption and reboot.
3. Verify DPAPI/current-user behavior, file ACLs, idle lock, modal/native dialogs, key lifetime and crash dump exposure.
4. Complete installer upgrade/uninstall/reinstall and confirm data retention.
5. Generate and review the full license inventory for exact NuGet packages, transitive packages and native dependencies; preserve notices.
6. Complete independent security/privacy review, legal review for the intended jurisdiction, and clinician/clinic acceptance.

## Claims boundary

These controls are implemented in source and selectively tested. This document is not a security certification, privacy assessment, legal opinion, or clinical approval. A green CI run does not establish regulatory compliance or suitability for real patient records.
