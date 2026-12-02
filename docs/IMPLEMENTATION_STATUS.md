# Implementation status

Last updated: 2026-12-01

## Current milestone: 0.5.0 — clinical records, finance entry, recovery safeguards, and idle lock

### Implemented in source (not compiled in this environment)
- Multi-project .NET 10 WPF solution structure.
- Arabic RTL first-run/login/recovery windows and dashboard shell.
- PBKDF2-HMAC-SHA256 password verifier; random 256-bit database key protected by Windows DPAPI.
- AES-256-GCM recovery envelope and encrypted attachment component.
- Protected local import of the SQLCipher commercial license from a process environment variable.
- Fail-closed SQLCipher database initialization, integrity and foreign-key checks; no plaintext SQLite fallback.
- Patient create/search/update/archive with stable GUID-backed file number.
- Clinical sessions and append-only versioned note text, with read-only history viewer.
- Versioned patient medical/psychiatric history and read-only history viewer.
- Doctor-entered diagnoses; medication history and discontinuation.
- Treatment plans, goals, progress status, and review notes.
- Consent records with form version, recording method, and withdrawal status/evidence; signed-document attachment linkage remains pending.
- Appointment creation/list/status and overlap prevention.
- Finance entry for EGP payments and expenses, unique local receipt identifiers, and current-month totals using integer piastres.
- Basic append-only audit logs and database triggers protecting historical clinical text.
- Backup package creation with encrypted DB, encrypted attachments, recovery envelope, manifest, path limits, exact file-set validation, length and SHA-256 verification.
- Same-install restore with pre-restore backup, staged files, verification and rollback on failure.
- Fixed 10-minute idle lock and explicit lock action; active dialogs are closed and visible collections cleared before DB key disposal.
- Offline source/schema validator in `scripts/validate_source.py`.

### Implemented checks actually run in this authoring environment
- 17 XAML/project XML files parsed successfully.
- 52 XAML event-handler references resolved by the source validator.
- SQLite schema smoke test passed: 27 tables and 6 triggers created.
- Synthetic relational check passed (`PRAGMA foreign_key_check`).
- Synthetic tests confirmed session-note and clinical-history version content cannot be edited/deleted, while the current-version marker can change.
- Synthetic checks confirmed audit rows cannot be updated or deleted.
- Synthetic finance aggregation check passed: 12,550 minor units in payments and 2,550 in expenses produced a net 10,000 minor units.

These checks use Python's standard SQLite library. They do **not** prove SQLCipher encryption, C# compilation, WPF behavior, Windows DPAPI operation, or backup runtime correctness.

### Not implemented
- Clean-install backup recovery/import using only the recovery code.
- Consent attachment linkage, signed-form capture, and reviewed consent templates.
- Assessment template builder, scoring-rule editor, and patient assessment workflow.
- Complete custom patient/session fields builder and immutable form versions.
- Full prescription workflow, versioning, and printing.
- Attachment registration and safe preview UI.
- Clinical PDF reports, receipts, and export gates requiring reauthentication.
- PDF receipts, payment-to-session linkage, date-range financial reports, and export/reconciliation tools.
- Full day/week/month calendar and local reminder scheduler.
- Full English localization and theme settings.
- Automatic scheduled backup engine.
- Installer, icon, and user guide.

### Build and licensing blockers
- .NET SDK, C# compiler, MSBuild, and PowerShell are not installed in this authoring container. The WPF solution could not be compiled or tested.
- Official SQLCipher .NET packages require a SQLCipher Commercial Edition / Enterprise license. No license or native Windows binary is included.
- Native SQLCipher encryption, Windows DPAPI, idle-lock runtime, installation, and restore have not been tested on Windows.

### Next tasks
1. Obtain an appropriate official SQLCipher license and matching Windows runtime, or approve a different reviewed encryption architecture before real use.
2. Build/restore on Windows with .NET 10 and correct all compiler/test failures.
3. Test SQLCipher encryption, WAL/journal handling, DPAPI, and key lifecycle on a synthetic dataset.
4. Complete clean-install recovery using the recovery code.
5. Complete consent attachment linkage, then implement assessment templates and the versioned custom-fields builder.
6. Implement prescription versions/printing and attachment linking/preview.
7. Implement clinical/financial PDF reports, receipts, payment-to-session linkage, and reconciliation.
8. Implement full calendar/local reminders and localization.
9. Add installer and user documentation.
10. Run full Windows acceptance tests and independent security/privacy review.

## Release status

**Source development only. Not compiled. Not packaged as EXE or Setup.exe. Not tested on Windows. Not approved for patient use.**
