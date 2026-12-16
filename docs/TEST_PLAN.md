# Test plan and evidence — Psychiatric Clinic 0.5.4-preview

**Updated:** 12 December 2026  
**Release boundary:** Development preview only. Synthetic data only; no real patient information.

## Matching-head CI evidence before PR #5 merge

PR #5 head b24b78ed5c94f854a846803461cc98aefadd2b70 was tested successfully before merge:

- [Windows build and tests — run 47368053114](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053114): **54/54 .NET tests passed**, 0 failed, 0 skipped.
- SQLCipher Community native build, XAML/source/schema validation, Windows Release build, self-contained win-x64 publish, Inno Setup compilation, install/uninstall smoke test, required-file checks and artifact upload passed.
- [Installed WPF UI sandbox — run 47368053110](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053110): **14/14 scenarios passed** on an ephemeral GitHub-hosted Windows 11 VM using synthetic data only.

PR #5 was merged on 6 December 2026 as main commit 813b0642ba5d774ae7bbdb0e58e8e6b3566396e2.

## Post-merge main workflow status

Main workflow run [47617249968](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47617249968) did not reach any build or test step. GitHub's job record showed runner_id=0, no runner name and an empty step list. It ended within seconds; the workflow rerun reproduced the same no-runner/no-step result. Its logs endpoint returned 404.

This is recorded as a **Windows Runner allocation/infrastructure blocker**. It is not a .NET compile or test failure. Consequently, the main merge commit has not yet received a successful post-merge CI run, even though the exact source head passed the matching PR CI before merge. Retry main CI when GitHub assigns a runner.

## PR #7 — new PDF/CSV features, not yet verified

PR #7's last CI-attempted source head `d989921372ec4a2789abf991bb3d2a57fda0d404` introduced the native in-memory PDF preview and aggregate-only finance CSV export. The PR remains Draft. The test project TargetFramework metadata is aligned to `net10.0-windows10.0.19041.0`; this repair also pins the Windows CI SDK to `10.0.404` to match `global.json` and derives the installer version from `Directory.Build.props`.

Last Actions attempts for the earlier source head `d989921372ec4a2789abf991bb3d2a57fda0d404`:
- [Windows build and tests — 47619470936](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47619470936)
- [Installed WPF UI sandbox — 47619470927](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47619470927)

Both jobs stopped before executing steps. Their job records show `runner_id=0`, empty runner names and empty step arrays; no compiler or test log was produced. This is not a source-code failure result. The branch has since received additional feature, version-metadata and documentation commits using `[skip ci]`; those later commits have no workflow evidence. The current PR head must receive a complete Windows build/test and WPF acceptance run before merge.

## What the 54 automated tests cover

The suite includes tests for:
- Password policy, first-run setup/login/recovery, DPAPI-protected key behavior, recovery-code rotation and key-buffer cleanup.
- SQLCipher Community runtime initialization, encrypted database file behavior, wrong-key rejection and missing-runtime fail-closed behavior.
- Clean-profile recovery using the recovery code with synthetic data.
- AES-GCM attachment round-trip, tamper detection, metadata integrity and same-patient consent evidence retention.
- Finance amount/minor-unit validation and SQLCipher-backed payment/session ownership, cross-patient rejection, receipt identity and date windows.
- Assessment, prescription, custom-field rules and appointment calendar range logic.
- Synthetic schema/relational invariants and XAML handler-reference validation.
- Automatic daily backup verification/retention and schema-version rejection cases.

Passing unit/integration tests do not prove every WPF route, clinic hardware compatibility, clinical suitability, legal compliance or full Windows at-rest security.

## Installed WPF sandbox — 14 passed on PR #5 head

The uploaded JSON report from run 47368053110 has status=passed, failure=null, and 14 passed steps:
1. Install per-user Windows x64 package.
2. Launch installed WPF application.
3. First-run password and recovery confirmation.
4. Create a synthetic patient through the UI.
5. Search and edit the synthetic patient.
6. Save and reload versioned clinical history.
7. Create a synthetic session.
8. Create a future appointment.
9. Record a synthetic payment and expense.
10. Reject an invalid login password.
11. Unlock and confirm synthetic data persistence.
12. Observe creation of a non-empty automatic daily backup.
13. Check encrypted local data after app shutdown (database header is not plaintext SQLite; synthetic patient name/password not found in plaintext DB).
14. Uninstall without deleting user data.

The sandbox VM is disposable and is not a clinic device. Its checks are limited to the scenarios above.

## Branch-only features not yet verified

Branch `feat/v1-product-completion` and PR #7 contain:
- Aggregate-only finance CSV export for the selected period; no patient names, receipt IDs, session IDs, payment notes or clinical fields.
- Native Windows PDF preview of encrypted attachments, rendered page-by-page from memory with file/page/output limits and no plaintext disk temp files.

These changes have not completed build/CI or manual runtime acceptance. They are not part of main or the downloadable preview package.

The current branch now includes version/build-configuration updates in `.github/workflows/` and `Directory.Build.props`; no test, build or CI was executed for those updates.

## Module evidence and remaining manual checks

| Area | Automated evidence | Still required |
|---|---|---|
| SQLCipher startup | Native build and runtime/wrong-key checks passed | Dedicated desktop check of DB, WAL, SHM, journal and temp files |
| Patient/clinical UI | 14-step sandbox covers create/search/edit and one history save/reload | Full manual review of archive and every clinical field |
| Sessions | Sandbox creates a session; versioning rules/integration tests exist | Full note revise/history workflow on a real desktop |
| Consent/evidence | SQLCipher integration and schema constraints | Manual add/withdraw and signed-document linkage |
| Assessments/prescriptions | Rule tests and schema checks | Full UI/history/printing acceptance |
| Appointments | Logic tests; sandbox creates a future appointment | Manual conflict and reminder behavior |
| Finance | SQLCipher-backed tests; sandbox records payment/expense | Period filters, receipt printing and real printer |
| Attachments | AES-GCM/tamper tests; PNG/JPG in-memory preview | PDF preview build/runtime/large-file/password/cleanup acceptance |
| Backup/restore | Backup verification and clean-profile recovery paths tested | Failure injection at all restore phases; hardware acceptance |
| Daily backup | Creation/verification/retention tests; sandbox observes non-empty archive | Multi-day/time-zone/failure acceptance; timer runs only while app is open |
| Installer | Compile/install/uninstall smoke tests and user-data preservation | In-place upgrade/reinstall on supported Windows versions; code signing |
| English/theme/accessibility | Arabic RTL is primary | Complete English, switcher, theme and accessibility audit |
| Finance CSV | Aggregate-only export UI on PR #7 | Build and manual CSV contents/encoding/save-path acceptance |

## Required manual Windows acceptance — synthetic data only

1. Clean install on supported Windows x64 and first-run setup/password/recovery confirmation.
2. Wrong-password rejection, unlock, manual lock and 10-minute idle lock across modal windows.
3. Confirm missing/bad SQLCipher causes safe startup failure and no plaintext SQLite DB is created.
4. Inspect DB/WAL/SHM/journal/temp/backup files after normal shutdown, crash/forced termination and reboot.
5. Create/search/edit/archive synthetic patient records; verify stable file number and audit history.
6. Create/revise clinical history, session notes, plans, assessments and prescriptions; verify old versions remain immutable.
7. Add/withdraw consent and link PDF/image evidence for the same patient.
8. Add PDF/PNG/JPG/WEBP attachments; confirm only supported formats preview, no plaintext temp files remain, and memory is released after closing.
9. Test appointment overlap, day/week/month boundaries and reminders during dialogs/lock.
10. Record payments/expenses; test inclusive date filters and print receipts to a real device and Microsoft Print to PDF.
11. Tamper with backup archive paths, manifest and hashes; confirm rejection.
12. Restore same-install backup, verify database/attachments, inject failures at replacement stages and confirm rollback.
13. Restore to clean Windows profile/device with recovery code; confirm key rewrapping and recovery-code rotation.
14. Test successive daily backups, retention boundary, invalid backup replacement and retry behavior. Note: scheduler runs only while app is open.
15. Upgrade over previous version, uninstall and reinstall; confirm the user-data folder under %LOCALAPPDATA%\PsychiatricClinic is retained.
16. Disconnect the network and repeat core workflows.
17. Review file ACLs, BitLocker/device protection, clipboard, notifications, crash dumps and backups.
18. Complete independent security/privacy/legal review and clinic workflow acceptance.

The Arabic checklist in docs/MANUAL_ACCEPTANCE_CHECKLIST_AR.md contains 31 manual scenarios and six release gates. Each case must record Pass/Fail/Blocked and evidence without personal health information.

**No real patient information should be used until all release gates are completed and approved.**


## Owner authorization for verification — 2026-12-16

The project owner has authorized the verification phase for this PR and the separate PR #9. Windows restore/build/test CI, installed WPF UI sandbox checks, and PDF/CSV validation may run using synthetic data only. This authorization is not approval for real patient records, clinical use, or production release. Do not merge until the exact current PR head passes the required automated checks and remaining review findings are resolved.
