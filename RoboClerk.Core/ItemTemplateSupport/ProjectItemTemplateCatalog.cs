using NLog;
using RoboClerk.Core.Configuration;
using System.Collections.Concurrent;
using System.Reflection;

namespace RoboClerk;

public interface IItemTemplateResolver
{
    ItemTemplateRenderer Resolve(string stem);
}

/// <summary>
/// One immutable input generation per loaded project or CLI run. Once captured the
/// catalog performs no storage operations, including on a variant's first render.
/// </summary>
public sealed class ProjectItemTemplateCatalog(IConfiguration configuration, IFileProviderPlugin files,
    IItemTemplateCompiler compiler, ICompiledTemplateStore store, params string[] additionalStems)
    : IItemTemplateResolver, IDisposable
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private readonly string format = configuration.OutputFormat;
    private readonly bool scriptingOnly =
        string.Equals(Environment.GetEnvironmentVariable("ROBOCLERK_ITEM_TEMPLATE_ENGINE"), "Script", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(configuration.ConfigOverrideOrDefault("ItemTemplateEngine", ""), "Script", StringComparison.OrdinalIgnoreCase);
    private TemplateLoadContext? context = new();
    private readonly Lock gate = new();
    private readonly ConcurrentDictionary<string, byte> used = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Lazy<ItemTemplateRenderer>> renderers = new(StringComparer.Ordinal);
    private volatile bool captured;
    private bool disposed;
    private int precompiled, dynamicCount, scripts, failures;
    public IReadOnlyCollection<string> UsedStems => used.Keys.ToArray();
    public bool UsesOnlyShippedTemplates { get; private set; }

    public void Capture(IEnumerable<string>? previouslyUsed = null)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!captured)
            {
                var stems = ItemTemplatePaths.Stems.Concat(additionalStems).Distinct(StringComparer.Ordinal).ToArray();
                var sources = ReadSources(stems);
                var set = scriptingOnly ? null : store.Read(format);
                // A replacement must not combine sources from two edits. Re-read optional absences too.
                var verification = ReadSources(stems);
                foreach (var (stem, bytes) in sources)
                {
                    var current = verification[stem];
                    if ((bytes == null) != (current == null) || !bytes.AsSpan().SequenceEqual(current))
                        throw new IOException($"Item template {ItemTemplatePaths.Relative(format, stem)} changed during load. Reload the project.");
                }

                UsesOnlyShippedTemplates = true;
                var assembly = set == null ? null : new Lazy<Assembly>(() => context!.Load(set.Bytes));
                foreach (var (stem, bytes) in sources)
                {
                    if (bytes == null)
                        continue;
                    string path = ItemTemplatePaths.Relative(format, stem);
                    UsesOnlyShippedTemplates &= ItemTemplatePaths.IsShipped(path, bytes);
                    renderers[stem] = new Lazy<ItemTemplateRenderer>(() => Bind(path, bytes, set, assembly));
                }
                captured = true;
            }
        }

        if (previouslyUsed != null)
            foreach (var stem in previouslyUsed)
                Resolve(stem);
    }

    private Dictionary<string, byte[]?> ReadSources(string[] stems)
    {
        var bytes = new byte[]?[stems.Length];
        if (files is IVersionedFileProvider provider)
        {
            // Bound the cost of capturing a remote project. Both passes compare the actual bytes,
            // including optional absences, so this also works when a provider has no version token.
            Parallel.ForEachAsync(Enumerable.Range(0, stems.Length), new ParallelOptions { MaxDegreeOfParallelism = 4 },
                async (index, token) =>
                {
                    bytes[index] = await ReadSource(stems[index], provider, token).ConfigureAwait(false);
                }).GetAwaiter().GetResult();
        }
        else
        {
            for (int index = 0; index < stems.Length; index++)
                bytes[index] = ReadSource(stems[index], null, CancellationToken.None).GetAwaiter().GetResult();
        }
        return stems.Zip(bytes).ToDictionary(pair => pair.First, pair => pair.Second);
    }

    private async ValueTask<byte[]?> ReadSource(string stem, IVersionedFileProvider? provider, CancellationToken token)
    {
        var relative = ItemTemplatePaths.Relative(format, stem);
        var path = files.Combine(configuration.TemplateDir, relative[2..]);
        try
        {
            return provider == null ? files.ReadAllBytes(path) : await provider.ReadBytesAsync(path, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new IOException($"Cannot capture {relative}. {error.Message}", error);
        }
    }

    public ItemTemplateRenderer Resolve(string stem)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        // Normal CLI runs can avoid all template I/O if they do not render any item controls.
        if (!captured)
            Capture();
        if (!renderers.TryGetValue(stem, out var lazy))
        {
            var path = ItemTemplatePaths.Relative(format, stem);
            throw new FileNotFoundException($"Item template {path} is unavailable in this project generation.", path);
        }

        var renderer = lazy.Value;
        used.TryAdd(stem, 0);
        return renderer;
    }

    private ItemTemplateRenderer Bind(string path, byte[] source, CompiledTemplateSet? set, Lazy<Assembly>? assembly)
    {
        if (set != null && assembly != null)
        {
            try
            {
                if (!set.Entries.TryGetValue(path, out var entry) ||
                    entry.SourceDigest != ItemTemplateCompiler.Digest(source) || entry.RendererType != ItemTemplateCompiler.TypeName(path))
                    throw new InvalidDataException("Missing or stale renderer.");
                var renderer = TemplateLoadContext.Bind(assembly.Value, entry.RendererType, ItemTemplateEngine.Precompiled);
                Interlocked.Increment(ref precompiled);
                return renderer;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.Warn("Ignoring compiled {Path}. {Reason} Using source. Rebuild with --precompile-templates.", path, error.Message);
            }
        }

        var content = ItemTemplatePaths.Decode(source);
        try
        {
            if (scriptingOnly)
            {
                var renderer = new ItemTemplateRenderer(CompiledItemTemplate.Compile(content, path));
                Interlocked.Increment(ref scripts);
                return renderer;
            }
            try
            {
                var generated = compiler.Compile(new Dictionary<string, string> { [path] = content });
                var renderer = TemplateLoadContext.Bind(context!.Load(generated.Bytes), generated.RendererTypes[path], ItemTemplateEngine.Dynamic);
                Interlocked.Increment(ref dynamicCount);
                return renderer;
            }
            catch (ScriptOnlyTemplateException error)
            {
                logger.Info("Using scripting compatibility engine. {Reason}", error.Message);
                var renderer = new ItemTemplateRenderer(error.ValidatedScript ?? CompiledItemTemplate.Compile(content, path));
                Interlocked.Increment(ref scripts);
                return renderer;
            }
        }
        catch (Exception error)
        {
            Interlocked.Increment(ref failures);
            logger.Error(error, "Could not compile item template {Path}", path);
            throw;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
                return;
            disposed = true;
            renderers.Clear();
            context!.Unload();
            context = null;
            logger.Info("Item template variants used {Precompiled} precompiled, {Dynamic} dynamic, {Script} scripting, {Failures} failed.",
                precompiled, dynamicCount, scripts, failures);
        }
    }
}
