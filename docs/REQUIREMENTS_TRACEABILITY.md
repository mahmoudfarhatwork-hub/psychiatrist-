# Requirements traceability

| Spec module | Source status | Verification status |
|---|---|---|
| Local Windows single-user app | WPF .NET 10, Arabic RTL, local-first | Windows Release build and installed-app UI sandbox passed; complete software UI acceptance in disposable Windows VMs remains |
| First-run and doctor login | Password verifier, DPAPI key, recovery code, 10-minute lock | Security unit tests and UI sandbox first-run/recovery/wrong-password/unlock path passed; 10-minute idle-lock and full manual lifecycle pending |
| SQLCipher encrypted DB | Official-source Community Edition v4.21.0 native build, fail-closed provider, schema-version compatibility guard | Windows CI native build, crypto tests, and schema mismatch rejection tests passed; on-device WAL/SHM/journal/temp inspection remains |
| Patient file and stable ID | Create/search/update/archive | UI sandbox created one synthetic patient; search/edit/archive and full manual UI workflow pending |
| Medical and psychiatric history | Versioned clinical history and read-only history viewer | Build/schema checks; full UI workflow acceptance pending |
| Session documentation | Versioned session notes and history | Finance/session integration includes patient/session relation; full clinical flow pending |
| Diagnoses and medication history | Doctor-entered records and discontinuation history | Build/schema checks; synthetic-data UI and persistence regression tests pending |
| Assessment templates/results | Versioned templates, clinician-entered answers, history | Rule tests/schema checks passed; manual UI acceptance pending |
| Treatment plans and goals | Doctor-entered treatment goals and progress | Build/schema checks; manual acceptance pending |
| Custom patient fields | Versioned text, number, date and boolean | Rule tests/schema checks passed; manual UI acceptance pending |
| Appointments and calendar | Overlap prevention, day/week/month views and reminders | Range tests passed; manual reminder/calendar acceptance pending |
| Consent evidence | Same-patient append-only PDF/PNG/JPG evidence link and withdrawal retention | SQLCipher integration test passed; manual workflow pending |
| Medication prescriptions | Versioned doctor-entered prescriptions and print flow | Rules/schema checks passed; manual print acceptance pending |
| Documents and attachments | AES-GCM encrypted storage, PNG/JPG in-memory preview | Round-trip/tamper/integrity tests passed; manual no-temp-file acceptance pending |
| Clinical summary | Windows print dialog; not a dedicated PDF generator | Build passed; print-to-PDF rendering and file-output verification pending; physical printer testing is excluded |
| Finance | EGP payments/expenses, session linkage, date range, printable receipt | SQLCipher integration tests and Windows build passed; synthetic-data totals, receipt rendering and export regression tests pending |
| Audit history | Append-only records and DB triggers for selected records | Synthetic schema checks passed; broader audit review pending |
| Backup creation | Encrypted DB/attachments archive, recovery envelope, manifest and hash checks | SQLCipher/clean recovery paths tested; full user acceptance pending |
| Same-install restore | Safety backup, staged replacement, rollback on error | Source and tests exist; failure-injection/manual restore pending |
| Clean-install recovery | Recovery code, key rewrap, new password/recovery code | Integration/unit tests on Windows CI; manual new-profile test pending |
| Scheduled backup | Daily verified backup and 30-day retention on release-hardening branch | Windows CI tests and installed-app UI observation of a non-empty daily archive passed; multi-day/timezone acceptance remains; app must be open |
| Installer | Per-user Inno Setup script and self-contained x64 bundle | CI build, install/uninstall smoke test, and installed-app UI install/uninstall path passed; manual upgrade/reinstall and signing pending |
| Arabic/English localization | Arabic RTL interface; English incomplete | Complete EN/AR visual/language review pending |
| Theme/accessibility | Theme controls and accessibility review incomplete | Pending |
| PDF preview | Not implemented | Pending; PDFs remain encrypted attachment/evidence files |

## Release rule

A successful build and passing automated tests are necessary for software completion but do not certify clinical use. Software completion requires Windows VM UI acceptance with synthetic data, data-at-rest verification, backup/recovery/crash tests, installer lifecycle acceptance, complete dependency/license review, and independent security/privacy/legal software review. A live clinic pilot, clinic hardware, psychiatrist sign-off or real patient data is not required to complete the software project. Do not claim clinical suitability, legal compliance or regulatory approval.
