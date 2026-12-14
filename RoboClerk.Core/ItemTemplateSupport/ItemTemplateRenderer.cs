using RoboClerk.Core.Calculations;

namespace RoboClerk;

public enum ItemTemplateEngine { Script, Dynamic, Precompiled }

/// <summary>Immutable renderer. Each invocation receives a control's own bridge and a fresh setup state.</summary>
public class ItemTemplateRenderer
{
    private readonly CompiledItemTemplate? script;
    private readonly Func<ScriptingBridge, string>? generated;
    public ItemTemplateEngine Engine { get; }

    internal ItemTemplateRenderer(CompiledItemTemplate script)
    {
        this.script = script;
        Engine = ItemTemplateEngine.Script;
    }

    internal ItemTemplateRenderer(Func<ScriptingBridge, string> generated, ItemTemplateEngine engine)
    {
        this.generated = generated;
        Engine = engine;
    }

    // Preserve the original named-cache API for external callers. Hosts use the project resolver.
    public static ItemTemplateRenderer FromString(string templateContent, string templateIdentifier) =>
        new(ItemTemplateFactory.GetOrCompile(templateContent, templateIdentifier));

    public static ItemTemplateRenderer FromStream(Stream templateStream, string templateIdentifier) =>
        new(ItemTemplateFactory.GetOrCompileFromStream(templateStream, templateIdentifier));

    public static ItemTemplateRenderer FromCachedTemplate(string fileIdentifier) =>
        new(ItemTemplateFactory.GetFromCache(fileIdentifier) ??
            throw new InvalidOperationException($"No compiled template found in cache for identifier: {fileIdentifier}"));

    public static bool ExistsInCache(string fileIdentifier) => ItemTemplateFactory.ExistsInCache(fileIdentifier);

    public string RenderItemTemplate<T>(ScriptingBridge<T> bridge) where T : Item
    {
        // A list reuses the bridge. Capture the current item before custom code can change it.
        bool calculating = bridge.TraceabilityAnalysis is CalculationTraceAnalysis;
        string? itemId = calculating ? bridge.Item?.ItemID : null;
        try
        {
            if (script != null)
                return script.Render(bridge);
            if (bridge is not ScriptingBridge globals)
                throw new ArgumentException("The generated renderer requires ScriptingBridge.", nameof(bridge));
            return generated!(globals);
        }
        catch (Exception ex) when (calculating && ex is not OperationCanceledException && TagIssues.Find(ex) == null)
        {
            throw new TagFailure(ex.Message, TagIssues.Template(itemId), ex);
        }
    }
}
