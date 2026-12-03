# Psychiatric Clinic Management System

A local-first Windows desktop application for one psychiatrist, built with WPF and .NET 10. It stores its clinic data on the current Windows profile and does not require a cloud account or internet connection for ordinary operation.

**Current status: development preview only. Not approved for real patient records or clinical use.** A successful Windows build and automated tests do not replace full desktop acceptance, security/privacy review, or clinical and legal approval.

## Current modules

- Patient files, versioned medical/psychiatric history, clinical sessions, diagnoses, medication history, and treatment plans.
- Appointments, overlap prevention, day/week/month calendar, and local reminders.
- Doctor-entered assessments and prescriptions; no automated diagnosis, medication recommendation, or dose calculator.
- Versioned custom patient fields.
- EGP payment/expense records, payment-to-session links, date-range summary, and local receipt printing.
- AES-256-GCM encrypted attachments, with in-memory PNG/JPG preview and patient-linked consent evidence.
- SQLCipher Community Edition encrypted local database, Windows DPAPI key protection, password login, recovery code, idle lock, and a single-instance guard.
- Encrypted backup archive, integrity verification, same-install restore with rollback, and clean-profile recovery using the recovery code.
- A daily encrypted-backup/retention implementation and per-user Windows installer are being validated on the release-hardening branch; see the status document before treating either as a released feature.

## Build and verification

The Windows workflow builds SQLCipher Community Edition from pinned official source, validates XAML/schema, builds Release, runs automated tests, publishes a self-contained Windows x64 bundle, and checks package contents. PR #4's verified run passed 35 tests, 0 failures, with 0 warnings and 0 build errors.

- [Arabic overview](README_AR.md)
- [Implementation and release status](docs/IMPLEMENTATION_STATUS.md)
- [Test plan and evidence](docs/TEST_PLAN.md)
- [Security design](docs/SECURITY_DESIGN.md)
- [Architecture](docs/ARCHITECTURE.md)
- [Third-party notices](docs/THIRD_PARTY_NOTICES.md)
- [Requirements traceability](docs/REQUIREMENTS_TRACEABILITY.md)
- [Initial installation guide](docs/INSTALL_GUIDE.md)

The EXE must remain alongside all published native libraries and license notices. Use the complete ZIP or validated installer package, not the EXE by itself. Do not store real patient data in a development preview.
