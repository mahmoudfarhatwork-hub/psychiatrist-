using System.Security.Cryptography;

namespace Clinic.Infrastructure.Security;

public sealed class SecurityChangeResult
{
    public byte[] DatabaseKey { get; }
    public string RecoveryCode { get; }

    internal SecurityChangeResult(byte[] databaseKey, string recoveryCode)
    {
        DatabaseKey = databaseKey.ToArray();
        RecoveryCode = recoveryCode;
    }
}

/// <summary>
/// Holds a prepared security-state transition until the user confirms the one-time recovery code.
/// Sensitive key material is cleared when the pending change is disposed.
/// </summary>
public sealed class PendingSecurityChange : IDisposable
{
    private bool _disposed;
    private bool _committed;

    internal object OwnerToken { get; }
    internal string Purpose { get; }
    internal SecurityStateDocument State { get; }
    public SecurityChangeResult Result { get; }

    internal PendingSecurityChange(object ownerToken, string purpose, SecurityStateDocument state,
        byte[] databaseKey, string recoveryCode)
    {
        OwnerToken = ownerToken;
        Purpose = purpose;
        State = state;
        Result = new SecurityChangeResult(databaseKey, recoveryCode);
    }

    internal void EnsurePending()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_committed) throw new InvalidOperationException("This security change has already been committed.");
    }

    internal void MarkCommitted()
    {
        EnsurePending();
        _committed = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        CryptographicOperations.ZeroMemory(Result.DatabaseKey);
        _disposed = true;
    }
}
