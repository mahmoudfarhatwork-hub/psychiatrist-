# SQLCipher Windows runtime and licensing gate

The application is deliberately fail-closed: it will not create or open an ordinary, unencrypted SQLite database.

## Important licensing requirement

The official Zetetic SQLCipher packages for .NET are offered under SQLCipher Commercial Edition / Enterprise licensing. This repository does **not** include a commercial license, native SQLCipher binaries, or a right to redistribute them. A valid license appropriate to the application and distribution model must be obtained directly from Zetetic before a usable licensed runtime can be provisioned.

Do not assume that an old third-party `e_sqlcipher` NuGet package, `SQLitePCLRaw.bundle_zetetic` reference, or a standard `sqlite3.dll` grants a commercial SQLCipher runtime or license. The package reference is only provider glue; the correctly licensed native runtime and distribution terms must also be satisfied.

## Provide the license at first launch

In PowerShell, set the process-scoped environment variable before starting the app:

```powershell
$env:PSYCHIATRIC_CLINIC_SQLCIPHER_LICENSE = Read-Host "SQLCipher license code"
.\scripts\Run-Dev.ps1
```

The application imports the value, protects it with Windows DPAPI for the current Windows user, hides the protected file, and clears the process environment variable. This is a local convenience for the development build; the license string is not bundled in source code. The actual license terms still govern installation and redistribution.

## Native runtime

Obtain and stage the official Windows x64 SQLCipher native runtime under Zetetic's current deployment instructions and license. The expected provider library name is `sqlcipher.dll`; the exact native package and required sidecar files must match the selected official provider/runtime release.

Do not place a standard SQLite `sqlite3.dll` here or rename an unrelated DLL.

At startup, the application applies `PRAGMA cipher_license` on an in-memory connection, requires `PRAGMA cipher_version` to return a SQLCipher version, and refuses to proceed if the commercial license or native runtime is unavailable.

## Required runtime verification

On Windows, create a synthetic test database, close it, inspect the file header, verify it cannot be opened without the database key, and check database, WAL/journal, backup, and restore behavior. Do not test with actual patient records.
