# Security and data-integrity review — Psychiatric Clinic

Last reviewed: 2026-12-11  
Scope: source review of main, PR #9 (fix/portable-attachment-restore), and PR #7 (feat/v1-product-completion). This is not an independent penetration test or regulatory assessment.

## Changes made in the repair branches

- Restore rollback now removes SQLite -wal, -shm, and -journal sidecars belonging to the failed replacement database before restoring the previous database. If cleanup or rollback fails, the operation reports an aggregate failure and preserves .pre-restore material rather than knowingly combining the old database with new sidecars.
- Patient demographic updates now reject archived patient records, matching the archived-session and archived-attachment guards.
- Login throttling is persisted as a DPAPI CurrentUser-protected state file. Progressive delay is 2, 4, 8, 16, then 30 seconds and survives normal application restarts.
- Finance CSV formatting was extracted into a deterministic helper; focused source tests cover invariant formatting and invalid ranges.
- PDF preview input-validation source tests cover invalid/empty buffers and plaintext-buffer clearing.
- Added source-only regression coverage for failed restore rollback and login-throttle persistence.

## Security boundaries and remaining limitations

### Authentication and authorization

- The product is a local, single-clinician / single-Windows-profile application. It has one local password, not individual staff identities, roles, or per-screen permissions.
- The persisted throttle is DPAPI-protected and resists casual editing, but a person with control of the Windows profile can delete the throttle file. It is not a substitute for Windows account lockout, device access controls, or a multi-user identity provider.
- Recovery-code access remains an intentional recovery path and is not blocked by the password throttle.
- Do not advertise multi-user, receptionist/clinician role separation, or remote access as implemented.

### Audit trail

- Audit rows are stored inside the encrypted SQLCipher database and are written transactionally with many patient, session, appointment, finance, attachment, prescription, assessment, and plan changes.
- The current single-user model does not attach a distinct staff actor ID to each event.
- The audit table is not a cryptographically chained or externally immutable ledger. A person with full control of the unlocked local database can potentially alter it.
- Therefore the current audit trail supports operational traceability; it is not a certified tamper-evident medico-legal audit system.

### Attachments and retention

- Attachments are encrypted individually and are linked to a patient by immutable IDs. Reads validate patient ownership, plaintext size, and SHA-256.
- Failed attachment registration attempts remove the just-written encrypted blob.
- There is intentionally no general delete action/API in the clinical-record UI. Consent evidence and historical records are retained; do not add destructive deletion without a retention policy, authorization model, and audited archival/purge workflow.
- A future integrity-maintenance utility should detect orphaned encrypted blobs and missing referenced blobs. It must report first and must not automatically delete patient files.

### Backups and recovery

- Backup contents are encrypted at the database/attachment level; archive hashes and manifest paths are checked.
- Restore now handles SQLite sidecars during rollback. A failed rollback can still require operator recovery from preserved .pre-restore files; it must not be represented as an automatic success.
- The restore failure-injection test is added as source only and has not been executed.
- Local backup retention is not an off-device disaster-recovery plan. Maintain a separate protected copy.

### Release and compliance

- Code signing requires an organization/user-owned signing certificate and protected signing workflow; neither can be fabricated by source changes.
- SBOM/dependency inventory must be generated from the final locked release artifacts and reviewed. A documentation list is not a generated SBOM.
- Manual acceptance on supported Windows versions, actual printer checks, physical-device storage inspection, independent security/privacy review, and clinician acceptance remain external release gates.
- No claim of legal, health-data, or clinical regulatory compliance is made.

## Verification status

No tests, builds, or CI workflows were run for the repair commits. Test source was added only. The owner must explicitly authorize the full verification phase.
