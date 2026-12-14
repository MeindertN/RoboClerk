using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using System.Collections.Immutable;
using System.Text;

namespace RoboClerk;

/// <summary>Compatibility engine for scripts outside the generated renderer's C# subset.</summary>
public class CompiledItemTemplate : IDisposable
{
    private readonly string content;
    private readonly string path;
    private readonly ItemTemplateParser parsed;
    private readonly Script<object>? setup;
    private readonly List<Script<string>> expressions = [];

    private CompiledItemTemplate(string content, string path)
    {
        this.content = content;
        this.path = path;
        parsed = new ItemTemplateParser(content, path);
        if (parsed.StartSegment is not { } start)
            return;

        var options = ScriptOptions.Default
            .WithReferences(typeof(ScriptingBridge).Assembly)
            .WithImports("System", "System.Linq", "System.Collections.Generic")
            .WithFilePath(path);
        setup = CSharpScript.Create<object>(start.Code, options, globalsType: typeof(ScriptingBridge));
        Validate(setup, start);
        foreach (var segment in parsed.Segments)
        {
            var script = setup.ContinueWith<string>(segment.Code);
            Validate(script, segment);
            expressions.Add(script);
        }
    }

    public static CompiledItemTemplate Compile(string templateContent) => Compile(templateContent, "ItemTemplate");
    internal static CompiledItemTemplate Compile(string content, string path) => new(content, path);

    private void Validate(Script script, TemplateSegment segment)
    {
        var errors = script.GetCompilation().GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        if (errors.IsEmpty)
            return;

        var messages = errors.Select(d =>
        {
            var start = d.Location.GetLineSpan().StartLinePosition;
            int column = start.Character + (start.Line == 0 ? segment.Location.Column : 1);
            return $"{path}({segment.Location.Line + start.Line},{column}): {d.Id} {d.GetMessage()}";
        });
        throw new CompilationErrorException(string.Join(Environment.NewLine, messages), errors);
    }

    public string Render<T>(ScriptingBridge<T> bridge) where T : Item
    {
        if (parsed.StartSegment is not { } start)
            return content;

        var location = start.Location;
        try
        {
            var beginState = setup!.RunAsync(bridge).GetAwaiter().GetResult();
            var output = new StringBuilder(content.Length);
            output.Append(content, 0, start.Start);
            var cursor = start.End;
            for (int i = 0; i < expressions.Count; i++)
            {
                var segment = parsed.Segments[i];
                output.Append(content, cursor, segment.Start - cursor);
                location = segment.Location;
                // Each continuation sees the same setup state, never another expression's locals.
                var result = expressions[i].RunFromAsync(beginState).GetAwaiter().GetResult();
                output.Append(result.ReturnValue);
                cursor = segment.End;
            }
            return output.Append(content, cursor, content.Length - cursor).ToString();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Preserve the exception contract of the original synchronous scripting API.
            throw new AggregateException($"Failed to render {path}{location}.", ex);
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing) { }
}
