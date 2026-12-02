# Test plan and traceability — version 0.5.0

| Requirement | Implementation | Test status |
|---|---|---|
| First-run local setup | `SecurityBootstrap`, `SetupWindow` | Not executed in this environment; Windows-only |
| Password verifier and salt | `SecurityBootstrap` | Unit tests added; not run |
| Local DPAPI key protection | `SecurityBootstrap` | Not run; Windows account required |
| Recovery-code key wrapping | `SecurityBootstrap` | Not run; Windows test required |
| Encrypted database provider check | `SqlCipherDatabase` | Not run; official native SQLCipher missing |
| Patient create/search/update/archive | `SqlitePatientRepository` | Not run; requires SQLCipher native runtime |
| Session creation and versioning | `SqliteSessionRepository` | Not run; requires SQLCipher native runtime |
| Session revision and historical version viewer via UI | `SqliteSessionRepository`, `SessionEditorWindow`, `SessionHistoryWindow` | Source added; not run; Windows UI test required |
| Medical/psychiatric history versions and viewer | `SqliteClinicalRecordRepository`, `ClinicalRecordWindow`, `ClinicalHistoryVersionsWindow` | Source added; not run; requires SQLCipher native runtime |
| Consent record and withdrawal evidence | `SqliteConsentRepository`, `ClinicalRecordWindow` | Source added; synthetic SQLite state transition passed; C# and WPF test not run |
| Diagnosis and medication entry | `SqliteClinicalRecordRepository`, `ClinicalRecordWindow` | Not run; requires SQLCipher native runtime |
| Treatment plans and goals | `SqliteTreatmentPlanRepository`, `ClinicalRecordWindow` | Source added; not run; requires SQLCipher native runtime and Windows UI |
| Finance payment/expense entry and monthly summary | `SqliteFinanceRepository`, `FinanceWindow` | Source added; Python SQLite smoke test for payment/expense aggregates passed; C# and WPF tests not run |
| Appointment overlap prevention | `SqliteAppointmentRepository` | Not run; requires SQLCipher native runtime |
| Attachment encryption/authentication | `EncryptedAttachmentStore` | Unit tests added; not run |
| Backup archive creation and hashes | `BackupService` | Not run; requires SQLCipher native runtime |
| Same-install backup restore with rollback | `BackupService.RestoreBackupAsync` | Source added; not run, requires SQLCipher and Windows |
| Backup restore to clean install using recovery code | Not implemented | Blocked |
| Full RTL/LTR localization | Desktop views | Partial: Arabic RTL only |
| Idle lock across modal dialogs | `MainWindow`, `App` | Source added; not run, requires Windows UI lifecycle test |
| PDF clinical reports | Not implemented | Blocked |
| Treatment and assessment templates | Schema only | Blocked |
| Source/XML/schema validator | `scripts/validate_source.py` | Passed: 17 XML files, 52 event handlers, 27 tables, 6 triggers and synthetic constraints |
| Windows x64 publish and installer | `scripts/Build.ps1` | Not run; no .NET SDK in authoring environment |

## Manual Windows acceptance sequence

1. Install from a clean Windows account with no network connection.
2. Run first-time setup with a synthetic test password; save the recovery code offline.
3. Confirm wrong password is rejected and correct password unlocks the database.
4. Confirm startup fails if SQLCipher native library is absent or replaced by standard SQLite.
5. Create a synthetic patient, edit it, archive it, and verify the file ID remains stable.
6. Save two clinical-history versions and verify the older version remains queryable.
7. Add a diagnosis and medication record; discontinue medication and verify history remains.
8. Create a treatment plan and goal, update progress, and verify the review note remains attached to the goal.
9. Create a session, revise it, and verify each note version is retained.
10. Book overlapping appointments and verify the second booking is rejected.
11. Create attachments using synthetic documents; inspect disk output and verify decryption/tamper rejection.
12. Create a backup, inspect database and attachment payloads, and verify hashes.
13. Restore a same-install backup; verify all records and attachments and verify pre-restore backup exists.
14. Test clean-install recovery/import with the recovery code after that workflow is implemented.
15. Simulate process termination during writes and verify database integrity and recovery behavior.
16. Leave the dashboard idle for 10 minutes and verify the application locks and requires the doctor password again.
17. Record a synthetic consent and withdraw it; verify the record remains with withdrawal evidence.
18. Record synthetic payment and expense entries; verify monthly EGP totals, receipt uniqueness, and that fractional values beyond two decimal places are rejected.
19. Disconnect all network interfaces and rerun the complete workflow.
