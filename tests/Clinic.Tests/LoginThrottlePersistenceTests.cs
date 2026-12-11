using System.Security.Cryptography;
using Clinic.Infrastructure.Data;
using Clinic.Infrastructure.Security;
using Xunit;

namespace Clinic.Tests;

public sealed class LoginThrottlePersistenceTests
{
    [Fact]
    public void FailedLoginLockoutSurvivesSecurityServiceRecreation()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClinicLoginThrottle", Guid.NewGuid().ToString("N"));
        byte[]? databaseKey = null;
        try
        {
            var paths = new ClinicPaths(root);
            var security = new SecurityBootstrap(paths);
            using (var setup = security.PrepareFirstRun("Clinic-Login-Throttle-Password-2026"))
            {
                databaseKey = setup.Result.DatabaseKey.ToArray();
                security.CommitFirstRun(setup);
            }

            Assert.Throws<UnauthorizedAccessException>(() =>
                security.VerifyAndUnlock("Definitely-Wrong-Password-2026"));
            Assert.True(security.GetLoginLockoutRemaining() > TimeSpan.Zero);

            var restartedSecurity = new SecurityBootstrap(paths);
            Assert.True(restartedSecurity.GetLoginLockoutRemaining() > TimeSpan.Zero);
        }
        finally
        {
            if (databaseKey is not null)
                CryptographicOperations.ZeroMemory(databaseKey);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
