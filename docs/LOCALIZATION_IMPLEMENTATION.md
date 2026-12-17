# Arabic and English localization — implementation notes

**Branch:** `feat/bilingual-localization`  
**Base:** `main`  
**Status:** Source implementation prepared; build/runtime validation has not been run.

## Scope

- Languages: Arabic (Egypt) `ar-EG` and English (United States) `en-US`.
- Arabic remains the default language for existing installations and for installations without a valid language preference.
- Language selection is available on the sign-in window, first-run setup window, and main window.
- The selected language is saved as a UI-only preference under the current Windows user's LocalAppData folder. This preference file does not contain patient records, credentials, recovery keys, or clinical information.
- All 18 WPF windows have localized display text and bind their layout direction to the selected language.
- User-facing code-behind messages, validation feedback, backup/restore status, and report labels use the same localization catalog.
- Culture is updated for date, time, and numeric formatting.
- Status and payment-method values are translated for display in grids and reports; stored values remain unchanged.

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
12. Inspect the LocalAppData preference file. It must contain only the language preference.

## Validation status

- Static resource-key scan: every localized XAML binding in the 18 window files resolves to a catalog key.
- Static code scan: all user-facing Arabic literals in the desktop code-behind are passed through the localization layer; canonical persisted-value literals are intentionally retained where needed.
- Static translation-pair scan: format placeholders in Arabic and English pairs match.
- No .NET build, tests, or CI workflows were run. No runtime or visual acceptance result is claimed.
- Do not use real patient records until the current branch is built, tested, visually accepted, and the repository's independent security/privacy/clinical release gates are closed.
