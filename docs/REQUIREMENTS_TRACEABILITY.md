# Requirements traceability

| Spec module | Source status |
|---|---|
| Local Windows single-user app | WPF shell present |
| Local first-run and doctor login | Initial setup, login, recovery code flow present |
| Patient file and stable ID | Basic fields, create/search/edit/archive present |
| Medical and psychiatric history | Versioned editor and read-only version viewer; database immutability triggers; basic consent register and withdrawal record present; signed form linkage pending |
| Session documentation | Create and revise flow, read-only historical version viewer, and database immutability triggers present |
| Diagnoses | Doctor-entered diagnosis recording and list UI present |
| Assessment templates | Schema present; version-safe builder and UI pending |
| Treatment plans and goals | Patient-linked plan and goal creation, progress state, and review notes UI present |
| Appointment calendar | Basic list/add/status and overlap rule; calendar views pending |
| Medication and prescription | Medication history/add/discontinue UI present; prescription and printing pending |
| Documents and attachments | Encryption component present; patient linkage/preview UI pending |
| Reports and local PDF | Pending |
| Finance | Local EGP payment and expense entry, unique receipt number, monthly summary; receipt printing and detailed reports pending |
| Dashboard | Basic local counts present; extended analytics pending |
| Arabic/English localization | Arabic RTL first; English resource switching pending |
| Idle lock | Fixed 10-minute inactivity lock and explicit lock action present; Windows lifecycle test pending |
| Full encrypted DB | Requires official SQLCipher native deployment and Windows test |
| Backup | Encrypted DB snapshot + encrypted attachments + recovery envelope packaging present |
| Backup restore | Same-install restoration with pre-restore safety backup and rollback present; clean-install recovery pending |
| Audit history | Basic patient/session/appointment metadata events present |
| Windows installer | Pending |
