namespace RealEstate.infrastructure.services.documents
{
    /// <summary>
    /// Abstraction for encrypting and decrypting tenant document payloads at rest
    /// within a tenant-scoped cryptographic purpose string.
    /// </summary>
    public interface IDocumentPayloadProtector
    {
        byte[] Protect(string purpose, byte[] plaintext);

        byte[] Unprotect(string purpose, byte[] protectedPayload);
    }
}
