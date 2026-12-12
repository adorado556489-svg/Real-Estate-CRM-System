using Microsoft.AspNetCore.DataProtection;
using RealEstate.infrastructure.services.documents;

namespace RealEstate.api.Services;

/// <summary>
/// Encrypts and decrypts tenant document payloads using ASP.NET Core Data Protection
/// with a strict tenant-scoped purpose string.
/// </summary>
public sealed class DataProtectionDocumentPayloadProtector : IDocumentPayloadProtector
{
    private readonly IDataProtectionProvider _dataProtectionProvider;

    public DataProtectionDocumentPayloadProtector(IDataProtectionProvider dataProtectionProvider)
    {
        _dataProtectionProvider = dataProtectionProvider
            ?? throw new ArgumentNullException(nameof(dataProtectionProvider));
    }

    public byte[] Protect(string purpose, byte[] plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        ArgumentNullException.ThrowIfNull(plaintext);

        var protector = _dataProtectionProvider.CreateProtector(purpose);
        return protector.Protect(plaintext);
    }

    public byte[] Unprotect(string purpose, byte[] protectedPayload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        ArgumentNullException.ThrowIfNull(protectedPayload);

        var protector = _dataProtectionProvider.CreateProtector(purpose);
        return protector.Unprotect(protectedPayload);
    }
}
