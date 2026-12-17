# Implementation status

Last updated: 2026-12-17

## Release line

Current merged baseline: 0.5.4 development preview, including PRs #1–#5. PR #5 (`feat/release-hardening-auto-backups-installer`) was merged into `main` on 2026-12-06 as `813b0642ba5d774ae7bbdb0e58e8e6b3566396e2`. The exact source head tested before merge was `b24b78ed5c94f854a846803461cc98aefadd2b70`: Windows CI [run 47368053114](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053114) passed 54/54 tests, and the matching installed WPF UI sandbox [run 47368053110](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053110) passed 14/14 scenarios. The earlier 9/9 result on `2da457abe518214b4b11c93846b94c0f53eea783` was an older, smaller UI journey and was superseded before merge. PR #9 (backup/restore integrity, schema v3 migration, login throttling, patient/session/appointment state safeguards, and rollback fixes) was merged into `main` on 2026-12-16 as `f5fa78af3538baa9aee83418e04fac3ef4898762` after static source review only. No tests/builds/CI were run at the owner's instruction, so the merged changes remain operationally unverified. PR #7 (PDF preview and aggregate CSV export) remains a separate Draft branch and is not yet integrated with the new main baseline. This document is a development status record, not a clinical release approval.

## Current completion branch — not merged

Working branch: `feat/v1-completion-no-actions`, based on the current bilingual localization branch and current `main` baseline. This branch has not been opened as a pull request and has not been merged. `main` remains unchanged.

The branch contains source-level implementation for:

- Arabic (`ar-EG`) and English (`en-US`) selection on login, first-run setup, and the main window, with a local UI-only preference, RTL/LTR flow direction, and culture-aware formatting. Arabic remains the default.
- Four appearance modes: System, Light, Dark, and High Contrast; semantic dynamic brushes across 19 windows; saved appearance preference; OS high-contrast system colors take precedence.
- Accessibility foundations: visible keyboard focus, UI Automation names for buttons and controls, generated names from adjacent labels and data-grid headers, and re-evaluation of generated names after a language change.
- In-memory PDF attachment preview, one page at a time, with source-size/page-count/render-size limits and plaintext buffer clearing.
- Aggregate-only finance CSV export, with Arabic or English headings, invariant dates/numbers, UTF-8 BOM, confirmation, and atomic file replacement. No patient identifiers or clinical content are added to the CSV.
- Clinical summaries, prescriptions, and payment receipts use the selected RTL/LTR print direction.
- A multi-resolution Windows application icon is connected to the executable, all 19 windows, and the Inno Setup installer.
- Inno Setup language choices for English and Arabic, with localized setup labels and shortcut names.

Static source inspection recorded 472 XAML localization references and 619 Arabic/English phrase pairs. These are source counts, not runtime quality measurements. There are 22 test-source files and 63 `[Fact]`/`[Theory]` declarations on this branch, including PDF/CSV and localization-catalog integrity tests. None have been executed.

**Verification hold:** no build, test, PDF runtime check, installer compile, or GitHub Actions workflow has been run for this branch. The updated manual acceptance list contains 38 unchecked scenarios; all six external release gates remain open. Do not use real patient data.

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
- AES-256-GCM encrypted attachment storage/authentication; PNG/JPG in-memory preview after patient ownership, length, and SHA-256 checks. PDF preview is present only on the unverified completion branch; WEBP remains encrypted and is not opened externally.
- Clinical summary assembled for the Windows print dialog; it is not a dedicated PDF generation engine. The working branch changes print direction based on the selected UI language.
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
Verified source commit: `b24b78ed5c94f854a846803461cc98aefadd2b70`  
Windows Actions run: [47368053114](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053114)  
Installed WPF UI sandbox: [47368053110](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053110)

- SQLCipher Community native Windows x64 build: passed.
- XAML, event-handler, source, and schema validation: passed.
- Windows Release build: passed.
- Automated .NET tests: 54 passed, 0 failed, 0 skipped.
- Self-contained Windows x64 publish and required distribution-file checks: passed.
- Per-user Inno Setup installer compilation: passed.
- Automated installer smoke test: install, required-file checks, uninstall, and preservation of a separate synthetic user-data marker all passed.
- Installed WPF UI sandbox: 14/14 passed on a fresh GitHub-hosted Windows 11 VM. Covered install, launch, first-run password/recovery, patient create/search/edit, clinical-history save/reload, session creation, appointment creation, payment/expense entry, invalid-password rejection, successful unlock/persistence, automatic backup, encrypted-data checks, and uninstall while preserving user data.
- Windows preview ZIP, installer, test-results, and UI acceptance JSON artifacts were uploaded. The UI artifact records 9 passed steps and no failure.

- Schema startup guard rejects an unsupported or missing schema marker without rewriting it; three focused test cases cover older/newer schema versions and an existing unmarked database.

PR #5 was subsequently merged into `main`. CI proves only the listed automated checks; it does not replace manual WPF acceptance or security review. The daily backup timer runs only while the application is open; it does not run while the app is closed, Windows is asleep, or the device is off. Maintain a separate/off-device backup.

## PR #9 merged; runtime verification held

PR #9 (`fix/portable-attachment-restore`) was merged into `main` on 2026-12-16 as `f5fa78af3538baa9aee83418e04fac3ef4898762`. Its changes cover portable encrypted-attachment inventory and integrity checks, backup manifest/schema consistency, staged clean-install restore, sequential schema migrations, persisted DPAPI login throttling, patient/session/appointment state constraints, UI write suspension during backup/restore, and rollback cleanup for SQLite sidecar files.

The PR was merged after static source review only. No tests, builds, or CI workflows were run on the final repair head, at the owner's instruction. The code is therefore merged but operationally unverified. The latest documentation-only commit on `main` is `e0e4e74c6f0f7b1eac9b3ca00f246a6aa732adf3` before the UI/test review documents were added.

PR #7 (`feat/v1-product-completion`) remains Draft and open. It contains in-memory PDF preview and aggregate-only finance CSV export with source-only test additions, but has not been rebased onto the PR #9-updated `main` and is not ready to merge. Relative to current main at the time of review, its branch is 53 commits ahead and 135 commits behind.

No tests, builds, or CI were run during this review. Do not start verification until the project owner explicitly authorizes it.

## Not yet accepted / remaining engineering

- PR #7 remains Draft and unmerged. Its PDF/CSV features were selectively ported to `feat/v1-completion-no-actions`; that port is not merged or runtime-verified.
- Advanced finance reconciliation and expanded reporting.
- Arabic/English localization source implementation is prepared on branch `feat/bilingual-localization`; it is not merged or runtime-verified. Theme settings, app-wide accessibility, DPI/resolution acceptance, and polished app icon remain pending. Localization acceptance steps are in [LOCALIZATION_IMPLEMENTATION.md](LOCALIZATION_IMPLEMENTATION.md), and the broader UI requirements are in [UI_UX_QUALITY_REVIEW.md](UI_UX_QUALITY_REVIEW.md).
- A limited installed-app WPF UI journey passed 14 automated scenarios on the merged PR #5 source head. Full manual acceptance across all clinical/administrative screens and a human acceptance run on clinic hardware are still pending.
- Manual installer upgrade/reinstall acceptance on supported Windows environments; digital code signing and full generated dependency-license inventory. CI has passed clean install/uninstall and user-data-preservation smoke tests, but has not tested in-place upgrade on clinic devices.
- Crash/failure-injection tests for writes, backups, and restores; verification of DB/WAL/SHM/journal/temp/backup encryption at rest on a dedicated Windows device.
- Independent security/privacy/legal review and clinic-side clinical/workflow acceptance.

## Not verified

- That every WPF screen, modal, print dialog, and reminder works correctly on a real desktop.
- That DB, WAL, SHM, journal, temp, crash dump, pagefile, or OS-level artifacts never expose sensitive content under every Windows configuration.
- That setup and upgrade work across all supported Windows configurations.
- That the application is compliant with any particular health-data law or suitable for storing real patient records.

## Test and PR scorecard

`main` contains 19 test files and 56 `[Fact]`/`[Theory]` declarations; the current completion branch contains 22 files and 63 declarations. No test/build result is recorded for the post-PR #9 main head or the completion branch. The branch's 38 manual acceptance scenarios and all 6 external release gates remain unchecked. See [TEST_SCORECARD.md](TEST_SCORECARD.md) for the evidence, historical PR #5 results, and PR distribution.

## Release boundary

**Development preview only. Do not use real patient records.** Green CI and UI sandbox prove only the listed automated checks; they do not certify clinical suitability, regulatory compliance, legal compliance, production security, or fitness for use on clinic devices.
