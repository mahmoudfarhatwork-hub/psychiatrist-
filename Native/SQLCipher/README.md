# SQLCipher Community Edition — Windows x64

The application uses a native SQLCipher Community Edition build created from the official source repository. The app must fail closed if this native runtime is missing or if its encryption probe fails. Plain SQLite is not an allowed fallback.

## Pinned native build

- Upstream repository: https://github.com/sqlcipher/sqlcipher
- Source tag: v4.21.0
- Pinned source commit: 367f8d64f4252a7c1dd478a56ebe4b31c66b1867
- Build target: Windows x64, MSYS2 UCRT64
- Crypto library: OpenSSL from the UCRT64 package repository
- Codec: SQLCipher Community Edition with SQLITE_HAS_CODEC and temporary-store protections
- Dynamic provider: SQLitePCLRaw.provider.dynamic_cdecl 2.1.11

The reproducible build script is `Community/build-msys2.sh`. Windows CI builds the native library from the pinned upstream source and verifies the expected DLL export before .NET compilation.

## Native distribution

The build output in `Community/win-x64` includes:
- `sqlcipher.dll`
- Required non-system native dependencies discovered from the DLL import table
- SQLCipher license text
- OpenSSL Apache 2.0 license text
- Build metadata identifying upstream commit and toolchain

The publish step copies the native runtime next to the application binaries and verifies that the SQLCipher DLL and license files are present.

## Community Edition licensing

This build uses the SQLCipher Community Edition source, not the vendor's commercial .NET package. SQLCipher Community Edition is distributed under a BSD-style license. Preserve its copyright, license, and disclaimer text in user-accessible distribution materials. OpenSSL is separately licensed; the exact license notice for the built OpenSSL dependency is included with the native output.

Before distributing a production application, generate and review a complete license inventory for all managed packages, transitive packages, native binaries, and system dependencies. Do not remove any required notice.

## Runtime gate

The app loads `sqlcipher.dll` through SQLitePCLRaw's dynamic Cdecl provider before creating any `Microsoft.Data.Sqlite` connection. It runs a keyed in-memory database test and requires a non-empty `PRAGMA cipher_version`; it also runs `PRAGMA cipher_integrity_check`. The database layer repeats the provider/version check before opening the clinic database. A plain SQLite library is rejected.

The Windows CI must pass tests for:
1. SQLCipher version detection.
2. Creation of an encrypted database whose header is not a plaintext SQLite header.
3. Failure to open/verify with a wrong key.
4. Missing native library failure before creating a clinic DB.
5. Encrypted backup and clean-install restore on a new Windows profile.

## Manual acceptance still required

CI is not a substitute for desktop acceptance. Before real patient data is considered:
- Install and launch on a clean Windows 10/11 x64 machine.
- Check database, WAL/SHM/journal, temp files, backup, and attachment storage.
- Reboot, login, idle lock, manual lock, and restore.
- Test interrupted backup/restore and file permissions.
- Review encryption configuration and key lifecycle independently.
- Use synthetic data only.

A successful CI run is necessary but does not certify clinical or legal readiness.
