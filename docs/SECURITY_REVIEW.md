# Security and data-integrity review — Psychiatric Clinic

Last reviewed: 2026-12-17  
Scope: static source review of main, PR #9, PR #7, and the unmerged working branch `feat/v1-completion-no-actions`. This is not an independent penetration test, Windows runtime assessment, or regulatory review.

## Changes made in the repair branches

- Restore rollback now removes SQLite -wal, -shm, and -journal sidecars belonging to the failed replacement database before restoring the previous database. Clean-install rollback attempts each file/directory restoration independently and aggregates errors if any move fails, preserving staging material for manual recovery.
- Patient demographic updates now reject archived patient records, matching the archived-session and archived-attachment guards.
- Login throttling is persisted as a DPAPI CurrentUser-protected state file. Progressive delay is 2, 4, 8, 16, then 30 seconds and survives normal application restarts.
- Finance CSV formatting was extracted into a deterministic helper; focused source tests cover invariant formatting and invalid ranges.
- PDF preview input-validation source tests cover invalid/empty buffers and plaintext-buffer clearing.
- Added source-only regression coverage for failed restore rollback and login-throttle persistence.
- Backup verification now compares the manifest schema marker with the actual encrypted database marker and verifies a one-to-one attachment inventory against database records, including authenticated plaintext size and SHA-256 checks.
- Clean-install restore verifies the archive using the recovery-derived key, checks the manifest/database schema match, migrates only the staged database, and verifies the migrated database, foreign keys, and full attachment inventory before committing DPAPI/security state.
- New appointment/session creation now requires an Active patient; Paused patients may still settle existing balances, and Archived patients cannot be edited or transition existing sessions/appointments. Appointment and session transitions are limited to valid transitions from Booked/Draft, terminal items cannot be reopened, and terminal appointments no longer count as active overlap conflicts. Schema v3 adds persistent database triggers for status ranges and terminal transitions.
- Windows workflows now use the exact .NET SDK pinned by global.json and obtain installer version from the central project version metadata.
- Added source-only regression cases for missing database-linked attachments, clean-install schema mismatch and v1→v2→v3 migration, paused-patient creation/finance policy, archived-patient status changes, invalid enum input, database status triggers, terminal transitions/rebooking, and rejection of invalid persisted statuses during startup and backup verification. None have been executed.

## Additional source changes on the unmerged completion branch

- PDF attachment preview accepts only PDF-signature payloads within configured source-size and page-count limits, renders one page at a time to bounded in-memory PNG output, and clears decrypted byte arrays after transfer/render. This behavior is source-reviewed only; it has not been built or exercised on Windows. It is not proof that Windows paging, crash dumps, GPU memory, or process snapshots cannot retain sensitive material.
- Finance CSV export is limited by its API to date range, EGP currency, aggregate totals, and counts. It does not accept patient identifiers, receipt IDs, session IDs, free-text notes, or clinical fields. The export still creates a plaintext file chosen by the operator; the confirmation warns the operator to save it in a protected location.
- UI language/theme preferences contain only `ar-EG`/`en-US` and a theme token in the current Windows user's LocalAppData. They are not authentication or clinical storage.
- Accessibility behavior generates UI Automation names from nearby labels/data-grid headers and detaches language-change handlers when controls unload. This is not an accessibility certification; Narrator, keyboard-only navigation, contrast, and DPI acceptance remain unperformed.
- The completion branch has not been built, tested, or run. No GitHub Actions were started for it. Do not treat the added source tests as evidence of passing behavior.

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

- Backup contents are encrypted at the database/attachment level; archive hashes and manifest paths are checked. The repair branch additionally matches every attachment record to exactly one direct-child `.pcatt` file, verifies decrypted size/hash asynchronously without synchronously blocking WPF, compares the manifest with the actual DB schema marker, and rejects out-of-range status values during encrypted DB verification. These checks are source-reviewed but not yet executed.
- Same-install and clean-install restore now checkpoint staged database changes and remove sidecars before replacement. Rollback errors are aggregated; a failed rollback still requires operator recovery from preserved `.pre-restore` or staging material and must not be represented as an automatic success.
- The restore failure-injection test is added as source only and has not been executed.
- Local backup retention is not an off-device disaster-recovery plan. Maintain a separate protected copy.

### Release and compliance

- Code signing requires an organization/user-owned signing certificate and protected signing workflow; neither can be fabricated by source changes.
- SBOM/dependency inventory must be generated from the final locked release artifacts and reviewed. A documentation list is not a generated SBOM.
- Manual acceptance on supported Windows versions, actual printer checks, physical-device storage inspection, independent security/privacy review, and clinician acceptance remain external release gates.
- No claim of legal, health-data, or clinical regulatory compliance is made.

## Verification status

PR #9 was merged into `main` on 2026-12-16 after static source review only. The current completion branch is also source-only and unverified. No tests, builds, or CI workflows were run on the completion branch at the owner's instruction. The application remains a development preview; do not use real patient data until the documented release gates and independent reviews are completed.
