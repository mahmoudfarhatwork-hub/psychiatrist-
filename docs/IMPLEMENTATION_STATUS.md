# Implementation status

Last updated: 2026-12-11

## Release line

Current merged baseline: 0.5.4 development preview, including PRs #1–#5. PR #5 (`feat/release-hardening-auto-backups-installer`) is merged into `main` (2026-12-06). Its verified branch head was `2da457abe518214b4b11c93846b94c0f53eea783`; Windows CI [run 47356758829](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47356758829) passed 54/54 tests, and installed WPF UI sandbox [run 47356758787](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47356758787) passed 9/9 scenarios before merge. PR #7 (PDF preview and CSV finance export) remains a separate draft change and is not part of this baseline. PR #9 is the current repair branch proposal; its changes have not been tested or merged. This document is a development status record, not a clinical release approval.

## Implemented in merged source

- .NET 10 WPF solution with Domain, Application, Infrastructure, Desktop, and Tests projects.
- Arabic RTL setup/login/recovery, dashboard, patients, clinical records, session history, appointments, finance, assessments, prescriptions, custom fields, calendar, and backup/recovery windows.
- Local single-doctor/single-Windows-profile mode. No cloud sync, multi-user server, remote authentication, telemetry, or online analytics.
- PBKDF2-HMAC-SHA256 password verifier; random 256-bit DB key protected with Windows DPAPI CurrentUser; AES-256-GCM recovery envelope.
- Pinned SQLCipher Community Edition v4.21.0 built from official upstream source in Windows CI; dynamic Cdecl provider; startup requires a non-empty `PRAGMA cipher_version`; no plaintext SQLite fallback.
- Patient create/search/update/archive with stable GUID-backed file numbers.
- Versioned medical/psychiatric clinical history and immutable versioned session notes.
- Doctor-entered diagnoses, medication history/discontinuation, and treatment plans/goals/progress notes.
- Consent records with form/version metadata, withdrawal history, and append-only link to a same-patient PDF/PNG/JPG evidence attachment.
- Appointment creation, listing/status, overlap prevention, day/week/month calendar, and local reminders.
- EGP finance entry, expenses, receipt identifiers, session-linked payments, inclusive local date-range listing/summary, and selected receipt print dialog.
- Versioned assessment templates/results, clinician-entered answers and optional manually entered overall score. No automatic diagnosis/scoring.
- Versioned prescriptions and line items with doctor-entered medicine/dose/route/frequency/duration/instructions. No medication recommendations or dose calculator.
- Versioned custom patient fields (text, number, date, boolean) with validation.
- AES-256-GCM encrypted attachment storage/authentication; PNG/JPG in-memory preview after patient ownership, length, and SHA-256 checks. No PDF/WEBP in-app preview.
- Clinical summary assembled for the Windows print dialog; it is not a dedicated PDF generation engine.
- Encrypted backup package with SQLCipher database snapshot, encrypted attachments, recovery envelope, path/size/manifest/hash checks, same-install restore with pre-restore backup and rollback.
- Clean-profile/device backup restore using recovery code, new DPAPI key wrapping, new password, recovery-code rotation, and refusal to overwrite an existing configured profile.
- 10-minute idle lock, explicit lock action, single-instance mutex, append-only audit records, and database triggers protecting selected historical records.
- Offline source/XAML/schema validator.

## Verification completed on merged PR #4

Windows Actions run: [47067699657](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47067699657), commit `b7af165e303dbe816a4aa953a7b82030584591e1` before merge.

- SQLCipher Community native Windows x64 build: passed.
- XAML / project XML / source / schema validation: passed.
- Windows Release build: 0 warnings, 0 errors.
- Automated .NET tests: 35 passed, 0 failed, 0 skipped.
- Self-contained Windows x64 publish: passed.
- Required distribution-file checks and ZIP packaging: passed.
- Windows preview artifact uploaded.

Earlier PR-specific tests also exercised native SQLCipher encrypted-file header / wrong-key / missing-runtime behavior, clean-install recovery, encrypted attachment integrity, and same-patient consent evidence. PR #4 adds SQLCipher-backed finance/session integration assertions.

## Release-hardening PR #5 — Windows CI and UI Sandbox passed; merged

Branch: `feat/release-hardening-auto-backups-installer`  
Verified commit: `2da457abe518214b4b11c93846b94c0f53eea783`  
Windows Actions run: [47356758829](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47356758829)  
Installed WPF UI sandbox: [47356758787](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47356758787)

- SQLCipher Community native Windows x64 build: passed.
- XAML, event-handler, source, and schema validation: passed.
- Windows Release build: passed.
- Automated .NET tests: 54 passed, 0 failed, 0 skipped.
- Self-contained Windows x64 publish and required distribution-file checks: passed.
- Per-user Inno Setup installer compilation: passed.
- Automated installer smoke test: install, required-file checks, uninstall, and preservation of a separate synthetic user-data marker all passed.
- Installed WPF UI sandbox: 9/9 passed on a fresh GitHub-hosted Windows 11 VM. Covered install, app launch, first-run password and recovery confirmation, synthetic patient creation, wrong-password rejection, successful unlock and data persistence, automatic backup creation, encrypted DB/plaintext checks, and uninstall while preserving user data.
- Windows preview ZIP, installer, test-results, and UI acceptance JSON artifacts were uploaded. The UI artifact records 9 passed steps and no failure.
- Installed WPF UI sandbox: 9/9 passed (per-user install, first run, password/recovery confirmation, synthetic patient creation, wrong-password rejection, unlock/persistence, daily backup, encrypted DB/plaintext check, uninstall/data preservation).
- Schema startup guard rejects an unsupported or missing schema marker without rewriting it; three focused test cases cover older/newer schema versions and an existing unmarked database.

PR #5 was subsequently merged into `main`. CI proves only the listed automated checks; it does not replace manual WPF acceptance or security review. The daily backup timer runs only while the application is open; it does not run while the app is closed, Windows is asleep, or the device is off. Maintain a separate/off-device backup.

## Current repair work (not yet tested)

The repair branch fix/portable-attachment-restore / PR #9 currently contains: attachment-path portability on clean-install restore; archived-patient demographic and session guards; session completion/cancellation actions; appointment overlap-range correction; DPAPI-persisted login throttling; UI write pause during backup/restore; recovery-code validation during backup verification; sequential schema migration handling (v1 → v2); audit version correction; and SQLite WAL/SHM/journal cleanup during failed restore rollback. Source-only tests cover portable attachments, archived records, session lifecycle, appointment overlap, schema migration, recovery-code verification, login-throttle persistence, and failed restore rollback. A security review documents the current single-user authorization and audit limitations.

PR #7 / feat/v1-product-completion contains the in-memory PDF preview and aggregate-only finance CSV export. CSV generation has been extracted into a deterministic helper, with source-only tests for culture-independent formatting and date validation. PDF input validation has source-only tests for invalid payloads and plaintext-buffer clearing.

Neither branch has been tested or built at its current head. Do not start tests or CI until the project owner explicitly authorizes verification.

## Not yet accepted / remaining engineering

- PR #7 contains a safe in-memory PDF preview and aggregate-only finance CSV export, but both remain unmerged and unverified.
- Advanced finance reconciliation and expanded reporting.
- Complete English localization, language switching, theme settings, accessibility review, and polished app icon.
- A limited installed-app WPF UI journey now runs in GitHub Actions (9 scenarios). Full manual acceptance across all clinical/administrative screens and a human acceptance run on clinic hardware are still pending.
- Manual installer upgrade/reinstall acceptance on supported Windows environments; digital code signing and full generated dependency-license inventory. CI has passed clean install/uninstall and user-data-preservation smoke tests, but has not tested in-place upgrade on clinic devices.
- Crash/failure-injection tests for writes, backups, and restores; verification of DB/WAL/SHM/journal/temp/backup encryption at rest on a dedicated Windows device.
- Independent security/privacy/legal review and clinic-side clinical/workflow acceptance.

## Not verified

- That every WPF screen, modal, print dialog, and reminder works correctly on a real desktop.
- That DB, WAL, SHM, journal, temp, crash dump, pagefile, or OS-level artifacts never expose sensitive content under every Windows configuration.
- That setup and upgrade work across all supported Windows configurations.
- That the application is compliant with any particular health-data law or suitable for storing real patient records.

## Release boundary

**Development preview only. Do not use real patient records.** Green CI and UI sandbox prove only the listed automated checks; they do not certify clinical suitability, regulatory compliance, legal compliance, production security, or fitness for use on clinic devices.
