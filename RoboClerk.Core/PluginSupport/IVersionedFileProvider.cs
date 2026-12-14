namespace RoboClerk;

/// <summary>Optional provider capability. A null version requires byte-for-byte verification.</summary>
public interface IVersionedFileProvider
{
    Task<string?> GetVersionAsync(string path, CancellationToken cancellationToken);

    Task<byte[]> ReadBytesAsync(string path, CancellationToken cancellationToken);
}
