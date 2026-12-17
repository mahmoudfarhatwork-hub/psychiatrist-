# Arabic and English localization — implementation notes

**Current branch:** `feat/v1-completion-no-actions` (based on `feat/bilingual-localization`, which was based on current `main`)  
**Base:** `main`  
**Status:** Source implementation is present on the unmerged completion branch; build/runtime validation has not been run. No PR was opened and no GitHub Actions were started.

## Scope

- Languages: Arabic (Egypt) `ar-EG` and English (United States) `en-US`.
- Arabic remains the default language for existing installations and for installations without a valid language preference.
- Language selection is available on the sign-in window, first-run setup window, and main window.
- The selected language is saved with the UI theme as a UI-only preference under the current Windows user's LocalAppData folder. This preference file does not contain patient records, credentials, recovery keys, or clinical information.
- All 19 WPF windows (18 original windows plus the new PDF preview window) have localized display text and bind their layout direction to the selected language.
- User-facing code-behind messages, validation feedback, backup/restore status, and report labels use the same localization catalog.
- Culture is updated for date, time, and numeric formatting.
- Status and payment-method values are translated for display in grids and reports; stored values remain unchanged.

## Related UI implementation on the same working branch

- Four appearance modes are available in source: System, Light, Dark, and High Contrast. Theme selection is available on sign-in, first-run setup, and the main window, and shares the local UI-preference file with the language choice.
- Window backgrounds and common controls use semantic dynamic brushes. Windows High Contrast uses Windows system colors when the OS high-contrast setting is enabled.
- Printed clinical summaries, prescriptions, and finance receipts use the selected RTL/LTR direction.
- The aggregate finance CSV uses Arabic or English column headings based on the selected language while keeping dates and numeric amounts invariant.
- The PDF preview window is localized and supports the selected language direction.

Static source scan on the branch recorded 472 localized XAML references and 619 Arabic/English phrase pairs, with all scanned XAML references resolving. These are static counts only; no visual, Windows, printer, or accessibility runtime result is claimed.

## Data preservation

Localization must never rewrite stored patient or clinic data. In particular:
- Patient sex and preferred-contact choices retain the existing stored Arabic values.
- Session types retain their existing stored Arabic values.
- Appointment/session/diagnosis/medication/treatment/goal/consent/payment status and method tokens remain invariant; only their displayed labels are translated.
- User-entered names, notes, diagnoses, medications, instructions, template text, and custom-field values are never translated automatically.
- Switching languages only changes the UI preference and UI presentation.

## Manual acceptance checklist

Run these checks on a disposable Windows profile using synthetic data only:

1. Start with no preference file. Confirm Arabic is selected by default.
2. Change to English on sign-in, restart the application, and confirm English remains selected.
3. Change back to Arabic from the main window, restart, and confirm Arabic remains selected.
4. Verify every window: sign-in, first-run setup, recovery, dashboard, patients, clinical record, assessments, prescriptions, custom fields, sessions, session history, appointments, calendar, finance, attachment preview, backup/restore, and recovery prompts.
5. Check all validation messages, confirmation dialogs, success/failure statuses, and empty states in both languages.
6. Confirm RTL in Arabic and LTR in English. Check embedded phone numbers, file names, record numbers, GUIDs, dates, and amounts remain readable.
7. Confirm culture-aware date/time and numeric formatting in both languages.
8. Print a clinical summary, prescription, and payment receipt in both languages.
9. Verify status labels in patient/session/appointment/clinical/finance grids in both languages.
10. Create/edit a patient and session in each language. Confirm switching language does not alter saved patient, contact, sex, session-type, status, payment-method, diagnosis, or clinical-note values.
11. Check at 100%, 125%, 150%, and 200% display scaling and at 1280×720 and 1920×1080 resolutions.
12. Inspect the LocalAppData preference file. It must contain only the language and theme preferences, with no patient or security data.

## Validation status

- Static resource-key scan: all 472 scanned localized XAML references across the 19 windows resolve to one of 619 Arabic/English phrase pairs.
- Static code scan: all user-facing Arabic literals in the desktop code-behind are passed through the localization layer; canonical persisted-value literals are intentionally retained where needed.
- Static translation-pair scan: format placeholders in Arabic and English pairs match.
- No .NET build, tests, installer compile, PDF runtime checks, or CI workflows were run. The branch has not been built or visually accepted.
- Do not use real patient records until the current branch is built, tested, visually accepted, and the repository's independent security/privacy/clinical release gates are closed.
