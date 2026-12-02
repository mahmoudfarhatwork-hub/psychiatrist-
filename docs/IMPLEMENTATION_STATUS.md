# Implementation status

Last updated: 2026-12-02

## Current milestone: 0.5.x development baseline

This status reflects the source at the latest reviewed development commit and the Windows CI run. It is not a clinical release approval.

### Implemented in source

- .NET 10 WPF solution with separate Domain, Application, Infrastructure, Desktop, and Tests projects.
- Arabic RTL first-run, login/recovery, dashboard, patient, clinical record, session, appointment, finance, assessment, prescription, custom-field, calendar, and backup/recovery windows.
- Local single-doctor mode; no cloud, external API, telemetry, or remote authentication.
- PBKDF2-HMAC-SHA256 password verifier; random 256-bit database key protected by Windows DPAPI CurrentUser; AES-256-GCM recovery envelope.
- Protected import of a SQLCipher commercial license from a process-scoped environment variable.
- Fail-closed SQLCipher database layer: requires a valid license/provider and non-empty PRAGMA cipher_version; no plaintext SQLite fallback.
- Patient create/search/update/archive with stable GUID-backed file number.
- Versioned clinical sessions and read-only session history.
- Versioned medical/psychiatric history and read-only history viewer.
- Doctor-entered diagnoses, medication history/discontinuation, and treatment plans/goals/progress notes.
- Consent records with form/version metadata, recording method, and retained withdrawal evidence; signed-document linkage is still missing.
- Appointment creation, listing/status, overlap prevention, day/week/month calendar views, and local reminders.
- Finance entry for EGP payments and expenses, unique local receipt IDs, and current-month totals using integer piastres.
- Versioned assessment templates, clinician-entered answers, optional manually entered overall score, and assessment history linked to the template version. No automatic scoring or diagnosis.
- Versioned prescriptions and line items with doctor-entered medicine/dose/route/frequency/duration/instructions, history, and local print dialog. No drug suggestions or dose calculator.
- Versioned custom patient fields (text, number, date, boolean) with validation and append-only values.
- AES-256-GCM encrypted attachment storage/authentication component and attachment repository; complete patient-facing attachment preview workflow is pending.
- Clinical summary print view containing available clinical history and linked summaries. This uses the Windows print dialog (including Microsoft Print to PDF where installed); it is not a dedicated PDF-generation engine.
- Encrypted backup package creation with encrypted database/attachments, recovery envelope, manifest, path checks, SHA-256 checks, and same-install restore with pre-restore backup and rollback.
- Fixed 10-minute idle lock and explicit lock action.
- Append-only audit records and database triggers protecting historical clinical/assessment/prescription/custom-field content.
- Offline source/schema validator in scripts/validate_source.py.

### Verification actually completed

Latest inspected Windows CI run: 2026-12-02, run ID 46841081308, commit fa5929f3305e19e8e7bc0c7816561f2ce7d4e3cb.

- Windows Server 2025, .NET SDK 10.0.404.
- 21 XAML/project XML files parsed.
- 72 XAML event-handler references resolved.
- Synthetic SQLite schema validation: 29 tables and 29 triggers created; foreign-key and immutability/version/audit/consent/finance checks passed.
- Release build succeeded: 0 warnings, 0 errors.
- .NET tests: 28 passed, 0 failed, 0 skipped.
- Windows unit tests exercised DPAPI-backed setup/recovery and the encrypted attachment component using synthetic data.

### Not verified yet

- Official SQLCipher commercial license, matching native Windows SQLCipher runtime, and distribution rights are not present in this repository. The current startup path must stop when these are unavailable.
- No test has opened a real SQLCipher database or inspected the database/WAL/journal files for encryption.
- WPF screens have not been launched and exercised manually on a real Windows desktop.
- Database repositories, end-to-end backup creation/restore, abrupt termination, and clean-device restore have not been runtime-accepted.
- The CI run builds/tests the solution but does not publish a distributable EXE or installer.

### Remaining work

1. Resolve SQLCipher deployment responsibly: either obtain the matching official commercial packages/license, or implement and validate a compliant Community Edition build from the official source with all required attributions and dependency notices. Do not use the deprecated third-party e_sqlcipher NuGet bundle as a production shortcut.
2. Add clean-install backup import using the recovery code, with key re-wrapping, staging, integrity verification, and rollback.
3. Link signed consent documents to patient attachments and complete safe attachment preview without plaintext temporary files.
4. Expand finance: session/payment linkage, printable receipts, date-range reports, reconciliation/export, and reauthentication for sensitive exports.
5. Add scheduled automatic backups with retention and recovery alerts.
6. Complete English localization, language switching, theme settings, and accessibility review.
7. Add a Windows installer, app icon, upgrade/uninstall behavior, and user guide.
8. Add Windows UI and database integration tests; test offline mode, idle lock, key lifecycle, crash recovery, and clean-install restore on synthetic data.
9. Complete independent security/privacy/legal review before any real patient records.

## Release status

**Development baseline only. Not approved for real patient data. No distributable EXE/Setup.exe has been produced.** A green build does not establish database encryption, UI correctness, or clinical suitability.
