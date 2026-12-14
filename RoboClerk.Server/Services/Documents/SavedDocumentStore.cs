using RoboClerk.Core.Configuration;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Projects;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services.Documents;

/// <summary>Immutable Word inputs for one loaded project. The caller holds the project lease.</summary>
internal sealed class SavedDocumentStore(IConfiguration configuration, IFileProviderPlugin files)
{
    internal sealed record Snapshot(string Id, string Path, string Version, WordControlInput[] Controls);
    private readonly Dictionary<string, Snapshot> verified = new();
    private readonly IVersionedFileProvider? versions = files as IVersionedFileProvider;

    public void Clear() => verified.Clear();

    public async Task<Snapshot> ReadAsync(DocumentConfig document, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var id = document.RoboClerkID;
        var path = files.Combine(configuration.TemplateDir, document.DocumentTemplate);
        var version = versions == null ? null : await versions.GetVersionAsync(path, token);
        if (verified.TryGetValue(id, out var cached) && cached.Version == version)
            return cached;
        var bytes = await ReadBytesAsync(path, token);
        version ??= CalculationFiles.Digest(bytes);
        if (cached?.Version == version)
            return cached;

        var controls = WordSnapshotReader.Read(bytes, configuration, token);
        return new(id, path, version, controls);
    }

    // Check the whole set after the calculation, even if all inputs were available in memory.
    public async Task<string?> FindChangedAsync(IEnumerable<Snapshot> snapshots, CancellationToken token)
    {
        foreach (var snapshot in snapshots)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var version = versions == null ? null : await versions.GetVersionAsync(snapshot.Path, token);
                version ??= CalculationFiles.Digest(await ReadBytesAsync(snapshot.Path, token));
                if (version != snapshot.Version)
                    return snapshot.Id;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                NLog.LogManager.GetCurrentClassLogger().Warn(ex, "Could not recheck saved document {Id}", snapshot.Id);
                return snapshot.Id;
            }
        }
        return null;
    }

    public void Publish(IEnumerable<Snapshot> snapshots)
    {
        foreach (var snapshot in snapshots)
            verified[snapshot.Id] = snapshot;
    }

    private Task<byte[]> ReadBytesAsync(string path, CancellationToken token) => versions != null
        ? versions.ReadBytesAsync(path, token)
        : Task.FromResult(files.ReadAllBytes(path));
}
