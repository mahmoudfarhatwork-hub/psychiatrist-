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
- AES-256-GCM encrypted attachments; in-memory PNG/JPG preview. The PDF viewer is being developed on a separate unverified branch; WEBP remains encrypted without an in-app preview on main.
- SQLCipher encrypted local database, Windows DPAPI key protection, password login, recovery code and idle lock.
- Encrypted backup, verification, same-install restore/rollback and clean-profile recovery.
- Per-user Windows installer and daily encrypted backup while the app is running.

## Repository status

PR #5 was merged into `main` on 6 December 2026:
- Merge commit: `813b0642ba5d774ae7bbdb0e58e8e6b3566396e2`
- [PR #5](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/pull/5)

The exact PR head passed **54/54 .NET tests** and **14/14 installed WPF UI sandbox scenarios** on a temporary Windows VM with synthetic data. SQLCipher native build, Release build, Windows x64 publish, installer build, installation, uninstallation and user-data preservation checks also passed.

The first post-merge CI job on `main` failed before any job step ran because GitHub did not assign a Windows runner (`runner_id=0`). A rerun showed the same no-runner/no-step condition; this is not a compiler/test failure record. Main CI still needs a successful post-merge run.

PR #7 on branch `feat/v1-product-completion` adds an aggregate-only finance CSV summary and an in-memory, page-by-page PDF preview. The last attempted Windows workflows were for the earlier source head `d989921372ec4a2789abf991bb3d2a57fda0d404`; both stopped before any step ran (`runner_id=0`, empty steps), so they provide no build/test result. Subsequent feature, version-metadata and documentation updates were committed with `[skip ci]`; they have not been build-verified. PR #7 remains Draft.

## Remaining V1 gates

- Build and runtime verification of PDF preview and aggregate CSV export.
- Complete English localization and language switching.
- Theme settings, accessibility review and final app icon.
- Detailed finance reconciliation and export.
- Full manual acceptance on the clinic's Windows hardware and printers.
- Crash/failure-injection tests for database writes, backup and restore.
- Complete dependency/license inventory and trusted installer code signing.
- Independent security, privacy/legal and psychiatrist workflow approval.

See [implementation and release status](docs/IMPLEMENTATION_STATUS.md) and [test plan](docs/TEST_PLAN.md).

**Do not enter real patient information in this development preview.** The app records information entered by the clinician; it does not provide automated diagnoses or treatment recommendations.
