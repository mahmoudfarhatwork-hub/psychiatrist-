# Test plan and traceability — development baseline 0.5.x

## Automated verification

Latest inspected CI run: 2026-12-02, Windows Server 2025, .NET SDK 10.0.404, run ID 46841081308.

| Check | Result | What it proves |
|---|---|---|
| XAML/project XML validation | Passed: 21 files | XML files are well formed |
| XAML event-handler resolution | Passed: 72 references | Referenced handlers exist in source |
| Synthetic SQLite schema validation | Passed: 29 tables, 29 triggers | Schema can be created by the validator's SQLite engine |
| Synthetic relational/invariant checks | Passed | Selected FK, history immutability, version ownership, audit, consent, and finance constraints behave in the validator |
| Windows Release build | Passed: 0 warnings, 0 errors | C# and WPF projects compile against restored dependencies |
| .NET automated tests | Passed: 28, Failed: 0, Skipped: 0 | Current unit/rule tests pass on the CI runner |

Automated tests include password policy, first-run setup, login unlock, recovery-code rotation, DPAPI-backed protected key behavior, pending-key buffer cleanup, encrypted attachment round-trip/tamper detection, finance minor-unit validation, assessment/prescription/custom-field rules, and calendar range logic.

**These results do not prove** SQLCipher native provider/licensing, encrypted DB/WAL/journal behavior, database-repository integration, WPF screen behavior, full backup/restore, installer operation, or clinical suitability.

## Module verification status

| Requirement | Implementation | Current test status |
|---|---|---|
| First-run local setup/login | SecurityBootstrap, SetupWindow, LoginWindow | Unit-tested on Windows CI; full WPF flow not manually run |
| Password verifier and salt | SecurityBootstrap | Unit-tested |
| Windows DPAPI key protection | SecurityBootstrap | Synthetic unit test passed on Windows CI |
| Recovery-code key wrapping/rotation | SecurityBootstrap | Unit-tested; new-device restore not implemented |
| SQLCipher provider/license gate | SqlCipherDatabase, SqlCipherLicenseStore | Not runtime-tested; official native runtime/license absent |
| Patient create/search/update/archive | SqlitePatientRepository, patient views | Build only; repository integration not run |
| Session creation/versioning | SqliteSessionRepository and views | Build only; SQLCipher-backed integration not run |
| Clinical/psychiatric history versions | SqliteClinicalRecordRepository and views | Build only; SQLCipher-backed integration not run |
| Diagnosis/medication/treatment plans | Repositories and ClinicalRecordWindow | Build only; SQLCipher-backed integration not run |
| Consent and withdrawal retention | SqliteConsentRepository | Schema invariant smoke test passed; WPF and attachment linkage not run |
| Assessment templates/results | Assessment rules/repository/workspace | Rule tests and schema validator passed; SQLCipher-backed workflow not run |
| Prescriptions and versions | Prescription rules/repository/window | Rule tests and schema validator passed; print workflow not manually run |
| Custom patient fields | CustomField rules/repository/window | Rule tests and schema validator passed; SQLCipher-backed workflow not run |
| Appointment overlap/calendar | Appointment repository and calendar range | Calendar logic tests and schema checks passed; SQLCipher-backed workflow/UI not run |
| Local reminders | MainWindow scheduler | Not manually exercised |
| Finance entry/summary | SqliteFinanceRepository and FinanceWindow | Amount conversion/validation and schema aggregate checks passed; database/UI workflow not run |
| Encrypted attachments | EncryptedAttachmentStore | AES-GCM round-trip and tamper tests passed; preview workflow pending |
| Clinical summary printing | ClinicalRecordWindow print flow | Build only; Windows printer/PDF output not manually verified |
| Backup creation | BackupService | Build only; SQLCipher runtime needed |
| Same-install restore/rollback | BackupService.RestoreBackupAsync | Build only; destructive restore acceptance test pending |
| Clean-install recovery/import | Not implemented | Blocked |
| Idle lock | MainWindow/App | Build only; manual 10-minute lifecycle test pending |
| English localization/themes | Desktop resources/views | Incomplete |
| Scheduled backup | Not implemented | Pending |
| Installer and upgrade | Not implemented | Pending |

## Required manual Windows acceptance tests

Run only with synthetic patient data on a dedicated test profile/device:

1. Clean install and first-run setup; confirm recovery material can be saved and re-confirmed.
2. Wrong-password rejection, correct login, lock/unlock, and DPAPI behavior across app restarts.
3. Confirm startup fails safely if SQLCipher runtime/license is missing or invalid; confirm no plaintext database is created.
4. With the approved SQLCipher runtime installed, create a database and verify the database file, WAL, SHM, journal, temporary files, and backups do not expose plaintext.
5. Create/edit/archive patients; confirm stable IDs and audit history.
6. Create multiple clinical-history and session-note versions; verify old versions remain unchanged and readable.
7. Create diagnoses, medication history, and treatment goals; verify discontinuation/progress retains history.
8. Create assessment templates/results and prescriptions; verify version ownership and historical display.
9. Create and withdraw a consent; verify withdrawal does not delete original consent evidence.
10. Add an attachment; confirm encrypted-at-rest storage, tamper rejection, preview cleanup, and no plaintext temp file.
11. Test appointment overlap, day/week/month calendar boundaries, and reminder behavior when locked or dialogs are open.
12. Record payments/expenses; confirm EGP totals, unique receipt identifiers, and precision validation.
13. Create and verify a backup; tamper with archive paths/manifest/hash and confirm rejection.
14. Restore a same-install backup, verify records and attachments, and confirm rollback remains possible after simulated failure.
15. Complete clean-device restore with recovery code once implemented.
16. Simulate process termination during a write/restore and verify database integrity/recovery.
17. Verify idle lock after ten minutes and ensure dialogs/visible patient data are closed/cleared.
18. Disconnect all network interfaces and rerun core workflows.
19. Build and install via the final installer; test upgrade, uninstall, retained backups, and reinstall.
20. Have a separate reviewer inspect security, privacy, local file permissions, backup handling, and patient-data retention.

No real patient data should be used until every release gate is completed and approved.
