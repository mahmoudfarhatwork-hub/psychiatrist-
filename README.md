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
- AES-256-GCM encrypted attachments; in-memory PNG/JPG preview. The stronger PDF-preview and aggregate-finance-CSV candidate is tracked in PR #11 and is not yet merged or validated on the canonical Windows workflow.
- SQLCipher encrypted local database, Windows DPAPI key protection, password login, recovery code and idle lock.
- Encrypted backup, verification, same-install restore/rollback and clean-profile recovery.
- Per-user Windows installer and daily encrypted backup while the app is running.

## Repository status

PR #5 was merged into `main` on 6 December 2026:
- Merge commit: `813b0642ba5d774ae7bbdb0e58e8e6b3566396e2`
- [PR #5](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/pull/5)

The exact PR #5 head merged into main was `b24b78ed5c94f854a846803461cc98aefadd2b70`. Its Windows CI passed **54/54 .NET tests** (run [47368053114](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053114)), and the matching WPF UI sandbox passed **14/14 scenarios** (run [47368053110](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053110)) on a temporary Windows VM with synthetic data. An earlier sandbox run on commit `2da457a` covered 9 scenarios; it was superseded by the 14-scenario run before merge. SQLCipher native build, Release build, Windows x64 publish, installer build, installation, uninstallation and user-data preservation checks also passed.

The first post-merge CI job on `main` failed before any job step ran because GitHub did not assign a Windows runner (`runner_id=0`). This is not a compiler/test failure record. Main CI still needs a successful post-merge run.

PR #11 is the current consolidated candidate for the strongest available implementation: it includes the 160-file source snapshot, bilingual localization, PDF preview, finance CSV and the previous Windows data-protection hardening. Its source tree passed 81/81 .NET tests and the source Windows build/installer/SBOM workflow; the canonical PR #11 Windows build and installed-app UI jobs have repeatedly failed before runner allocation. Keep the candidate Draft until the canonical Windows checks pass. Older PR #7 is not the preferred consolidation source.

PR #9 (backup/restore integrity, schema migration, authentication throttling, patient/session/appointment state rules, and rollback fixes) was merged into `main` on 2026-12-16 as `f5fa78af3538baa9aee83418e04fac3ef4898762`. It was integrated after static source review only, without tests/builds/CI at the owner's instruction. Treat these changes as unverified development-preview code.

## Remaining V1 gates

- Build and runtime verification of PDF preview and aggregate CSV export.
- Complete English localization and language switching.
- Theme settings, accessibility review and final app icon.
- Detailed finance reconciliation and export.
- Full software acceptance of all critical WPF screens, print-to-PDF output, and synthetic-data workflows in disposable Windows VMs. A real clinic, clinic hardware or clinic pilot is not required.
- Crash/failure-injection tests for writes, backup and restore.
- Complete dependency/license inventory and trusted installer code signing.
- Independent security/privacy/legal software review. This is separate from clinical suitability or regulatory approval, which is not claimed by this software-completion checklist.

See [implementation and release status](docs/IMPLEMENTATION_STATUS.md), [test plan](docs/TEST_PLAN.md), [repair tracker](docs/REPAIR_TRACKER.md), [UI/localization/theme/accessibility review](docs/UI_UX_QUALITY_REVIEW.md), and [test/PR scorecard](docs/TEST_SCORECARD.md).

**Do not enter real patient information in this development preview.** The app records information entered by the clinician; it does not provide automated diagnoses or treatment recommendations.
