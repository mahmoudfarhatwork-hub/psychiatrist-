# Implementation and release status — Psychiatric Clinic

**Updated:** 12 December 2026  
**Repository:** `mahmoudfarhatwork-hub/psychiatrist-`  
**Current main:** `813b0642ba5d774ae7bbdb0e58e8e6b3566396e2`  
**Current baseline:** `0.5.4-preview`  
**Release decision:** Development preview only. Do not use real patient information.

## 1. Main branch and merged work

PR #5, `feat: add Windows installer and encrypted daily backups`, was squash-merged on 6 December 2026. Merge commit: `813b0642ba5d774ae7bbdb0e58e8e6b3566396e2`.

The merged source includes:
- Windows x64 self-contained publish and per-user Inno Setup installer.
- SQLCipher Community Edition v4.21.0 built from pinned official source; fail-closed runtime/provider checks and no plaintext SQLite fallback.
- Fail-closed schema-version validation.
- Daily encrypted backups with 30-day retention while the application is running.
- Installer install/uninstall checks that preserve the separate user-data directory.
- Same-install backup restore with pre-restore safety copy and rollback; clean-profile recovery using the recovery code.
- Local single-doctor/single-Windows-profile operation; no cloud or multi-user server.

## 2. Verified evidence

The exact PR head that was merged was `b24b78ed5c94f854a846803461cc98aefadd2b70`. Its Windows CI completed successfully before merge:
- **54/54 .NET automated tests passed**, 0 failed, 0 skipped.
- SQLCipher native Windows build, XAML/source/schema validation and Release build passed.
- Self-contained Windows x64 publish and required runtime/license-file checks passed.
- Inno Setup compilation and install/uninstall smoke test passed.
- Preview ZIP and installer artifacts were uploaded.

Matching-head runs:
- [Windows build and tests — 47368053114](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053114)
- [Installed WPF UI sandbox — 47368053110](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053110)

The sandbox report records **14/14 passed** on an ephemeral Windows 11 VM with synthetic data only. Covered: per-user install, app launch, first-run password/recovery setup, patient create/search/edit, clinical-history save/reload, session create, appointment create, finance payment and expense, wrong-password rejection, successful unlock and persistence, automatic backup creation, encrypted database/plaintext check, and uninstall while preserving user data.

## 3. Post-merge CI status

The first push workflow on main (run [47617249968](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47617249968)) failed before any job steps started. GitHub's job record showed no runner assigned (`runner_id=0`), no executed steps, and the job ended within seconds. A rerun had the same no-runner/no-steps result. The job log endpoint returned 404, so there is no compiler or test failure output to diagnose.

This is currently an **Actions runner allocation/infrastructure blocker**, not evidence of a source-code compile failure. It also means the post-merge main build is not yet re-verified. The matching PR-head CI above did pass. Re-run main CI when GitHub can allocate a Windows runner.

## 4. Windows preview package

The uploaded preview artifact was built from the matching PR head before the squash merge; its source tree is the code now on main. It is versioned `0.5.4-preview`, not V1.

It contains:
- `PsychiatricClinic.exe`
- SQLCipher/OpenSSL native dependencies and required notices
- `PsychiatricClinic-Setup.exe`
- `SHA256SUMS.txt`
- Complete self-contained Windows x64 publish folder

The extracted Setup executable SHA-256 is:

`b5b15ba3d54813294ccc184487d4fbf70fce7b6b258e51ba39c6dcb47bbc7459`

The installer is unsigned and may trigger a Windows SmartScreen unknown-publisher warning. Do not distribute it as a production release.

## 5. Product capabilities in main

- Patient files, stable file identifiers, archive state, medical/psychiatric history versions.
- Session notes with immutable prior versions.
- Doctor-entered diagnoses, medication history and treatment plans.
- Appointments, overlap prevention, calendar views and local reminders.
- Versioned assessments with clinician-entered answers; no automated scoring or diagnosis.
- Versioned prescriptions; no drug recommendation or dose calculator.
- Versioned custom patient fields.
- EGP payments/expenses, session-linked payments, date-range totals and printable receipts.
- Encrypted attachments; PNG/JPG preview is in memory. PDF/WEBP attachments remain encrypted but have no in-app preview in main.
- Consent records with withdrawal history and same-patient PDF/PNG/JPG evidence link.
- Encrypted SQLCipher database, DPAPI-protected key, recovery code, idle lock and single-instance guard.
- Encrypted backup, verification, same-install restore/rollback and clean-profile recovery.
- Per-user Windows installer and daily encrypted backup while the app is open.

## 6. Current V1 product-completion PR

Branch: `feat/v1-product-completion`  
PR: [#7 — in-memory PDF preview and finance CSV export](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/pull/7)  
Last CI-attempted source head: `d989921372ec4a2789abf991bb3d2a57fda0d404`

This branch includes:
- An aggregate-only CSV finance summary export for a selected date range. The export contains date range, EGP totals and transaction counts; it excludes patient names, identifiers, receipt numbers, session IDs, notes and clinical information.
- A Windows-native in-memory PDF preview for encrypted patient attachments. Pages are rendered one at a time to bounded in-memory images. The code applies limits to PDF size, page count, rendered image dimensions and output size; password-protected PDFs are refused; no plaintext temporary file is intentionally written.

**Neither feature is yet build-verified or runtime-accepted.** The last attempted Windows build/tests run [47619470936](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47619470936) and WPF sandbox run [47619470927](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47619470927) were triggered for the earlier source head `d989921372ec4a2789abf991bb3d2a57fda0d404`; both stopped before any step executed. Their job records show `runner_id=0`, empty runner names and `steps=[]`; no compiler or test logs were produced. The later PR #7 head and the version/documentation updates in this branch have no test/build/CI evidence; subsequent commits use `[skip ci]` to preserve the owner's verification hold. The exact cause of the historical runner-assignment problem is unconfirmed. PR #7 remains Draft and must not be merged until its final head passes Windows CI and WPF acceptance.

No test source files, test cases, assertions, fixtures or expected values were changed. The only change under `tests/` is a one-line `TargetFramework` metadata alignment in `tests/Clinic.Tests/Clinic.Tests.csproj` to match the app's `net10.0-windows10.0.19041.0` WinRT target. No files under `.github/workflows/` were changed.

## 7. Remaining engineering and release gates

### Engineering still open
1. Build-verify and runtime-test the PDF preview and aggregate finance CSV export.
2. Complete English localization and an in-app language switch.
3. Theme settings, accessibility review and a polished app icon.
4. Detailed finance reconciliation and export beyond aggregate CSV totals.
5. Full manual acceptance of all clinical, administrative, reminder, print and finance screens.
6. Installer upgrade/reinstall validation across supported Windows versions.
7. Failure-injection tests for interrupted writes, backup and restore.
8. Full generated managed/native dependency and license inventory.
9. Trusted code signing and an update/distribution policy.

### Human approvals required
1. Independent security review of key handling, encrypted files, backups, Windows ACLs, memory, crash dumps and OS artifacts.
2. Privacy/legal review for the intended jurisdiction and actual clinic deployment.
3. Psychiatrist approval of clinical workflows, labels, forms, prescriptions and printed outputs.
4. Manual acceptance on the clinic's own Windows devices and printers.
5. Written decision on the single-doctor/single-device product scope.

## 8. Release boundary

The current package is a **technical development preview**, not a commercial or clinical V1. A green CI run or sandbox scenario does not certify clinical safety, legal compliance, or security against every Windows configuration. Do not use real patient data until the independent reviews and clinic-side acceptance are complete.
