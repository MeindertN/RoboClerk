using System.Security.Cryptography;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services.Projects;

/// <summary>Only the current lease can start a calculation. Bind nested Excel reads to the exact bytes used.</summary>
internal sealed class CalculationFiles(IConfiguration configuration, IFileProviderPlugin files)
{
    private Dictionary<string, byte[]>? snapshots;

    public void Begin() => snapshots = new(StringComparer.Ordinal);
    public void End() => snapshots = null;

    public Stream? Open(string relativePath)
    {
        if (snapshots == null)
            return null;
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Contains(':') ||
            relativePath.StartsWith('/') || relativePath.StartsWith('\\') ||
            relativePath.Replace('\\', '/').Split('/').Contains(".."))
            throw new ArgumentException("A template input must be a relative file inside the project.");
        if (!snapshots.TryGetValue(relativePath, out var bytes))
        {
            bytes = files.ReadAllBytes(files.Combine(configuration.TemplateDir, relativePath));
            snapshots.Add(relativePath, bytes);
        }
        return new MemoryStream(bytes, false);
    }

    public static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public async Task<string?> FindChangedAsync(List<Models.SavedInput> inputs, CancellationToken token)
    {
        foreach (var (name, original) in snapshots!)
        {
            token.ThrowIfCancellationRequested();
            var path = files.Combine(configuration.TemplateDir, name);
            try
            {
                var current = files is IVersionedFileProvider provider
                    ? await provider.ReadBytesAsync(path, token)
                    : files.ReadAllBytes(path);
                if (!current.AsSpan().SequenceEqual(original))
                    return name;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                NLog.LogManager.GetCurrentClassLogger().Warn(ex, "Could not recheck template input {Name}", name);
                return name;
            }
            inputs.Add(new("file:" + name, Digest(original)));
        }
        return null;
    }
}
