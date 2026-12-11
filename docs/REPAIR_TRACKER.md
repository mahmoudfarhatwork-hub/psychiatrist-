# Repair tracker — Psychiatric Clinic

Last updated: 2026-12-11

This tracker records engineering changes on `fix/portable-attachment-restore` / PR #9. It does not claim tests passed. **No automated or manual test steps are to be run until the project owner explicitly authorizes them.** GitHub automatically triggered two PR workflows; both failed before runner assignment (`runner_id=0`) and executed zero steps. Subsequent commits use `[skip ci]`.

## Implemented in source (verification pending)

- [x] Resolve encrypted attachment files by immutable AttachmentId under the active PatientFiles root; ignore stale absolute EncryptedPath values when reading.
- [x] Extend clean-install restore integration-test source with a synthetic patient and encrypted PDF attachment restored under a different profile root.
- [x] Reject session-note revisions for archived patients and non-Draft sessions.
- [x] Add Draft → Completed / Cancelled session transitions and UI actions; terminal sessions cannot be edited.
- [x] Query appointments that overlap a requested interval, not only appointments whose start falls inside it.
- [x] Add progressive retry delays after failed password authentication.
- [x] Disable the clinic main window while backup, verification, and restore operations run to prevent UI-originated writes racing the backup snapshot.
- [x] Allow full backup verification with the recovery code, verifying that the recovered key opens the encrypted database and attachment blobs.
- [x] Add sequential database migration handling (v1 → v2 baseline marker transition); future schema changes must register explicit migrations.
- [x] Record the assembly version in audit rows instead of a hardcoded version.
- [x] Correct stale implementation and test-plan statements about PR #5 being unmerged.

## Still open

- [ ] Inspect all PR #7 PDF preview and CSV export code; add focused automated tests for those features without running them.
- [ ] Add/complete backup concurrency and restore failure-injection test cases (source only; do not execute).
- [ ] Review access-control, audit coverage, attachment cleanup, and error handling across the remaining WPF workflows.
- [ ] Confirm all project documentation and manual acceptance checklist match current source.
- [ ] Resolve CI runner provisioning issue before authorized verification.
- [ ] Complete release signing, dependency-license inventory/SBOM, upgrade acceptance, independent security review, and clinician acceptance.

## Explicitly not done

- No tests executed.
- Two PR workflows were auto-triggered; both failed before runner assignment and executed zero steps. Subsequent commits carry `[skip ci]`.
- No PR merged.
- No real patient data used.
