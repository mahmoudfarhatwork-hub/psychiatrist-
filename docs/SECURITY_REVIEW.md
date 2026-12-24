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


## Post-merge verification update — 2026-12-18

The current main snapshot after destination PR #1 is `4ab3cd8dd5a2b1bb20a0bb493754e6713b7f14542729e16bed94b1e9abe5a2ca`. Windows CI run [50368879030](https://github.com/mtf92437-cpu/psychiatrist-/actions/runs/50368879030) passed build, 79/79 .NET tests, Windows x64 publish, installer build and install/uninstall smoke checks. Installed WPF sandbox [50367684206](https://github.com/mtf92437-cpu/psychiatrist-/actions/runs/50367684206) passed 16 synthetic-data checkpoints on a temporary hosted Windows VM using the same source tree as merged main.

This updates the execution status only. It is not an independent security assessment, legal/privacy review, clinician approval, real-clinic acceptance, code-signing validation, or a claim of regulatory compliance. The security limitations and open release gates above remain in force. See [RELEASE_GATES_AR.md](RELEASE_GATES_AR.md).


---

## Focused Windows storage/privacy audit — 18 December 2026

**Verified source:** PR #4 head `19ef531371da6a5439996aaa27569eb1e574c0d6f65e89d98bde5cc1f29b1190`.  
**Review type:** assistant-performed source review plus repeatable synthetic-data Windows CI checks. This is not an independent third-party security assessment, penetration test, or inspection of the clinic computer.

### Changes implemented in PR #4

1. **Private Windows data directory ACLs.** `WindowsDataDirectorySecurity` applies a protected DACL to the application data root, its descendants, and files. Full control is granted to the current Windows user and LocalSystem; inherited broad access is removed. Existing data is re-hardened when `ClinicPaths` initializes. Reparse points are rejected within the protected tree.
2. **Private staging instead of shared Temp paths.** Backup, verification, and restore staging now live below `%LOCALAPPDATA%\\PsychiatricClinic\\.staging`, within the protected data tree. Clean-install restore staging also receives the private DACL. The normal backup/verify test checks that staging is empty after completion.
3. **SQLCipher database and sidecars.** The dedicated `SqlCipherWalSidecarSecurityTests` test creates a synthetic marker while a WAL connection is active, verifies that both live `-wal` and `-shm` files exist, captures them using compatible shared read access, and reads the main database after the connection closes. The synthetic marker is absent from all three byte snapshots, and the main file does not have the plaintext SQLite header. Buffers and the synthetic key are cleared in the test cleanup path. This is a targeted marker-leak test, not a mathematical proof that all possible plaintext or metadata can never be exposed.
4. **Legacy temp cleanup and dump checks.** The Windows audit checks for leftover application staging artifacts and legacy application-specific Temp directories, WER LocalDumps settings in HKLM/HKCU, and application-associated dump files / WER AppCrash folders in its configured scan locations.
5. **Release helper.** The standalone `createdump.exe` helper is removed from the self-contained Windows package; CI validation rejects a package that still contains it.

### Verified CI results for the PR head

All results below correspond to the same source SHA shown above.

- **Windows build and tests — run 50397672750:** passed. Release build, 81/81 .NET tests (0 failed, 0 skipped), self-contained Windows x64 publish, installer build, install/uninstall smoke test, distributable validation, and artifact upload all completed successfully.
- **WPF installed-app sandbox — run 50397672779:** passed. The synthetic-data UI journey completed 19/19 checkpoints, including install, first-run setup, patient/history/session/appointment/finance flows, invalid-login rejection, unlock/persistence, automatic backup, encrypted database inspection, uninstall with data preservation, and Windows data-protection audit.
- **Windows data-protection audit artifact:** 7/7 checks passed, 0 failed, 0 warnings:
  - `DATA-ROOT`: data directory existed before synthetic profile cleanup.
  - `WINDOWS-ACL`: root, descendants, and existing files had protected DACLs, no broad read/write/modify allow ACEs, and the root owner was the current user.
  - `SQLITE-SIDECARS`: no synthetic clinical/finance marker or plaintext SQLite header was found in the inspected stored files.
  - `APP-TEMP-CLEANUP`: no leftover `.tmp`, `.partial`, `.restore-*`, or private staging contents.
  - `LEGACY-TEMP-STAGING`: no old app-specific backup/verify/restore staging folders under Windows Temp.
  - `WER-LOCALDUMPS`: no global or app-specific WER LocalDumps policy in HKLM/HKCU.
  - `CRASH-DUMP-SCAN`: no application-associated dump file or WER AppCrash folder in the scanned locations.
- **Dedicated WAL/SHM integration test:** `Clinic.Tests.SqlCipherWalSidecarSecurityTests.LiveWalAndShmFilesContainNoSyntheticClinicalText` passed in the 81-test run. The WPF sandbox's own live sidecar scan observed zero sidecar files in that UI scenario; that separate observation is not being used as evidence for WAL/SHM encryption.

Run links:
- [Windows build and tests — 50397672750](https://github.com/mtf92437-cpu/psychiatrist-/actions/runs/50397672750)
- [Installed WPF app and Windows audit — 50397672779](https://github.com/mtf92437-cpu/psychiatrist-/actions/runs/50397672779)
- [PR #4](https://github.com/mtf92437-cpu/psychiatrist-/pull/4)

### Scope limits and release gates

- The tests used synthetic data on an ephemeral GitHub-hosted Windows VM. They do not establish the ACLs, WER policies, dump state, antivirus/EDR configuration, or other settings of the actual clinic PC. Repeat the checks under the real Windows account/device before entering real records.
- These scans cannot prevent or rule out capture by a Windows administrator, EDR, debugger, hypervisor, pagefile, hibernation file, or an external memory-capture mechanism. A later scan also cannot prove that a dump was never created and deleted elsewhere.
- The WPF sidecar smoke check saw zero sidecar files in its particular UI run. The separate integration test is the test that explicitly created and read live WAL/SHM files.
- This remains an assistant-performed review, not an independent reviewer sign-off, legal/privacy assessment, clinician acceptance, code-signing validation, or regulatory certification.
- PR #4 remains **open and draft**; it has not been merged. Do not use real patient records until the actual-device checks and independent review / release gates are complete.
