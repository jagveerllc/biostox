namespace Biostox.Infrastructure.Intelligence;

/// <summary>The result is committed with the edit. No free text, account IDs or original values are retained.</summary>
public sealed class CurationReceipt
{
    private CurationReceipt() { }

    public CurationReceipt(Guid id, string fingerprint, string revision)
    {
        Id = id;
        Fingerprint = fingerprint;
        Revision = revision;
    }

    public Guid Id { get; private set; }
    public string Fingerprint { get; private set; } = "";
    public string Revision { get; private set; } = "";
}
