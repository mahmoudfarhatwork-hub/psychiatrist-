# Initial Windows installation guide

This guide applies to the development preview and uses synthetic data only.

## Before installing

- Use a dedicated Windows x64 test profile/device.
- Download the complete ZIP or the validated setup executable produced by the Windows workflow. Do not copy only `PsychiatricClinic.exe`; SQLCipher and OpenSSL native DLLs plus notice files must remain beside the application.
- Keep the recovery code in a separate secure location. Do not save it only on the same device as the app.

## ZIP-based launch

1. Extract the complete `PsychiatricClinic-Windows-x64-preview.zip` to a normal user-writable folder.
2. Open the published folder and run `PsychiatricClinic.exe`.
3. Complete first-run setup, choose a strong password, and save/confirm the recovery code.
4. Use only synthetic patient records during evaluation.

## Installer-based launch

The per-user Inno Setup installer is being added on the release-hardening branch. Use it only after the branch's Windows CI has produced and validated `PsychiatricClinic-Setup.exe`. The installer targets the current user's LocalAppData Programs folder and does not require administrator elevation. It is not code-signed in this development stage.

## Data location and uninstall

The application stores its clinic profile under:

`%LOCALAPPDATA%\PsychiatricClinic`

This is separate from the application installation folder. Do not manually delete it when troubleshooting; it contains the encrypted database, security state, recovery envelope, attachments, and backups. An uninstall should remove program files only, but verify data retention during the manual acceptance test before relying on that behavior.

## Backup

Manual encrypted backup is available in the backup screen. Store at least one verified copy on a separate, protected device/medium. The daily automatic backup implementation on the release-hardening branch only runs while the app is open and retains 30 days of app-managed backups after validation; it is not an off-device backup service.

## Important limitations

- This is a development preview, not a clinical release.
- Do not enter real patient information.
- A green Windows CI run is not a substitute for manual installation, restore, privacy, security, legal, and clinical review.
- The app is local and single-doctor; it is not a multi-user or cloud-sync deployment.
