# Psychiatric Clinic — Software Acceptance Checklist

**Revision date:** 24 December 2026  
**Purpose:** Complete engineering and software-quality validation of the local Windows desktop application.  
**Test data:** Synthetic records only. No real patient data, clinic deployment, clinic hardware or clinician sign-off is required for software completion.

## 1. Select the strongest implementation

- [ ] Compare source branches by completeness, security, test evidence, UI quality and maintainability—not commit date.
- [ ] Preserve local-first, single-doctor, single-Windows-profile behavior.
- [ ] Preserve fail-closed SQLCipher startup; never silently fall back to plaintext SQLite.
- [ ] Confirm the strongest branch does not add cloud, telemetry, remote authentication or external services outside the approved scope.
- [ ] Record provenance and review all source/target differences before merge.

## 2. Build and automated tests

- [ ] Build the full .NET 10 solution in Release on Windows.
- [ ] Build the pinned native SQLCipher library from the approved upstream source.
- [ ] Run all unit and integration tests; record passed/failed/skipped counts.
- [ ] Validate XAML, project files, migrations and schema compatibility.
- [ ] Run tests on every supported Windows/.NET target.
- [ ] Run failure-injection tests for backup, restore and data replacement.
- [ ] Ensure tests use synthetic data and clean up temporary files/keys.

## 3. Data security and recovery

- [ ] Verify SQLCipher encryption and `PRAGMA cipher_version`; wrong key and missing native runtime must fail closed.
- [ ] Verify DPAPI CurrentUser key protection, recovery-code rotation and idle lock.
- [ ] Verify Windows data-directory ACLs, reparse-point rejection and attachment path containment.
- [ ] Verify encrypted attachment storage and in-memory preview cleanup.
- [ ] Test SQLCipher WAL/SHM/journal handling and crash/restart behavior.
- [ ] Create and verify encrypted backups.
- [ ] Restore into a clean disposable Windows profile/VM; verify patient, session, appointment, finance and attachment consistency.
- [ ] Inject failure at each restore transition and verify the pre-restore dataset remains usable.
- [ ] Verify scheduled backup behavior and retention; never log patient content or key material.

## 4. Windows installer lifecycle

- [ ] Produce a self-contained Windows x64 publish.
- [ ] Build the per-user installer.
- [ ] Install on a clean Windows VM and complete first-run setup.
- [ ] Verify login, lock, recovery and single-instance behavior.
- [ ] Upgrade/repair over an earlier version without losing user data.
- [ ] Uninstall while following the documented data-preservation behavior.
- [ ] Verify artifact hashes, SBOM, dependency/license inventory and signing status.

## 5. Complete application workflows

- [ ] Patient create/search/edit/archive and custom fields.
- [ ] Versioned medical/psychiatric history and immutable session notes.
- [ ] Appointments, overlap prevention, calendar and local reminders.
- [ ] Clinician-entered assessments, treatment plans and prescriptions; no autonomous diagnosis or medicine/dose recommendation.
- [ ] EGP payments, expenses, session linkage, totals and CSV export.
- [ ] Consent evidence and attachment linking.
- [ ] PDF/image preview without writing plaintext attachments to disk.
- [ ] Backup creation, verification, clean restore and rollback.
- [ ] Error, empty, permission-denied, invalid-input and interrupted-operation states.

## 6. Visual quality, localization and accessibility

- [ ] Arabic RTL layout is consistent across every critical window and workflow.
- [ ] English LTR localization and runtime switching are complete where included in the accepted scope.
- [ ] Theme selection persists locally and does not store patient data or secrets.
- [ ] Typography, spacing, visual hierarchy, icons and tables are consistent.
- [ ] No clipped text, overlapping controls or inaccessible modal dialogs.
- [ ] Keyboard navigation, focus order, labels and visible focus work.
- [ ] High-DPI scaling and minimum supported window dimensions are usable.
- [ ] Loading, error, success and empty states are polished and clear.

## 7. Software security and release evidence

- [ ] Run dependency vulnerability and license checks.
- [ ] Run static analysis and secret scanning.
- [ ] Review authentication, local access control, file handling, logging and privacy boundaries.
- [ ] Verify no plaintext secrets, patient data or keys are present in artifacts.
- [ ] Review all warnings and record accepted limitations.
- [ ] Produce version, changelog, SBOM, installer hash and release manifest.
- [ ] Record exact commit SHA and reproducible workflow links.

## 8. Completion rule

The application may be marked **software-complete** after Sections 1–7 pass, or any remaining non-critical issue is documented with an explicit decision. A real clinic pilot, clinician approval, physical clinic printer test and real patient data are not part of this software completion checklist.

Software completion is not a claim of clinical suitability, legal compliance, regulatory certification or permission to use real patient information.
