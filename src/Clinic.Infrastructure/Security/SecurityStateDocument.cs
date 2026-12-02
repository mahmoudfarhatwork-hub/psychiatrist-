namespace Clinic.Infrastructure.Security;

internal sealed class SecurityStateDocument
{
    public int Version { get; set; } = 1;
    public int PasswordIterations { get; set; }
    public string PasswordSalt { get; set; } = string.Empty;
    public string PasswordVerifier { get; set; } = string.Empty;
    public string ProtectedDatabaseKey { get; set; } = string.Empty;
    public RecoveryEnvelopeDocument RecoveryEnvelope { get; set; } = new();
}

internal sealed class RecoveryEnvelopeDocument
{
    public int Version { get; set; } = 1;
    public int Iterations { get; set; }
    public string Salt { get; set; } = string.Empty;
    public string Nonce { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public string Ciphertext { get; set; } = string.Empty;
}
