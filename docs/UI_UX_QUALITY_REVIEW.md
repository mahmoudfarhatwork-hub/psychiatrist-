# UI, localization, theme, and accessibility review

**Review date:** 2026-12-17  
**Reviewed baselines:** `main` at `0bb42baf2c533a6e174abf4138644b7a42210376`; unmerged source branch `feat/v1-completion-no-actions` at latest review head `ca650a5170b17d35282143c7ab1047110f822e11`  
**Review type:** Static source inspection only. No build, test, or CI workflow was run.

## Executive status

The merged `main` baseline remains Arabic-first and lacks complete English, runtime language switching, a theme system, and app-wide accessibility. The unmerged `feat/v1-completion-no-actions` branch now contains source implementations for these requirements, but none have been built, run, or visually accepted. The branch is not a release-ready implementation until Windows verification succeeds.

The repository contains 19 WPF XAML files. A static scan found:

- 349 unique Arabic UI strings in XAML attributes.
- 255 unique Arabic string literals in the desktop C# source (some overlap with XAML).
- 169 explicit hexadecimal color literals across the XAML files.
- Zero `DynamicResource` references in the inspected XAML files.
- Two uses of `AutomationProperties` across the inspected XAML files.
- Three XAML `ToolTip` attributes.
- No explicit access-key or keyboard shortcut declarations found by the scan.

These are source counts, not a claim that every text element or control has been fully audited. WPF supplies some default keyboard and UI Automation behavior, but the current source does not show adequate app-wide accessibility labeling or an accessibility acceptance record.

## Additional source scan — current completion branch

The unmerged working branch now contains:

- 19 WPF windows (18 existing windows plus the PDF preview window).
- 472 XAML localization references and 619 Arabic/English phrase pairs; every scanned XAML key resolves to a translation pair.
- Arabic `ar-EG` and English `en-US` language selection on sign-in, first-run setup, and the main window; Arabic remains the fallback.
- Four theme choices: System, Light, Dark, and High Contrast. Semantic dynamic brush resources are applied to the windows, forms, grids, tabs, combo lists, calendar controls, focus indicators, and selected states. Windows High Contrast uses the active system color values.
- A custom UI Automation behavior that generates control names from nearby labels and data-grid column headers and refreshes generated names after a language change. Standard controls also receive visible focus styling and content-based names where appropriate.
- A multi-resolution application icon connected to the executable, all windows, and the installer.
- Language-aware print direction for the clinical summary, prescription, and finance receipt; Arabic/English CSV headings are also provided.

The counts above are static source-scan results, not coverage or runtime acceptance. The branch has not been compiled; contrast ratios, focus order, Narrator output, dynamic theme changes, zoom behavior, layout clipping, and printer output remain unverified.


## P0 — English and Arabic localization

Implement localization as a complete application-wide system, not as a translated dashboard only.

Required scope:
1. Support Arabic (Egypt) `ar-EG` and English (US) `en-US`.
2. Provide a language selector in application settings and persist the preference locally. The preference file must contain UI preferences only, never patient data, passwords, recovery keys, or clinical content.
3. Move all user-facing labels, buttons, tab headers, validation errors, confirmation dialogs, empty states, status labels, tooltips, and reports to resources. No new user-facing strings should be hard-coded in XAML or code-behind.
4. Change `FlowDirection` and `xml:lang` consistently for RTL/LTR. Keep phone numbers, identifiers, dates, numeric values, and other LTR data readable when embedded in Arabic text.
5. Format dates, times, numbers, and Egyptian-pound amounts using the selected culture. Do not translate stored database values or alter historical records when switching the UI language.
6. Apply a language change to every open window, including dialogs; verify dynamically generated messages and DataGrid headers as well as static XAML text.
7. Keep a documented fallback behavior when a resource key is missing. Missing translations must not show a blank control or a raw resource key.

Acceptance:
- Every screen and every validation/error/confirmation path is usable in both languages.
- No mixed Arabic/English labels except intentional technical identifiers.
- RTL and LTR layout do not clip, overlap, reverse date/number content incorrectly, or hide important controls.
- Switching the UI language does not modify persisted clinical data.

Microsoft WPF guidance: [WPF globalization and localization overview](https://learn.microsoft.com/dotnet/desktop/wpf/advanced/wpf-globalization-and-localization-overview), [resources in localizable WPF applications](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/how-to-use-resources-in-localizable-applications), and [.NET localization](https://learn.microsoft.com/en-us/dotnet/core/extensions/localization).

## P0 — Theme system

Replace fixed colors with semantic theme resources. Keep the palette centralized and use WPF dynamic resources so open windows can respond to theme changes.

Required modes:
- System (follow Windows preference).
- Light.
- Dark.
- Windows High Contrast / Contrast Themes.

Acceptance:
- All screens, dialogs, grids, forms, error messages, and preview windows use the same semantic palette.
- High Contrast uses system-aware colors; it must not be implemented as an arbitrary dark palette.
- Text contrast target is at least 4.5:1 for normal text and 3:1 for large text, following WCAG 2.2 AA guidance where applicable.
- Status is never conveyed by color alone; add text/icon/shape cues.
- Theme changes do not break focus indicators, selected rows, disabled controls, validation messages, or print layouts.
- Persist the selected preference locally and provide a safe fallback if the preference file is malformed.

References: [Microsoft contrast themes guidance](https://learn.microsoft.com/en-us/windows/apps/design/accessibility/high-contrast-themes), [Windows contrast settings](https://support.microsoft.com/en-us/accessibility/windows/change-color-contrast-in-windows), and [WCAG 2.2](https://www.w3.org/TR/wcag/).

## P0 — Accessibility

Create an app-wide accessibility baseline and verify it on Windows, rather than treating accessibility as a color palette.

Required improvements:
1. Add meaningful accessible names and help text to icon-only, custom, and otherwise unlabeled controls using WPF UI Automation properties.
2. Associate labels with input controls; ensure focus order is logical and visible.
3. Ensure every workflow can be completed using keyboard only, including dialogs, grids, calendar controls, backup/restore, and printing.
4. Add access keys for frequent actions where appropriate; preserve standard Enter/Escape behavior in dialogs.
5. Support Windows Contrast Themes and system text scaling. Do not use color as the only signal.
6. Keep focus visible and make interactive targets comfortably large.
7. Test Windows Narrator and a keyboard-only workflow. Record exceptions and remediation rather than marking accessibility complete from source inspection.

Microsoft guidance identifies programmatic access, keyboard navigation, and color/contrast as core accessibility pillars: [Develop accessible Windows apps](https://learn.microsoft.com/en-us/windows/apps/develop/accessibility).

## P1 — UI polish that does not add product features

- Consistent spacing, typography, control heights, dialog widths, and button hierarchy across all windows.
- Consistent empty, loading, success, warning, and failure states.
- Clear confirmation wording for destructive or irreversible actions.
- Prevent text clipping and horizontal overflow at 100%, 125%, 150%, and 200% display scaling.
- Verify the UI at 1280×720 as well as common 1080p displays; avoid fixed-size dialogs that cannot fit.
- Make table sorting, selection, and keyboard interaction predictable.
- Keep patient identifiers and clinical information out of generic error dialogs, diagnostic logs, notifications, and crash reports.
- Ensure print and PDF output is intentionally laid out and reviewed separately from the on-screen theme.

## P1 — Engineering and release quality

- Generate and review an SBOM and dependency/license inventory for every release.
- Digitally sign the installer and application binaries; publish the signer identity and verify signatures during release.
- Add a repeatable release checklist covering version, architecture, installer contents, upgrade path, uninstall behavior, data preservation, and SHA-256 release hashes.
- Treat nullable/compiler warnings and static analysis as tracked quality signals; do not silently suppress new warnings.
- Ensure logs are useful for support while redacting patient data, credentials, encryption keys, recovery codes, and attachment contents.
- Maintain a tested off-device backup and recovery procedure. A backup created on the same disk is not disaster recovery.
- Keep release claims factual: no clinical, legal, privacy, security, or regulatory compliance claim without the relevant independent approval.

## Recommended implementation order

1. Localization resources and a complete screen/string inventory.
2. Semantic theme resources and Windows High Contrast support.
3. Accessible names, keyboard/focus behavior, and screen-reader review.
4. DPI/resolution and visual consistency pass.
5. Automated and manual acceptance coverage for the above.
6. Independent security/privacy review and signed release packaging.

**Release rule:** do not mark English, themes, accessibility, or V1 readiness complete until the above acceptance items have evidence on the current commit. No real patient information should be entered in the development preview.
