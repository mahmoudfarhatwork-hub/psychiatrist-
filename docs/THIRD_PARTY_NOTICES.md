# Third-party dependencies and notices

This is a source-level inventory and notice guide. It is not yet a complete generated dependency-license report for a production release.

## Managed packages

- `Microsoft.Data.Sqlite.Core` 10.0.15.
- `SQLitePCLRaw.provider.dynamic_cdecl` 2.1.11.
- `System.Security.Cryptography.ProtectedData` 10.0.15.
- Other direct/transitive packages are resolved by the .NET restore graph. Generate a full SPDX or equivalent package and license report for the exact Release lock/restore output before a production release.

## Native dependencies

- SQLCipher Community Edition v4.21.0, from official upstream source commit `367f8d64f4252a7c1dd478a56ebe4b31c66b1867`, built on Windows x64/MSYS2 UCRT64. Preserve the bundled SQLCipher copyright, license and disclaimer file.
- OpenSSL native dependency built from the MSYS2 UCRT64 package. The current CI build metadata records OpenSSL package/version and the output includes the applicable Apache 2.0 notice file.
- Other native DLLs discovered from the SQLCipher import table are copied into the distribution bundle; they must remain alongside the executable.

## Distribution notes

- The self-contained ZIP includes the EXE, .NET runtime files, SQLCipher/OpenSSL DLLs, build metadata, and license notices.
- The release-hardening branch builds a per-user Inno Setup installer. The installer is not code-signed at this stage; Windows SmartScreen may show an unknown-publisher warning.
- Do not remove or rename native dependencies or license notices.
- No commercial SQLCipher license code is embedded in the repository.
- The CI build toolchain itself (MSYS2/Inno Setup) is not the same as the runtime payload. Review exact redistributed binary contents before release.

Before distributing a production application, generate a full managed and native dependency inventory from the exact Release artifact, review every notice and license, and make notices accessible to users. Do not commit private license codes, unverified native binaries, or patient data.
