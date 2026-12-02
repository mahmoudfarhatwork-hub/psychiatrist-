# Copilot Instructions — Psychiatric Clinic

Read `docs/SPECIFICATION.md` if present, otherwise read `Psychiatric_Clinic_System_Implementation_Plan_AR.docx` and `README_AR.md` before changing functionality. The implementation status in `docs/IMPLEMENTATION_STATUS.md` and requirements traceability in `docs/REQUIREMENTS_TRACEABILITY.md` must be updated in every meaningful milestone.

## Non-negotiable requirements
- Windows desktop, one doctor user, one device, local-only runtime, Arabic RTL default and English LTR target.
- Never add cloud, network telemetry, remote authentication, online analytics, remote fonts, or external APIs to the application.
- Never silently fall back from SQLCipher to plaintext SQLite. Keep startup fail-closed and verify `PRAGMA cipher_version`. The SQLitePCLRaw official SQLCipher provider uses `sqlcipher.dll`; never rename ordinary SQLite to that filename.
- Do not invent cryptography. Use reviewed .NET cryptographic APIs and authenticated encryption. Keep secrets out of logs, source, config, and commits.
- Do not silently overwrite or delete clinical history. Use immutable/versioned records and auditable operations.
- Use synthetic data only in tests, fixtures, screenshots, and demos. Never put real patient data in the repository.
- Backup/restore changes must be tested for consistency, path traversal, tampering, and rollback. Do not call a backup verified merely because the archive exists.
- Medical features are documentation tools for a qualified clinician; do not implement autonomous diagnoses or medication recommendations.

## Development workflow
- Work in small, reviewable changes. Do not merge to `main` automatically.
- Build and run tests after each coherent module when the environment supports it. Never disable failing tests to force a green result.
- If Windows/.NET/SQLCipher runtime is unavailable, record the limitation and do not claim compilation, runtime, encryption, or installer tests passed.
- Implement a feature end-to-end: persistence, validation, user interface, audit behavior, error states, and tests. Avoid inert buttons and placeholder screens.
- Maintain `docs/TEST_PLAN.md` and requirement-to-test traceability.
- Preserve the attached specification and do not silently change approved scope. Document any required deviation.

## Release gate
Do not call the application production-ready until the Windows x64 build, SQLCipher provider, clean installation, password/recovery, backup/restore, offline operation, and all clinical-data acceptance tests have actually passed.
