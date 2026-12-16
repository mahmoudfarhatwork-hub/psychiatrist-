# Third-party dependencies and notices

This document is a source-level notice guide. It is not a complete generated SBOM and is not legal approval for commercial redistribution. For the preliminary package/version/license analysis, see [DEPENDENCY_LICENSE_REVIEW.md](DEPENDENCY_LICENSE_REVIEW.md).

## Managed runtime packages

Direct runtime references found in the project files:

- `Microsoft.Data.Sqlite.Core` 10.0.15 — MIT.
- `SQLitePCLRaw.provider.dynamic_cdecl` 2.1.11 — Apache-2.0.
- `System.Security.Cryptography.ProtectedData` 10.0.15 — MIT.
- `SQLitePCLRaw.core` is an indirect dependency; the exact resolved version must be taken from the final NuGet restore graph rather than inferred from the direct package version.
- The self-contained .NET publish also redistributes .NET runtime components. Generate and include the file-level runtime notice inventory required for the exact SDK/publish output.

Do not treat the direct-reference list as a complete dependency graph. Generate an SPDX or CycloneDX SBOM from the exact final Release restore and publish outputs.

## Native runtime dependencies in the verified 0.5.4-preview artifact

The downloaded Windows x64 preview's `BUILD-METADATA.txt` records:

- SQLCipher Community Edition v4.21.0, upstream commit `367f8d64f4252a7c1dd478a56ebe4b31c66b1867`; preserve the bundled `SQLCIPHER-LICENSE.txt` (BSD-3-Clause).
- OpenSSL MSYS2 package `mingw-w64-ucrt-x86_64-openssl 4.1.1-2`, OpenSSL version 4.1.1; preserve `OPENSSL-APACHE-2.0.txt`.
- Windows x64/UCRT64 build output includes `sqlcipher.dll` and `libcrypto-4-x64.dll`, plus build metadata and notice files.

The OpenSSL version must be read from the build metadata for each artifact. Do not infer it solely from a DLL filename. OpenSSL 3.0 and later use Apache License 2.0; review the full notice shipped with the actual binary.

Other native DLLs discovered from the SQLCipher import table are copied into the distribution bundle; their exact package origin, version, hashes and license obligations must be included in the generated SBOM.

## Test-only packages

These are used by the test project and are not application features:

- `Microsoft.NET.Test.Sdk` 17.14.1 — MIT.
- `xunit` 2.9.3 — Apache-2.0; xUnit v2 is marked legacy/deprecated by NuGet and receives security fixes only. Plan any xUnit v3 migration separately and verify it independently.
- `xunit.runner.visualstudio` 3.1.5 — Apache-2.0.

## Build and installer tools

- Inno Setup compiles the per-user Windows installer in CI. Record the exact compiler version used for the final distribution and review its license obligations separately.
- MSYS2 UCRT64/GCC are build tools. Record exact MSYS2 package versions for each native build. Only the native DLLs actually copied into the app package are runtime payloads, but build-tool obligations must still be reviewed as applicable.
- CI actions are external build dependencies; pin trusted actions to immutable commit SHAs for a hardened production pipeline.

## Before commercial distribution

1. Restore the exact release commit on Windows and record every direct/transitive NuGet package, version, license expression, and hash.
2. Generate SPDX or CycloneDX SBOM for the actual published app and installer contents.
3. Enumerate every DLL in the installer/ZIP, identify its source package, version, hash, license, and notice.
4. Verify SQLCipher/OpenSSL notices correspond to the exact native files shipped.
5. Include the .NET self-contained runtime notice inventory.
6. Record Inno Setup and native build-toolchain versions.
7. Have a qualified reviewer approve redistribution obligations before commercial distribution.

Do not remove required notices or distribute private license codes. This document does not establish legal compliance or licensing approval.
