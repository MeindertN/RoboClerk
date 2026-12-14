using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;

namespace RoboClerk;

public interface IItemTemplateCompiler
{
    string Fingerprint { get; }
    TemplateAssembly Compile(IReadOnlyDictionary<string, string> sources);
}

public sealed record TemplateAssembly(byte[] Bytes, IReadOnlyDictionary<string, string> RendererTypes);

/// <summary>Valid C# script for which the ordinary C# generator has no equivalent.</summary>
public sealed class ScriptOnlyTemplateException(string message) : NotSupportedException(message)
{
    internal CompiledItemTemplate? ValidatedScript { get; init; }
}

/// <summary>Generates exactly the same managed renderer for publication and on-demand compilation.</summary>
public sealed class ItemTemplateCompiler : IItemTemplateCompiler
{
    public const string CompilerVersion = "2";
    public const string ExpressionOrder = "LeftToRight";
    public const string BridgeContract = "ScriptingBridge-v1";
    public const string CompilerOptions = "CSharp-Release-AnyCPU-EmbeddedPdb";
    public static string CoreVersion => typeof(ScriptingBridge).Assembly.GetName().Version!.ToString();
    public static string TargetFramework => typeof(ScriptingBridge).Assembly
        .GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()!.FrameworkName;

    // Bind only host framework and Core assemblies. The project cannot supply compiler references.
    private static readonly Assembly[] assemblies = [
        typeof(ScriptingBridge).Assembly, typeof(object).Assembly, typeof(Enumerable).Assembly,
        Assembly.Load("System.Runtime"), Assembly.Load("netstandard"), Assembly.Load("System.Collections"),
        Assembly.Load("System.Collections.Concurrent"), Assembly.Load("System.Console"),
        Assembly.Load("System.Text.RegularExpressions"), Assembly.Load("System.Threading.Tasks")
    ];
    private static readonly Lazy<MetadataReference[]> references = new(() =>
        assemblies.Select(assembly => MetadataReference.CreateFromFile(assembly.Location)).ToArray());
    public static string[] References => assemblies.Select(assembly => assembly.FullName!).ToArray();
    public string Fingerprint { get; } = Digest(Encoding.UTF8.GetBytes(string.Join("\n",
        CompilerVersion, ExpressionOrder, CoreVersion, TargetFramework, BridgeContract, CompilerOptions,
        typeof(CSharpCompilation).Assembly.FullName, string.Join("\n", References))));

    internal static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    internal static string TypeName(string path) => "RoboClerkGenerated.Render_" + Digest(Encoding.UTF8.GetBytes(path));

    public TemplateAssembly Compile(IReadOnlyDictionary<string, string> sources)
    {
        if (sources.Count == 0)
            throw new ArgumentException("No item templates to compile.", nameof(sources));

        var trees = sources.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => (SyntaxTree)CSharpSyntaxTree.ParseText(Generate(pair.Key, pair.Value),
                path: pair.Key + ".g.cs", encoding: Encoding.UTF8), pair => pair.Key);
        // Distinct names let several single-template assemblies coexist in one project's load context.
        var key = Digest(Encoding.UTF8.GetBytes(string.Join("\n", trees.Keys.Select(t => t.ToString()))));
        var compilation = CSharpCompilation.Create("RoboClerkTemplates_" + key, trees.Keys, references.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release,
                deterministic: true));
        using var output = new MemoryStream();
        var result = compilation.Emit(output, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.Embedded));
        if (!result.Success)
        {
            var error = result.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error);
            if (error.Location.SourceTree is { } tree && trees.TryGetValue(tree, out var path))
            {
                throw ScriptOnly(path, sources[path], error.ToString());
            }
            throw new InvalidOperationException($"Could not emit item templates. {error}");
        }

        return new TemplateAssembly(output.ToArray(), sources.Keys.ToDictionary(path => path, TypeName));
    }

    private static ScriptOnlyTemplateException ScriptOnly(string path, string text, string reason)
    {
        // Validate without execution. Invalid scripts throw their own original source diagnostics here.
        var script = CompiledItemTemplate.Compile(text, path);
        return new ScriptOnlyTemplateException($"{path} requires the scripting engine and cannot be precompiled. {reason}")
            { ValidatedScript = script };
    }

    private static string Generate(string path, string text)
    {
        var parsed = new ItemTemplateParser(text, path);
        var name = TypeName(path).Split('.')[1];
        var code = new StringBuilder("using System;\nusing System.Linq;\nusing System.Collections.Generic;\n");
        string setup = "";
        if (parsed.StartSegment is { } start)
        {
            // Move setup imports to file scope without changing any later line or column in the source map.
            var syntax = SyntaxFactory.ParseCompilationUnit(start.Code,
                options: new CSharpParseOptions(kind: SourceCodeKind.Script));
            // A setup return finishes only the setup submission. In the generated method it would
            // terminate the whole render, skipping every inline expression.
            if (syntax.Members.OfType<GlobalStatementSyntax>().Any(node => node.DescendantNodes()
                .OfType<ReturnStatementSyntax>().Any(r => !r.Ancestors().Any(a => a is LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax))))
                throw ScriptOnly(path, text, $"A setup return at {start.Location} requires separate submissions.");
            var chars = start.Code.ToCharArray();
            foreach (var directive in syntax.Usings)
            {
                code.Append(directive).Append('\n');
                for (int i = directive.SpanStart; i < directive.Span.End; i++)
                    if (chars[i] is not ('\r' or '\n')) chars[i] = ' ';
            }
            setup = new string(chars);
        }

        code.Append($$"""
            namespace RoboClerkGenerated;
            public sealed class {{name}} : global::RoboClerk.GeneratedItemTemplateContext
            {
                private {{name}}(global::RoboClerk.ScriptingBridge bridge) : base(bridge) { }
                public static string Render(global::RoboClerk.ScriptingBridge bridge) => new {{name}}(bridge).Execute();
                private string Execute()
                {
                    var __output = new global::System.Text.StringBuilder();
                    int __line = 1, __column = 1;
                    try
                    {

            """);
        int cursor = 0;
        if (parsed.StartSegment is { } block)
        {
            AppendLiteral(block.Start);
            Map(block.Location, "");
            code.Append(setup).Append("\n#line hidden\n");
            cursor = block.End;
        }
        int index = 0;
        foreach (var segment in parsed.Segments)
        {
            AppendLiteral(segment.Start);
            // A local function isolates each expression's locals, while closures share setup variables.
            string function = "__expression" + index++;
            Map(segment.Location, $"string {function}() => (\n");
            code.Append(segment.Code).Append("\n#line hidden\n);\n")
                .Append("__output.Append(").Append(function).Append("());\n");
            cursor = segment.End;
        }
        AppendLiteral(text.Length);
        code.Append($$"""
                        return __output.ToString();
                    }
                    catch (global::System.Exception __error) when (__error is not global::System.OperationCanceledException)
                    {
                        throw ExecutionFailure(__error, {{Quote(path)}}, __line, __column);
                    }
                }
            }
            """);
        return code.ToString();

        void Map(TemplateLocation location, string prefix)
        {
            code.Append($"__line = {location.Line}; __column = {location.Column};\n")
                .Append(prefix).Append($"#line {location.Line} {Quote(path)}\n").Append(' ', location.Column - 1);
        }

        void AppendLiteral(int end)
        {
            if (end > cursor)
                code.Append("__output.Append(").Append(Quote(text[cursor..end])).Append(");\n");
        }
    }

    private static string Quote(string value) => SymbolDisplay.FormatLiteral(value, quote: true);
}

internal sealed class TemplateLoadContext() : AssemblyLoadContext(isCollectible: true)
{
    protected override Assembly? Load(AssemblyName assemblyName) =>
        assemblyName.Name == typeof(ScriptingBridge).Assembly.GetName().Name ? typeof(ScriptingBridge).Assembly : null;

    internal Assembly Load(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return LoadFromStream(stream);
    }

    internal static ItemTemplateRenderer Bind(Assembly assembly, string typeName, ItemTemplateEngine engine)
    {
        var type = assembly.GetType(typeName, throwOnError: true)!;
        if (!typeof(GeneratedItemTemplateContext).IsAssignableFrom(type))
            throw new InvalidDataException($"Invalid item template renderer {typeName}.");
        var method = type.GetMethod("Render", BindingFlags.Public | BindingFlags.Static, [typeof(ScriptingBridge)])
            ?? throw new InvalidDataException($"Missing Render method on {typeName}.");
        return new ItemTemplateRenderer(method.CreateDelegate<Func<ScriptingBridge, string>>(), engine);
    }
}
