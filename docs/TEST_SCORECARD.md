# Test and pull-request scorecard

**Review date:** 2026-12-17  
**Application-code baseline reviewed:** `0bb42baf2c533a6e174abf4138644b7a42210376` (subsequent commits through `6ef19618693273c98fb2f88832084e4f2febdb6f` only updated documentation).  
**Method:** GitHub metadata and static source inspection. No tests, builds, or CI workflows were executed for this review.

## Current test inventory — main



Static inspection of the current `main` source found:

| Measure | Current evidence |
|---|---:|
| Test source files | 19 |
| `[Fact]` / `[Theory]` declarations | 56 |
| Post-PR #9 automated result on current main | No successful run found |
| Current-main verification completion | **0% evidenced** |
| Manual acceptance scenarios on main | 0/31 recorded as passed |
| External release gates | 0/6 recorded as closed |

The 56 declarations indicate that test code exists; they do **not** measure line coverage, branch coverage, or test effectiveness. No current code-coverage report was found. A percentage for code coverage cannot be calculated honestly from the available evidence.

## Working branch inventory — not merged or executed

Branch: `feat/v1-completion-no-actions`

- Source test files: **22** (19 existing plus PDF, CSV, and localization-catalog source-test files).
- `[Fact]` / `[Theory]` declarations: **63** (56 existing plus seven new declarations).
- Tests executed on this branch: **0**.
- Windows build, PDF rendering, installer build, and runtime verification: **not run**.
- GitHub Actions: **not started**; no PR has been opened for this branch.
- Manual acceptance checklist: **0/38** recorded as passed on this branch.
- External release gates: **0/6** recorded as closed.

The additional seven test declarations are source code only. Counts do not establish pass rate, code coverage, or test effectiveness. The branch adds bilingual language switching, system/light/dark/high-contrast themes, accessibility-name behavior, in-memory PDF preview, aggregate-only CSV export, localized printed documents, Arabic/English installer metadata, and source-only localization-catalog integrity checks. All require Windows validation before merge.

## Historical verification — do not apply to current main

PR #5's exact merged head, `b24b78ed5c94f854a846803461cc98aefadd2b70`, had the following recorded results before PR #9:

| Check | Historical result |
|---|---:|
| .NET tests | 54/54 passed |
| WPF UI sandbox | 14/14 passed |
| SQLCipher native build | Passed |
| Release build / x64 publish | Passed |
| Installer build and install/uninstall smoke checks | Passed |
| User data preserved after uninstall | Passed |

These results are valid evidence for that exact earlier commit only. PR #9 subsequently changed backup/restore, attachment integrity, schema migration, authentication throttling, appointment/session state rules, and rollback behavior. PR #9 was merged on 2026-12-16 after static review only, with no tests/builds/CI at the owner's instruction. Thus the earlier PR #5 results do not verify the current post-PR #9 code.

## Assessment percentages

Percentages below intentionally distinguish source presence from executed verification.

- **Historical PR #5 verification: 100% of its recorded 54 .NET tests and 14 UI sandbox scenarios passed.** This is not a current-main score.
- **Current-main automated verification after PR #9: 0% evidenced.** No successful test/build result is attached to the current main head.
- **Manual acceptance on current main: 0/31 = 0% recorded complete.**
- **Manual acceptance on the working branch: 0/38 = 0% recorded complete.**
- **Independent release gates: 0/6 = 0% recorded closed.**
- **Test-suite design breadth: approximately 65/100 (static estimate only).** Coverage exists for repository workflows, database/schema behavior, backup and restore, SQLCipher runtime behavior, appointment/assessment/prescription rules, finance, consent, custom fields, and login throttling. Gaps remain in full UI behavior, post-PR #9 regression execution, runtime language/theme/accessibility acceptance, PDF/CSV integration, real printer/device acceptance, upgrades, and failure injection on clinic hardware.

The 65/100 figure is a qualitative review estimate, not a measured coverage percentage or a claim that 65% of code is tested.

## Pull-request status

GitHub reports 8 pull requests in this repository:

| Status | Count | Share |
|---|---:|---:|
| Merged | 6 | 75% |
| Open | 1 | 12.5% |
| Closed without merge | 1 | 12.5% |
| Total | 8 | 100% |

The sole open PR is [PR #7 — PDF preview and finance CSV export](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/pull/7). It remains Draft. Its head is 53 commits ahead and 135 commits behind current `main`, with merge base `813b0642ba5d774ae7bbdb0e58e8e6b3566396e2`. It must be reconciled onto current main and statically reviewed before merge. Its PDF/CSV tests have not been executed; its latest recorded Windows workflow attempts ended before useful verification was produced.

## Required next verification phase

After explicit authorization to run tests/builds:

1. Reconcile PR #7 onto current main, then run Windows restore/build/test and PDF/CSV runtime tests.
2. Run all current-main .NET tests and Windows UI acceptance on the exact release candidate commit.
3. Add automated tests for localization fallback, language switching, theme switching, high contrast, and accessibility properties.
4. Complete all 38 manual scenarios in the current working branch and record evidence for each.
5. Close all 6 independent release gates with named reviewers and documented outcomes.
6. Generate line/branch coverage from the exact candidate build. Set a target only after observing a reliable baseline; do not fabricate coverage from test counts.

No test, build, or CI job should be triggered until the owner authorizes that phase.
