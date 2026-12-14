using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Text;

namespace RoboClerk;

public static class ItemTemplatePaths
{
    internal static readonly string[] Formats = ["ASCIIDOC", "DOCX", "HTML"];
    internal static readonly string[] Stems = [
        "Anomaly", "DocContent", "Eliminated", "Requirement", "Risk", "SOUP", "SOUP_brief",
        "SoftwareSystemTest_manual", "SoftwareSystemTest_automated", "SoftwareSystemTest_brief", "UnitTest", "UnitTest_brief"
    ];

    internal static string Extension(string format) => format == "ASCIIDOC" ? "adoc" : "html";

    public static string Relative(string format, string stem)
    {
        if (string.IsNullOrWhiteSpace(stem) || stem is "." or ".." || stem.IndexOfAny(['/', '\\', ':']) >= 0)
            throw new ArgumentException("An item template stem must be a file name.", nameof(stem));
        return $"./ItemTemplates/{format}/{stem}.{Extension(format)}";
    }

    internal static byte[]? OptionalBytes(IFileProviderPlugin files, string path)
    {
        try
        {
            return files.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal static string Decode(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes, writable: false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    internal static bool IsShipped(string path, byte[] content)
    {
        var assembly = typeof(ItemTemplatePaths).Assembly;
        string resource = assembly.GetName().Name + "." + path[2..].Replace('/', '.');
        using var stream = assembly.GetManifestResourceStream(resource);
        if (stream == null || content.Length != stream.Length)
            return false;
        byte[] expected = new byte[content.Length];
        stream.ReadExactly(expected);
        return expected.AsSpan().SequenceEqual(content);
    }

    /// <summary>Register once per CLI run or server project. Additional creators can declare their own file stems.</summary>
    public static IServiceCollection AddItemTemplates(this IServiceCollection services, params string[] additionalStems)
    {
        services.TryAddSingleton<IItemTemplateCompiler, ItemTemplateCompiler>();
        services.TryAddSingleton<ITemplatePublicationTrust, TemplatePublicationTrust>();
        services.TryAddSingleton<ICompiledTemplateStore, CompiledTemplateStore>();
        services.TryAddSingleton(provider => new ProjectItemTemplateCatalog(
            provider.GetRequiredService<Core.Configuration.IConfiguration>(),
            provider.GetRequiredService<IFileProviderPlugin>(),
            provider.GetRequiredService<IItemTemplateCompiler>(),
            provider.GetRequiredService<ICompiledTemplateStore>(), additionalStems));
        services.TryAddSingleton<IItemTemplateResolver>(provider => provider.GetRequiredService<ProjectItemTemplateCatalog>());
        return services;
    }
}
