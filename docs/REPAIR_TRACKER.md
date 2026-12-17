# Repair tracker — Psychiatric Clinic

Last updated: 2026-12-17

This tracker records the PR #9 repair changes now merged into `main`, the separate PR #7 draft, and the current unmerged completion branch `feat/v1-completion-no-actions`. It does not claim tests passed. The owner instructed that no tests/builds/CI be run during this merge review; retain that hold. Earlier PR updates produced 38 workflow records; only two job details were inspected, and both had runner_id=0 and zero execution steps. The remaining 36 were not individually inspected, so no claim is made about their step counts. Subsequent repair commits use [skip ci].

## Implemented in source (verification pending)

- [x] Resolve encrypted attachment files by immutable AttachmentId under the active PatientFiles root; ignore stale absolute EncryptedPath values when reading.
- [x] Extend clean-install restore integration-test source with a synthetic patient and encrypted PDF attachment restored under a different profile root.
- [x] Reject session-note revisions for archived patients and non-Draft sessions.
- [x] Add Draft → Completed / Cancelled session transitions and UI actions; terminal sessions cannot be edited.
- [x] Query appointments that overlap a requested interval, not only appointments whose start falls inside it.
- [x] Add progressive retry delays after failed password authentication.
- [x] Persist login throttling with DPAPI CurrentUser protection so normal app restarts do not reset the delay.
- [x] Prevent demographic edits to archived patient records and reject invalid patient status enum values.
- [x] Fix restore rollback ordering: remove the failed database and its -wal, -shm, and -journal sidecars before putting the previous database back; report incomplete rollback as an aggregate error.
- [x] Add source-only regression tests for restore failure rollback and login-throttle persistence.
- [x] Add source-only tests for PDF input rejection and decrypted-buffer clearing.
- [x] Add source-only tests for v2 → v3 migration, status triggers, archived patient terminal-transition guards, invalid PatientStatus/SessionStatus inputs, and rejecting invalid persisted statuses during startup/backup verification.
- [x] Make clean-install rollback attempt every file/directory restoration independently and aggregate rollback failures instead of stopping at the first failed move.
- [x] Extract finance summary CSV generation into a deterministic helper and add source-only culture/date/amount tests.
- [x] Document single-user authorization limits, audit-trail limitations, attachment retention policy, and release gates in docs/SECURITY_REVIEW.md.
- [x] Disable the clinic main window while backup, verification, and restore operations run to prevent UI-originated writes racing the backup snapshot.
- [x] Allow full backup verification with the recovery code, verifying that the recovered key opens the encrypted database and attachment blobs.
- [x] Add sequential database migrations v1 → v2 → v3; v2 → v3 preflights persisted status values and installs DB triggers for enum ranges and terminal session/appointment transitions.
- [x] Record the assembly version in audit rows instead of a hardcoded version.
- [x] Correct stale implementation and test-plan statements about PR #5 being unmerged.
- [x] Verify backup attachment inventory asynchronously and one-to-one against database AttachmentId records; authenticate each encrypted file and compare plaintext size and SHA-256; reject missing, duplicate, nested/non-canonical, and orphaned files without blocking the UI.
- [x] Compare the actual SQLCipher SchemaInfo.Version with BackupManifest.DatabaseSchemaVersion instead of trusting the manifest alone.
- [x] Migrate only the staged clean-install database, then verify current schema, SQLCipher integrity, foreign keys, and attachment inventory before saving the new DPAPI/security state.
- [x] Record the actual database schema version in backup manifests and BackupHistory, including supported older database snapshots.
- [x] Require PatientStatus.Active for new sessions and appointments; paused patients may still settle existing finance balances; archived patients cannot receive edits or session/appointment status changes.
- [x] Replace raw patient/session status numbers in repository queries with PatientStatus/SessionStatus enum parameters.
- [x] Validate appointment target states and permit transitions only from Booked; terminal appointments no longer occupy overlapping booking slots.
- [x] Pin Windows CI to the exact .NET SDK in global.json and derive installer AppVersion from the single Directory.Build.props version.
- [x] Align 0.5.4 assembly, file, informational, audit, and installer version metadata.
- [x] Reconcile documentation with the matching PR #5 14/14 WPF sandbox run; retain 9/9 only as historical evidence for the earlier commit.

## Current V1 completion branch — source implemented, verification pending

- [x] Carry the Arabic/English localization implementation onto the current main baseline; language preference is saved with UI-only settings, and print/report direction follows the selected locale.
- [x] Add System, Light, Dark, and High Contrast theme selection with semantic dynamic resources across 19 windows.
- [x] Apply theme resources to common controls, data grids, tabs, combo lists, calendar controls, focus indicators, and selected states.
- [x] Add UI Automation naming behavior for form fields and data grids; refresh generated names when the application language changes and detach handlers when controls unload.
- [x] Add in-memory PDF attachment preview with size/page/render limits and plaintext buffer clearing.
- [x] Add aggregate-only finance CSV export with localized headings, invariant dates/numbers, UTF-8 BOM, confirmation, and temporary-file replacement.
- [x] Make clinical summary, prescription, and finance receipt print direction follow the selected locale.
- [x] Add multi-resolution app icon to the EXE, every window, and Inno Setup installer.
- [x] Add English and Arabic Inno Setup language definitions and localized shortcut names.
- [x] Add an opt-in PowerShell script to generate a NuGet direct/transitive package inventory and vulnerability report; the script has not been run.
- [x] Add source-only localization catalog tests for unique hash keys and matching Arabic/English format placeholders.
- [ ] Build and inspect on Windows; no tests, builds, PDF runtime checks, or installer compilation have been executed for this branch.
- [ ] Complete all 38 manual acceptance scenarios and close all 6 external release gates.
- [ ] Obtain real code-signing certificate and complete independent license, security, privacy/legal, and clinician reviews.

No PR has been opened for this branch. No GitHub Actions workflow has been started for it. All current changes are source/documentation-only and remain unverified.

## Still open

- [ ] Review remaining WPF workflows and repository methods for unreviewed edge cases; current security review is scoped, not a full code audit.
- [ ] Add backup concurrency/failure injection beyond the unsupported-schema rollback case (source only; do not execute).
- [ ] Decide whether the product remains single-clinician or needs staff accounts/roles. Role-based authorization cannot be implemented correctly without a defined role/permission matrix.
- [ ] If future policy permits attachment deletion, design a retention-aware audited purge workflow; current evidence attachments are intentionally retained.
- [ ] After authorized verification, update this tracker with the actual build/test/CI results and current PR head SHAs.
- [ ] Resolve CI runner provisioning issue before authorized verification.
- [ ] Complete release signing, dependency-license inventory/SBOM, upgrade acceptance, independent security review, and clinician acceptance.

## Explicitly not done

- PR #9 was merged into `main` on 2026-12-16 as `f5fa78af3538baa9aee83418e04fac3ef4898762` after static review only; no tests/builds were run on its final head before merge.
- PR #7 remains Draft and unmerged; it is 53 commits ahead and 135 behind `main` at the current baseline and must not be merged directly. Its PDF/CSV features were selectively reworked on `feat/v1-completion-no-actions`.
- Earlier workflow records reported failure/cancellation with empty step lists; they yielded no executable test evidence.
- No real patient data used.

## Owner instruction — 2026-12-16

The project owner has instructed that no automated tests, builds, or CI verification be run during this merge review. PR #9 is merged but remains unverified at runtime. This instruction does not constitute release approval or authorization to use real patient information.
