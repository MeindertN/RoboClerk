using RoboClerk.Core;

namespace RoboClerk;

/// <summary>
/// The globals visible to generated C# templates. Each call forwards to the actual
/// control's bridge so setup changes, script links and direct analysis calls are observed.
/// </summary>
public abstract class GeneratedItemTemplateContext(ScriptingBridge bridge)
{
    public LinkedItem Item { get => bridge.Item; set => bridge.Item = value; }
    public IEnumerable<LinkedItem> Items { get => bridge.Items; set => bridge.Items = value; }
    public bool IsFirst { get => bridge.IsFirst; set => bridge.IsFirst = value; }
    public bool IsLast { get => bridge.IsLast; set => bridge.IsLast = value; }
    public int Index { get => bridge.Index; set => bridge.Index = value; }
    public int Count { get => bridge.Count; set => bridge.Count = value; }
    public IRoboClerkTag Tag { get => bridge.Tag; set => bridge.Tag = value; }
    public void AddTrace(string id) => bridge.AddTrace(id);
    public IEnumerable<string> Traces => bridge.Traces;
    public TraceEntity SourceTraceEntity => bridge.SourceTraceEntity;
    public IDataSources Sources => bridge.Sources;
    public ITraceabilityAnalysis TraceabilityAnalysis => bridge.TraceabilityAnalysis;
    public string GetTagParameter(string parameterName, string defaultValue = "") => bridge.GetTagParameter(parameterName, defaultValue);
    public bool HasTagParameter(string parameterName) => bridge.HasTagParameter(parameterName);
    public IEnumerable<string> GetAllTagParameterNames() => bridge.GetAllTagParameterNames();
    public IEnumerable<LinkedItem> GetLinkedItems(LinkedItem li, ItemLinkType linkType) => bridge.GetLinkedItems(li, linkType);
    public string GetLinkedField(LinkedItem li, ItemLinkType linkType, bool includeTitle = true) => bridge.GetLinkedField(li, linkType, includeTitle);
    public string GetItemLinkString(Item item) => bridge.GetItemLinkString(item);
    public string GetValOrDef(string value, string defaultValue) => bridge.GetValOrDef(value, defaultValue);
    public string Insert(object? input) => bridge.Insert(input);
    public string ProcessAsciidocForTableCell(string input) => bridge.ProcessAsciidocForTableCell(input);
    public string EmbedAsciidocTables(string input) => bridge.EmbedAsciidocTables(input);
    public string ConvertHeadingsForASCIIDOCTableCell(string input) => bridge.ConvertHeadingsForASCIIDOCTableCell(input);

    protected static Exception ExecutionFailure(Exception error, string path, int line, int column)
    {
        // A statement in a helper defined in setup can fail while rendering a later expression.
        var frame = new System.Diagnostics.StackTrace(error, true).GetFrames()
            .FirstOrDefault(f => string.Equals(f.GetFileName(), path, StringComparison.Ordinal));
        if (frame != null && frame.GetFileLineNumber() > 0)
        {
            line = frame.GetFileLineNumber();
            column = frame.GetFileColumnNumber();
        }
        return new AggregateException($"Failed to render {path}({line},{column}).", error);
    }
}
