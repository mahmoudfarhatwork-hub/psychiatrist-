# Psychiatric Clinic Management System

A local-first Windows desktop application built with WPF and .NET 10 for one psychiatrist on one Windows user profile. It does not require a cloud account or server.

**Current status: development preview only. Not approved for real patient records or clinical use.**

## Modules on main

- Patient files and versioned medical/psychiatric history.
- Sessions and immutable note history, diagnoses, medication history and treatment plans.
- Clinician-entered assessments and prescriptions; no automated diagnosis or drug/dose recommendation.
- Appointments, overlap prevention, calendar views and local reminders.
- Versioned custom patient fields.
- EGP payments and expenses, session-linked payments, date-range totals and printable receipts.
- AES-256-GCM encrypted attachments; in-memory PNG/JPG preview. PDF preview and aggregate CSV export are in PR #7 and are not merged.
- SQLCipher encrypted local database, Windows DPAPI key protection, password login, recovery code and idle lock.
- Encrypted backup, verification, same-install restore/rollback and clean-profile recovery.
- Per-user Windows installer and daily encrypted backup while the app is running.

## Repository status

PR #5 was merged into `main` on 6 December 2026:
- Merge commit: `813b0642ba5d774ae7bbdb0e58e8e6b3566396e2`
- [PR #5](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/pull/5)

The exact PR #5 head merged into main was `b24b78ed5c94f854a846803461cc98aefadd2b70`. Its Windows CI passed **54/54 .NET tests** (run [47368053114](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053114)), and the matching WPF UI sandbox passed **14/14 scenarios** (run [47368053110](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053110)) on a temporary Windows VM with synthetic data. An earlier sandbox run on commit `2da457a` covered 9 scenarios; it was superseded by the 14-scenario run before merge. SQLCipher native build, Release build, Windows x64 publish, installer build, installation, uninstallation and user-data preservation checks also passed.

The first post-merge CI job on `main` failed before any job step ran because GitHub did not assign a Windows runner (`runner_id=0`). This is not a compiler/test failure record. Main CI still needs a successful post-merge run.

PR #7 adds an aggregate-only finance CSV summary and an in-memory, page-by-page PDF preview. It remains a draft; Windows jobs failed before any step ran because no Windows runner was assigned. These changes have not been build-verified.

PR #9 (backup/restore integrity, schema migration, authentication throttling, patient/session/appointment state rules, and rollback fixes) was merged into `main` on 2026-12-16 as `f5fa78af3538baa9aee83418e04fac3ef4898762`. It was integrated after static source review only, without tests/builds/CI at the owner's instruction. Treat these changes as unverified development-preview code.

## Additional implementation on the current work branch (not merged)

The branch `feat/v1-completion-no-actions` carries additional source changes on top of the current main baseline:

- Arabic and English language selection, right-to-left/left-to-right layouts, and saved UI language preference.
- System, Light, Dark, and High Contrast appearance modes.
- Accessibility foundations for keyboard focus and UI Automation names.
- In-memory PDF attachment preview and aggregate-only CSV finance export with localized headings.
- Clinical summaries, prescriptions, and receipts print using the selected language direction.
- A multi-resolution application icon used by the executable, all windows, and installer.
- Arabic and English Inno Setup wizard labels and shortcuts.

Static inspection recorded 19 windows, 472 XAML localization references, and 619 Arabic/English phrase pairs. The branch has 21 test-source files and 60 test declarations, but **no tests, builds, PDF runtime checks, or installer compilation have been run**. No GitHub Actions workflow has been started and no pull request has been opened. The source changes are not merged into `main`.

See [working-branch implementation status](docs/IMPLEMENTATION_STATUS.md), [manual acceptance checklist](docs/MANUAL_ACCEPTANCE_CHECKLIST_AR.md), and [test scorecard](docs/TEST_SCORECARD.md).

## Remaining V1 gates

- Windows build and runtime verification of PDF preview and aggregate CSV export from the current work branch.
- Runtime and visual acceptance of Arabic/English localization, themes, accessibility, localized printing, and the Arabic/English installer on `feat/v1-completion-no-actions`.
- Full accessibility and DPI acceptance, installer upgrade/reinstall verification, and code signing.
- Detailed finance reconciliation and export.
- Full manual acceptance on the clinic's Windows hardware and printers.
- Crash/failure-injection tests for writes, backup and restore.
- Complete dependency/license inventory and trusted installer code signing.
- Independent security, privacy/legal and psychiatrist workflow approval.

See [implementation and release status](docs/IMPLEMENTATION_STATUS.md), [test plan](docs/TEST_PLAN.md), [repair tracker](docs/REPAIR_TRACKER.md), [UI/localization/theme/accessibility review](docs/UI_UX_QUALITY_REVIEW.md), and [test/PR scorecard](docs/TEST_SCORECARD.md).

**Do not enter real patient information in this development preview.** The app records information entered by the clinician; it does not provide automated diagnoses or treatment recommendations.
