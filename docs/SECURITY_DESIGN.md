# Security design — development implementation

## Implemented in source

- Master password verifier: PBKDF2-HMAC-SHA256, 600,000 iterations, 16-byte random salt, 32-byte verifier, fixed-time comparison.
- Database key: 32 random bytes.
- Local key storage: Windows DPAPI `CurrentUser` scope with application-specific entropy.
- Recovery: 64-character hex recovery code, PBKDF2-HMAC-SHA256 with 900,000 iterations and random 16-byte salt; AES-256-GCM wraps the database key using a distinct 12-byte nonce and 16-byte tag.
- SQLCipher licensing: a process-scoped license value can be imported once and protected locally with DPAPI. The official .NET SQLCipher runtime requires a valid Commercial Edition / Enterprise license; none is supplied in this repository.
- SQLCipher enforcement: `PRAGMA cipher_version` required; the app has no fallback to plain SQLite.
- Attachments: independent derived key per attachment, AES-256-GCM, random 12-byte nonce, authenticated attachment GUID, 50 MiB size cap, opaque GUID filenames.
- Database: `foreign_keys`, `secure_delete`, `cipher_memory_security`, WAL and FULL synchronous mode.
- Audit metadata does not intentionally store patient names, notes, passwords or keys.
- Database triggers block update/delete of historical session-note and patient clinical-history version content; only the current-version marker may change when a new version is appended.
- Audit log rows have update/delete prevention triggers.
- Idle lock tracks activity in WPF modal windows; the lock flow closes the active editor and clears visible dashboard collections before disposing the database key.
- Backup archive validation checks file count/size, path traversal, duplicate names, manifest paths, exact declared file set, file lengths, SHA-256 hashes, encrypted DB integrity, and encrypted attachment authentication. Same-install restore creates a safety backup and stages replacement with rollback on failure.

## Required before real use

1. Obtain a valid official SQLCipher Commercial Edition / Enterprise license and a matching native Windows runtime under the intended application distribution terms.
2. Verify the entire database file, WAL, journal and temporary files are encrypted by inspecting an actual Windows test database.
3. Complete a recovery workflow that restores a backup onto a clean Windows profile/device using only the recovery material.
4. Harden first-run/recovery file replacement as a recoverable multi-file transaction.
5. Verify idle lock after 10 minutes, reauthentication, modal-dialog activity and memory-clearing lifecycle on Windows.
6. Add safe attachment preview with no unencrypted temporary files or guaranteed cleanup on crash.
7. Review Windows ACLs, BitLocker/device protection, memory exposure, clipboard behavior and crash dumps.
8. Conduct independent security review and legal/privacy review before real patient data.

## Fail-closed rule

If SQLCipher licensing, native provider detection, or database integrity verification fails, the application must stop. It must never silently create or open an ordinary SQLite database.

## Security claims not yet verified

The cryptographic routines and guards exist in source, but have not been compiled, dependency-audited, or runtime-tested on Windows in this environment. Do not interpret this document as a security certification or production readiness statement.
