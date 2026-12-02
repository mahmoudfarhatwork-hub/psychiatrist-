# Requirements traceability

| Spec module | Source status | Verification status |
|---|---|---|
| Local Windows single-user app | WPF .NET 10 shell; no cloud/remote services | Release build passed; manual UI acceptance pending |
| Local first-run and doctor login | Setup, password login, recovery code and idle lock | Security unit tests passed; manual UI lifecycle pending |
| Patient file and stable ID | Create/search/edit/archive with stable GUID identifier | Build passed; DB-backed integration pending SQLCipher |
| Medical and psychiatric history | Versioned data and read-only historical viewer | Build passed; DB-backed integration pending |
| Session documentation | Create/revise workflow and immutable history viewer | Build passed; DB-backed integration pending |
| Diagnoses and medication history | Doctor-entered records and discontinuation history | Build passed; DB-backed integration pending |
| Assessment templates/results | Versioned templates, questions, clinician-entered answers and history | Rules/schema checks passed; UI+DB runtime pending |
| Treatment plans and goals | Plans, progress state and review notes | Build passed; DB-backed integration pending |
| Custom patient fields | Versioned text, number, date and boolean definitions/values | Rules/schema checks passed; DB-backed integration pending |
| Appointments and calendar | Create/list/status, overlap prevention, day/week/month view, local reminder | Calendar-range tests passed; UI/DB/reminder acceptance pending |
| Consent | Version metadata, recording method and withdrawal evidence retained | Schema check passed; signed-document attachment linkage pending |
| Medication prescriptions | Versioned doctor-entered orders and local print flow | Rule/schema checks passed; print+DB runtime pending |
| Documents and attachments | Encrypted attachment storage and repository; preview UI pending | AES-GCM round-trip/tamper unit tests passed |
| Clinical summary/report | Clinical summary assembled for Windows print dialog; not a dedicated PDF engine | Build passed; manual printer/PDF output pending |
| Finance | EGP payments/expenses, local receipt IDs, monthly aggregates | Amount validation and synthetic aggregate checks passed; DB/UI integration pending |
| Audit history | Append-only audit events and SQL triggers protecting selected records | Synthetic schema checks passed; full audit event coverage review pending |
| Local encrypted database | Fail-closed SQLCipher access with license/provider validation | Not operationally verified; native runtime and license absent |
| Backup creation | Encrypted DB/attachment archive, recovery envelope, manifest/hash checks | Source implemented; SQLCipher-backed runtime test pending |
| Same-install backup restore | Pre-restore safety backup, staged replacement and rollback | Source implemented; runtime failure-injection test pending |
| Clean-install recovery | Import/restore on new Windows profile/device using recovery code | Not implemented |
| Arabic/English localization | Arabic RTL first; English LTR resources and language switching incomplete | Arabic source present; visual review pending |
| Theme/accessibility | Theme controls and full accessibility review | Pending |
| Scheduled backup | Automatic schedule, retention and failure notification | Pending |
| Installer and app icon | Windows installer, upgrade/uninstall behavior and icon | Pending |
| User guide | Installation, security, backup, restore, and workflow guide | Pending |

## Release rule

A successful Release build and 28 passing automated tests are development evidence only. The application must not be described or distributed as ready for clinical use until SQLCipher deployment, encryption-at-rest verification, clean-install recovery, Windows UI acceptance, backup/crash tests, installer validation, and independent security/privacy review have passed.
