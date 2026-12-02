# Third-party dependencies and notices

This file records source-level package references and the native SQLCipher build. It is not a complete generated license report for a final distributable.

- `Microsoft.Data.Sqlite.Core` 10.0.15: Microsoft package. Include the license notice for the exact restored package and all transitive dependencies.
- `SQLitePCLRaw.provider.dynamic_cdecl` 2.1.11: SQLitePCLRaw dynamic native provider. It supplies the managed provider bridge; it does not ship the SQLCipher native library.
- SQLCipher Community Edition v4.21.0 (official source commit `367f8d64f4252a7c1dd478a56ebe4b31c66b1867`): built in Windows CI from the official upstream repository. Preserve the bundled SQLCipher copyright, license, and disclaimer text.
- OpenSSL UCRT64 native dependency: bundled with its applicable license notice; build metadata identifies package and version. Review the exact dependency inventory before every production release.
- `System.Security.Cryptography.ProtectedData` 10.0.15: Microsoft package. Include its license notice and transitive dependencies.

The older SQLCipher Zetetic commercial bundle is no longer selected. The deprecated public `bundle_e_sqlcipher` route is not used.

Before distributing a production application, generate a complete dependency and binary license report from exact restored packages and native DLLs. Place required notices in a user-accessible About/Licenses view and in the distribution folder. Do not commit commercial license codes, unverified native binaries, or patient data.
