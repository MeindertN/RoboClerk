using RoboClerk.Core.FileProviders;

namespace RoboClerk;

public sealed record CompiledTemplateEntry(string SourceDigest, string RendererType);
public sealed record CompiledTemplateSet(byte[] Bytes, IReadOnlyDictionary<string, CompiledTemplateEntry> Entries);
public sealed record TemplatePublication(string Path, string Digest, IReadOnlyList<string> Formats, int TemplateCount);

public interface ICompiledTemplateStore
{
    CompiledTemplateSet? Read(string format);
    TemplatePublication Publish();
}

internal sealed class TemplateManifest
{
    public int Schema { get; set; }
    public ManifestCompiler Compiler { get; set; } = new();
    public List<ManifestFormat> Formats { get; set; } = [];
}

internal sealed class ManifestCompiler
{
    public string Version { get; set; } = "";
    public string ExpressionOrder { get; set; } = "";
    public string CoreVersion { get; set; } = "";
    public string TargetFramework { get; set; } = "";
    public string BridgeContract { get; set; } = "";
    public string Options { get; set; } = "";
    public string[] References { get; set; } = [];
    public string Fingerprint { get; set; } = "";
}

internal sealed class ManifestFormat
{
    public string Format { get; set; } = "";
    public string Assembly { get; set; } = "";
    public string Digest { get; set; } = "";
    public List<ManifestTemplate> Templates { get; set; } = [];
}

internal sealed class ManifestTemplate
{
    public string Path { get; set; } = "";
    public string SourceDigest { get; set; } = "";
    public string RendererType { get; set; } = "";
}

/// <summary>
/// Local CLI input directories already contain executable project scripts. A server, external
/// provider or UNC deployment must pin the publisher's manifest digest outside the project.
/// </summary>
public interface ITemplatePublicationTrust
{
    bool IsTrusted(string manifestPath, string digest);
}

public sealed class TemplatePublicationTrust(IFileProviderPlugin files) : ITemplatePublicationTrust
{
    public bool IsTrusted(string manifestPath, string digest)
    {
        var pins = Environment.GetEnvironmentVariable("ROBOCLERK_TRUSTED_TEMPLATE_MANIFESTS");
        if (!string.IsNullOrWhiteSpace(pins))
            return pins.Split([';', ','], StringSplitOptions.TrimEntries).Contains(digest, StringComparer.OrdinalIgnoreCase);

        return files is LocalFileSystemPlugin &&
               !manifestPath.Contains("://", StringComparison.Ordinal) &&
               !files.GetFullPath(manifestPath).Replace('\\', '/').StartsWith("//", StringComparison.Ordinal);
    }
}
