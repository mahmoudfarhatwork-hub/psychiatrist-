# Test plan and traceability — development preview 0.5.4

## Current completion branch — source only, not verified

Branch: `feat/v1-completion-no-actions`. It contains the bilingual language system, four theme modes, accessibility-name and focus foundations, in-memory PDF preview, aggregate-only Arabic/English CSV export, language-aware printing, the multi-resolution app icon, and an Arabic/English installer definition.

- Test source inventory on this branch: 22 files and 63 `[Fact]`/`[Theory]` declarations.
- Tests/builds/installer compilation/PDF runtime checks executed on this branch: **0**.
- GitHub Actions started for this branch: **none**.
- Manual acceptance on this branch: **0/38** recorded complete.
- External release gates: **0/6** closed.

The 54/54 PR #5 result and 14/14 historical WPF sandbox result below are evidence for the earlier PR #5 commit only. They do not verify PR #9 or this completion branch. Use [MANUAL_ACCEPTANCE_CHECKLIST_AR.md](MANUAL_ACCEPTANCE_CHECKLIST_AR.md) for the current 38 scenarios.

## Earlier PR #4 automated verification

Windows Actions [run 47067699657](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47067699657), PR #4 head commit `b7af165e303dbe816a4aa953a7b82030584591e1`:

| Check | Result | What it proves |
|---|---|---|
| SQLCipher Community native build | Passed | The pinned native SQLCipher build script completed on Windows x64 |
| XAML/source/schema validation | Passed | The validator's XML/XAML, handler-reference, and synthetic schema checks completed |
| Windows Release build | Passed: 0 warnings, 0 errors | The solution compiled against restored dependencies |
| .NET automated tests | 35 passed, 0 failed, 0 skipped | The tests included in this commit passed on the Windows runner |
| Self-contained win-x64 publish | Passed | .NET publish completed |
| Distribution checks and ZIP | Passed | Required native/notice files were present and the bundle was packaged |

The CI log contains warnings from MSYS2/Tcl and GitHub runner Node deprecation notices; the .NET Release build itself reported zero compiler warnings and zero errors.

## Verified areas in automated tests

- Password policy, first-run/login/recovery flows, DPAPI-protected key behavior, recovery-code rotation and key-buffer cleanup.
- SQLCipher Community runtime initialization, encrypted database file behavior, wrong-key rejection, and fail-closed behavior when native runtime is absent.
- Clean-install restore with recovery code, validation and protected installation on a new profile using synthetic data.
- AES-GCM attachment round trip, tamper detection, metadata integrity, and same-patient consent-evidence linkage/retention.
- Finance amount/minor-unit validation and SQLCipher-backed payment/session ownership, cross-patient rejection, receipt identity, date window and DB trigger checks.
- Assessment, prescription, custom-field rules, and appointment calendar range logic.
- Synthetic schema/relational invariants and XAML handler references.

## PR #5 release-hardening CI — passed and merged

Windows Actions [run 47368053114](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053114), verified source commit `b24b78ed5c94f854a846803461cc98aefadd2b70` (the exact PR #5 head later merged to main):

| Check | Result |
|---|---|
| SQLCipher Community native Windows x64 build | Passed |
| XAML, event-handler, source, and schema validation | Passed |
| Windows Release build | Passed |
| .NET automated tests | 54 passed, 0 failed, 0 skipped |
| Self-contained Windows x64 publish and package checks | Passed |
| Per-user Inno Setup compilation | Passed |
| Installer install/uninstall smoke test | Passed; required files checked and a separate synthetic user-data marker survived uninstall |
| Schema-version compatibility | Passed; older/newer schema markers and an existing unmarked database are rejected without rewriting or initializing over them |
| Preview ZIP, installer, and test-results artifact upload | Passed |

These are automated CI results for the exact PR #5 source head that was subsequently merged into `main`. The matching installed-app WPF UI sandbox [run 47368053110](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053110) passed **14/14 scenarios** on an ephemeral GitHub-hosted Windows 11 VM. An earlier 9/9 run on commit `2da457a` used an older, smaller scenario set and was superseded before merge. The 14 scenarios cover install, first-run setup, patient create/search/edit, clinical-history save/reload, session, appointment, finance, authentication, backup, encrypted storage, and uninstall with data preservation. This does not complete the 38 manual clinic acceptance scenarios, nor upgrade/reinstall, clinic-device, printer, security, legal, or clinical review. The daily-backup scheduler operates only while the WPF application is running.

## Module verification status

| Area | Automated evidence | Still needed |
|---|---|---|
| SQLCipher startup | Native build and runtime tests pass | Dedicated desktop check of DB, WAL, SHM, journal, temp files |
| Patient and clinical record UI | Build / schema checks | Manual WPF create/edit/archive/history review |
| Session notes and versions | Repository implementation, relevant integration coverage | Full UI/version history workflow |
| Consent and evidence | SQLCipher integration test and DB constraints | Manual PDF/image evidence and withdrawal workflow |
| Assessment/prescription | Rule tests and schema checks | UI workflow, printing, history review |
| Appointments | Range/rule tests and schema checks | Manual calendar, overlap and reminders |
| Finance | SQLCipher-backed integration and rules | Manual receipt printing, actual printer, finance totals |
| Attachments | AES-GCM integrity and preview tests | Manual preview, memory cleanup, crash behavior |
| Backup and restore | SQLCipher-backed verification paths and clean-install restore tests | Full end-to-end failure injection and real Windows profile acceptance |
| Automatic daily backups | PR #5 CI passed: encrypted daily archive creation/verification and retention tests | Multi-day/timezone/failure acceptance; timer runs only while app is open |
| Installer | PR #5 CI passed: x64 build, install/uninstall smoke test, and program-file checks | Upgrade/reinstall on supported Windows environments; code signing |
| Language/theme/accessibility | Source implementation on `feat/v1-completion-no-actions`; not executed | Windows visual acceptance, Narrator, keyboard-only, contrast and DPI checks |
| PDF preview | Selectively ported to `feat/v1-completion-no-actions`; not built or runtime-verified | Windows PDF fixtures, page navigation, malformed/password-protected files, limits, memory behavior, and WPF acceptance |
| Finance CSV export | Aggregate-only bilingual source implementation on the completion branch; not executed | Validate totals, privacy boundary, UTF-8 BOM, localized headings, failure paths, and spreadsheet compatibility |
| Installer language and branding | Arabic/English Inno Setup metadata and multi-resolution icon connected in source | Compile on the pinned Inno Setup environment, install/upgrade/uninstall, verify icons and language selection |

## Required manual Windows acceptance (synthetic data only)

1. Install on a clean Windows x64 profile; complete first-run setup, password creation, and recovery-code confirmation.
2. Check wrong-password rejection, unlock, manual lock, and 10-minute idle lock across open/closed modal windows.
3. Confirm a missing/bad SQLCipher DLL causes a safe startup failure and no plaintext SQLite database is created.
4. With the published SQLCipher build, inspect DB, WAL, SHM, journal, temp files, backups, and attachment directory for unexpected plaintext. Include reboot and abrupt process termination.
5. Create, search, edit, archive and restore synthetic patient records; review stable file IDs and audit entries.
6. Create/revise session notes, histories, plans, assessments and prescriptions; confirm old versions remain unchanged.
7. Add PDF/PNG/JPG consent evidence, withdraw consent, and ensure evidence link/history remains retained.
8. Add PNG/JPG/WEBP/PDF attachments; verify only supported image formats are previewed, with no plaintext temp file and expected cleanup.
9. Test appointment conflict prevention, day/week/month boundaries, reminders while dialogs are open, and behavior while locked.
10. Record payments and expenses; filter inclusive date ranges; print a receipt to an actual device and Microsoft Print to PDF.
11. Create and verify backups; alter archive entries, hashes, and paths and ensure rejection.
12. Restore a same-install backup, verify patient and attachment records, inject a failure at each replacement phase, and ensure rollback.
13. Restore to a clean Windows user profile/device using only the recovery code; confirm key wrapping and recovery-code rotation.
14. Test daily auto-backup on successive local dates, retention boundary, corrupt backup handling, retry behavior, and note that the UI scheduler does not run while app is closed.
15. Install over a previous version, upgrade, uninstall, and reinstall; verify patient data under `%LOCALAPPDATA%\PsychiatricClinic` is not silently deleted.
16. Disconnect the network and repeat core workflows.
17. Review local file ACLs, BitLocker/device protection, crash dumps, clipboard, screen lock, and backup storage.
18. Complete independent security/privacy/legal review and clinic workflow acceptance.

No real patient information should be used before every release gate is completed and approved.


## Installed WPF UI sandbox on a separate GitHub-hosted Windows VM — passed

Workflow: .github/workflows/windows-ui-sandbox.yml  
Runner: windows-2025. GitHub provisions a fresh virtual machine for each job; the runner profile and synthetic clinic data are removed during cleanup. This is a disposable CI VM, not a dedicated clinic computer or a physical-device compatibility test.

The workflow builds the pinned SQLCipher native runtime, publishes the self-contained x64 application, compiles the Inno Setup installer, installs it in the runner, and drives the real WPF windows with Windows UI Automation. It covers:

- Installer launch and file presence.
- First-run password creation and recovery-code confirmation.
- Patient tab navigation and creation of one synthetic patient.
- Manual lock, rejection of a wrong password, correct unlock, and persistence of the synthetic patient.
- Presence of a non-empty automatic daily backup while the application is open.
- Database header and plaintext checks after shutdown.
- Uninstall of program files while checking that the separate user-data directory is preserved.

**Observed result from run #13:** 9 passed / 0 failed. The run was executed on a clean Windows 11 GitHub-hosted VM using synthetic data only. This does not prove behavior on every Windows version or actual clinic hardware.

The workflow writes a JSON report to the artifact named psychiatric-clinic-windows-ui-sandbox. Verified on source commit `b24b78ed5c94f854a846803461cc98aefadd2b70`: run 47368053110 completed successfully, and its report records 14 passed scenarios with `status: passed` and no failure. The older run 47356758787 on commit `2da457a` recorded 9 scenarios from the earlier script revision. A failed UI Automation interaction remains a failure to investigate, not a reason to mark the test as passed or skip the workflow.

This automated UI journey does not cover all clinical and administrative paths, actual printers, multi-day scheduling, failure injection at every restore phase, accessibility with assistive technologies, or the clinic's target hardware. Those remain manual acceptance tests.

## Current repair branches — tests intentionally not started

PR #9 (fix/portable-attachment-restore) was merged into `main` on 2026-12-16 as `f5fa78af3538baa9aee83418e04fac3ef4898762`. It includes portable attachment restore, attachment inventory/hash/size checks, manifest/database schema matching, staged schema migration, archived/paused patient guards, appointment/session state transitions, database status triggers, login throttling, backup UI write suspension, recovery-code verification, audit versioning, and SQLite sidecar cleanup during restore rollback. Source-only regression tests were added but were not executed; the owner instructed that no tests/builds/CI be run during this merge review.

PR #7 (feat/v1-product-completion) adds in-memory PDF preview and aggregate-only finance CSV export. Source-only tests cover invalid PDF payload rejection/plaintext-buffer clearing and CSV invariant formatting/date validation.

PR #9 is merged but runtime-unverified. PR #7 remains Draft, unmerged, and diverged from the updated `main` baseline; its changes require conflict/integration resolution before a merge decision. No tests/builds/CI are to be started during this review, per the owner's instruction.

## Full manual acceptance checklist

See docs/MANUAL_ACCEPTANCE_CHECKLIST_AR.md for 31 manual scenarios and six release gates, with expected results and sign-off requirements. Every case must record Pass, Fail, or Blocked and attach evidence that contains no personal health information.
