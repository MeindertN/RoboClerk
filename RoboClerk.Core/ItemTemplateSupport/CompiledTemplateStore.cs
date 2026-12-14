using NLog;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.FileProviders;
using System.Security.Cryptography;
using System.Text;
using Tomlyn;

namespace RoboClerk;

public sealed class CompiledTemplateStore(IConfiguration configuration, IFileProviderPlugin files,
    IItemTemplateCompiler compiler, ITemplatePublicationTrust trust) : ICompiledTemplateStore
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private const int Schema = 1;
    private const string CompiledDirectory = "ItemTemplates/.compiled";
    private string ManifestPath => files.Combine(configuration.TemplateDir, CompiledDirectory, "manifest.toml");

    private ManifestCompiler Compatibility() => new()
    {
        Version = ItemTemplateCompiler.CompilerVersion,
        ExpressionOrder = ItemTemplateCompiler.ExpressionOrder,
        CoreVersion = ItemTemplateCompiler.CoreVersion,
        TargetFramework = ItemTemplateCompiler.TargetFramework,
        BridgeContract = ItemTemplateCompiler.BridgeContract,
        Options = ItemTemplateCompiler.CompilerOptions,
        References = ItemTemplateCompiler.References,
        Fingerprint = compiler.Fingerprint
    };

    public CompiledTemplateSet? Read(string format)
    {
        try
        {
            var bytes = ItemTemplatePaths.OptionalBytes(files, ManifestPath);
            if (bytes == null)
            {
                logger.Info("No precompiled item templates at {Manifest}. Using source.", ManifestPath);
                return null;
            }
            var digest = ItemTemplateCompiler.Digest(bytes);
            if (!trust.IsTrusted(ManifestPath, digest))
                throw new InvalidDataException("The host has not trusted this item template publication.");

            return ReadFormat(bytes, format);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.Warn("Ignoring compiled {Format} templates. {Reason} Using source. Rebuild with --precompile-templates.",
                format, error.Message);
            return null;
        }
    }

    private CompiledTemplateSet ReadFormat(byte[] manifestBytes, string format)
    {
        var manifest = TomlSerializer.Deserialize<TemplateManifest>(Encoding.UTF8.GetString(manifestBytes))
            ?? throw new InvalidDataException("Missing manifest.");
        var expected = Compatibility();
        var actual = manifest.Compiler;
        if (manifest.Schema != Schema || actual.Version != expected.Version ||
            actual.ExpressionOrder != expected.ExpressionOrder || actual.CoreVersion != expected.CoreVersion ||
            actual.TargetFramework != expected.TargetFramework || actual.BridgeContract != expected.BridgeContract ||
            actual.Options != expected.Options || !actual.References.SequenceEqual(expected.References) ||
            actual.Fingerprint != expected.Fingerprint)
            throw new InvalidDataException("Incompatible item template manifest, references or expression order.");

        var group = manifest.Formats.SingleOrDefault(f => f.Format == format)
            ?? throw new InvalidDataException($"Manifest has no assembly for {format}.");
        var parts = group.Assembly.Split('/');
        if (parts.Length != 2 || parts[0].Length != 32 || !parts[0].All(char.IsAsciiHexDigit) ||
            parts[1] != format + ".dll" || !ItemTemplatePaths.Formats.Contains(format))
            throw new InvalidDataException($"Invalid relative assembly path for {format}.");

        var bytes = files.ReadAllBytes(files.Combine(configuration.TemplateDir, CompiledDirectory, group.Assembly));
        if (ItemTemplateCompiler.Digest(bytes) != group.Digest)
            throw new InvalidDataException($"Assembly digest mismatch for {format}.");
        var entries = group.Templates.ToDictionary(t => t.Path, t => new CompiledTemplateEntry(t.SourceDigest, t.RendererType),
            StringComparer.Ordinal);
        return new CompiledTemplateSet(bytes, entries);
    }

    public TemplatePublication Publish()
    {
        if (files is not LocalFileSystemPlugin)
            throw new NotSupportedException("Atomic publication requires a local project. Precompile a local copy, then publish the files and switch the manifest last.");

        var sources = Discover();
        if (sources.Count == 0)
            throw new InvalidOperationException($"No item templates found under {configuration.TemplateDir}.");

        var manifest = new TemplateManifest { Schema = Schema, Compiler = Compatibility() };
        var generation = RandomNumberGenerator.GetHexString(32);
        var staged = new Dictionary<string, byte[]>();
        foreach (var format in sources)
        {
            var assembly = compiler.Compile(format.Value.ToDictionary(x => x.Key, x => ItemTemplatePaths.Decode(x.Value)));
            var group = new ManifestFormat
            {
                Format = format.Key,
                Assembly = $"{generation}/{format.Key}.dll",
                Digest = ItemTemplateCompiler.Digest(assembly.Bytes),
                Templates = format.Value.Select(x => new ManifestTemplate
                {
                    Path = x.Key,
                    SourceDigest = ItemTemplateCompiler.Digest(x.Value),
                    RendererType = assembly.RendererTypes[x.Key]
                }).ToList()
            };
            manifest.Formats.Add(group);
            staged.Add(group.Assembly, assembly.Bytes);
        }

        var directory = files.Combine(configuration.TemplateDir, CompiledDirectory, generation);
        files.CreateDirectory(directory);
        foreach (var pair in staged)
            files.WriteAllBytes(files.Combine(configuration.TemplateDir, CompiledDirectory, pair.Key), pair.Value);
        var pending = files.Combine(directory, "pending.toml");
        var encoded = Encoding.UTF8.GetBytes(TomlSerializer.Serialize(manifest));
        files.WriteAllBytes(pending, encoded);
        if (!files.ReadAllBytes(pending).AsSpan().SequenceEqual(encoded))
            throw new IOException("The pending manifest failed verification.");

        // Verify the exact staged bytes, including the exported method on every class. No script runs here.
        var context = new TemplateLoadContext();
        try
        {
            foreach (var group in manifest.Formats)
            {
                var set = ReadFormat(encoded, group.Format);
                var assembly = context.Load(set.Bytes);
                foreach (var entry in group.Templates)
                {
                    if (set.Entries[entry.Path] != new CompiledTemplateEntry(entry.SourceDigest, ItemTemplateCompiler.TypeName(entry.Path)))
                        throw new InvalidDataException($"Invalid renderer entry for {entry.Path}.");
                    TemplateLoadContext.Bind(assembly, entry.RendererType, ItemTemplateEngine.Precompiled);
                }
            }
        }
        finally
        {
            context.Unload();
        }

        var current = Discover();
        if (current.Count != sources.Count || sources.Any(group =>
            !current.TryGetValue(group.Key, out var filesNow) || group.Value.Count != filesNow.Count ||
            group.Value.Any(x => !filesNow.TryGetValue(x.Key, out var bytes) || !x.Value.AsSpan().SequenceEqual(bytes))))
            throw new IOException("Item template sources changed during compilation. The active manifest was left unchanged.");

        // Same-volume rename is the only publication point. Existing generations stay immutable.
        files.MoveFile(pending, ManifestPath, overwrite: true);
        return new TemplatePublication(ManifestPath, ItemTemplateCompiler.Digest(encoded),
            sources.Keys.ToArray(), sources.Sum(x => x.Value.Count));
    }

    private Dictionary<string, Dictionary<string, byte[]>> Discover()
    {
        var groups = new Dictionary<string, Dictionary<string, byte[]>>();
        foreach (var format in ItemTemplatePaths.Formats)
        {
            var directory = files.Combine(configuration.TemplateDir, "ItemTemplates", format);
            if (!files.DirectoryExists(directory))
                continue;
            var sources = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var file in files.GetFiles(directory, "*." + ItemTemplatePaths.Extension(format)).Order(StringComparer.Ordinal))
            {
                string path = ItemTemplatePaths.Relative(format, files.GetFileNameWithoutExtension(file));
                sources.Add(path, files.ReadAllBytes(file));
            }
            if (sources.Count > 0)
                groups.Add(format, sources);
        }
        return groups;
    }
}
