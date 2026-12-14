namespace RoboClerk;

internal readonly record struct TemplateLocation(int Line, int Column)
{
    public static TemplateLocation At(string text, int offset)
    {
        var prefix = text.AsSpan(0, offset);
        return new TemplateLocation(1 + prefix.Count('\n'), offset - prefix.LastIndexOf('\n'));
    }

    public override string ToString() => $"({Line},{Column})";
}

internal readonly record struct TemplateSegment(string Code, int Start, int End, TemplateLocation Location);

internal sealed class ItemTemplateParser
{
    public TemplateSegment? StartSegment { get; }
    public List<TemplateSegment> Segments { get; } = [];

    public ItemTemplateParser(string content, string path)
    {
        const string prefix = "[csx:";
        int cursor = 0;
        int start;
        while ((start = content.IndexOf(prefix, cursor, StringComparison.Ordinal)) >= 0)
        {
            int codeStart = start + prefix.Length;
            int depth = 1;
            cursor = codeStart;
            while (cursor < content.Length && depth > 0)
            {
                switch (content[cursor++])
                {
                    case '[': depth++; break;
                    case ']': depth--; break;
                }
            }
            if (depth != 0)
                throw new FormatException($"{path}{TemplateLocation.At(content, start)}: Unterminated [csx: block.");

            var segment = new TemplateSegment(content[codeStart..(cursor - 1)], start, cursor,
                TemplateLocation.At(content, codeStart));
            if (StartSegment == null)
                StartSegment = segment;
            else
                Segments.Add(segment);
        }
    }
}
