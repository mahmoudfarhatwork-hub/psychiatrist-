# Repair tracker — Psychiatric Clinic

Last updated: 2026-12-11

This tracker records engineering changes on PR #9 and the separate PR #7 feature branch. It does not claim tests passed. **No automated or manual test steps are to be run until the project owner explicitly authorizes them.** Earlier PR updates produced 38 workflow records; only two job details were inspected, and both had runner_id=0 and zero execution steps. The remaining 36 were not individually inspected, so no claim is made about their step counts. Subsequent repair commits use [skip ci].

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
- [x] Extract finance summary CSV generation into a deterministic helper and add source-only culture/date/amount tests.
- [x] Document single-user authorization limits, audit-trail limitations, attachment retention policy, and release gates in docs/SECURITY_REVIEW.md.
- [x] Disable the clinic main window while backup, verification, and restore operations run to prevent UI-originated writes racing the backup snapshot.
- [x] Allow full backup verification with the recovery code, verifying that the recovered key opens the encrypted database and attachment blobs.
- [x] Add sequential database migration handling (v1 → v2 baseline marker transition); future schema changes must register explicit migrations.
- [x] Record the assembly version in audit rows instead of a hardcoded version.
- [x] Correct stale implementation and test-plan statements about PR #5 being unmerged.

## Still open

- [ ] Review remaining WPF workflows and repository methods for unreviewed edge cases; current security review is scoped, not a full code audit.
- [ ] Add backup concurrency/failure injection beyond the unsupported-schema rollback case (source only; do not execute).
- [ ] Decide whether the product remains single-clinician or needs staff accounts/roles. Role-based authorization cannot be implemented correctly without a defined role/permission matrix.
- [ ] If future policy permits attachment deletion, design a retention-aware audited purge workflow; current evidence attachments are intentionally retained.
- [ ] Confirm all project documentation and manual acceptance checklist match current source.
- [ ] Resolve CI runner provisioning issue before authorized verification.
- [ ] Complete release signing, dependency-license inventory/SBOM, upgrade acceptance, independent security review, and clinician acceptance.

## Explicitly not done

- No tests executed.
- 38 earlier workflow records were observed; only two job details were inspected and both failed before runner assignment with zero steps. The other 36 were not individually inspected. Subsequent commits carry [skip ci].
- No PR merged.
- No real patient data used.
