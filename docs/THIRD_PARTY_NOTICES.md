# Third-party dependencies and notices

- Microsoft.Data.Sqlite.Core: Microsoft package; include the license notice associated with the exact restored package version.
- SQLitePCLRaw.bundle_zetetic: provider/bundle package; verify the exact NuGet license and dependency tree at restore time. The package reference by itself does not provide a commercial SQLCipher license or all native runtime files.
- SQLCipher for .NET / native runtime: official Zetetic SQLCipher packages for .NET require SQLCipher Commercial Edition or Enterprise licensing. No SQLCipher commercial license, native runtime binary, or redistribution rights are included in this source repository. Obtain and comply with the license and distribution terms directly from Zetetic.
- System.Security.Cryptography.ProtectedData: Microsoft package.

Before distributing a compiled application, generate a complete dependency and native-binary license report from the exact restored packages and runtime files. Do not redistribute a SQLCipher binary until the applicable license, attribution, binary notice, and source-distribution obligations have been reviewed.
