using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using RoboClerk.Core.Calculations;
using RoboClerk.Core.DocxSupport;
using RoboClerk.Server.Models;
using System.Globalization;
using System.Text.RegularExpressions;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services.Documents;

/// <summary>Maps saved Word stories and live snapshots to the same identities and traversal order.</summary>
internal static partial class WordSnapshotReader
{
    private static readonly HeaderFooterValues[] Kinds =
        [HeaderFooterValues.Default, HeaderFooterValues.First, HeaderFooterValues.Even];

    [GeneratedRegex(@"^(body|(?:header|footer)-[1-9][0-9]*-(?:primary|first|even))/([0-9]{1,10})$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"^\s*(SLMS|Source|Config|OTS|Post|Comment|Trace|Document|Ref|Reference|File|AI|Web)\s*:",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();

    public static WordControlInput[] Read(byte[] bytes, IConfiguration configuration, CancellationToken token)
    {
        using var input = new MemoryStream(bytes, writable: false);
        using var package = WordprocessingDocument.Open(input, false,
            new OpenSettings { MaxCharactersInPart = 64 * 1024 * 1024 });
        var main = package.MainDocumentPart ?? throw new InvalidDataException("Missing Word document part.");
        var body = main.Document.Body ?? throw new InvalidDataException("Missing Word body.");
        var result = new List<WordControlInput>();
        var visited = new HashSet<Uri>();
        ReadStory(body, "body");
        int section = 0;
        foreach (var properties in body.Descendants<SectionProperties>().Where(p => p.Parent is Body or ParagraphProperties))
        {
            section++;
            foreach (var role in new[] { "header", "footer" })
            foreach (var kind in Kinds)
            {
                var id = role == "header"
                    ? properties.Elements<HeaderReference>().SingleOrDefault(h => h.Type?.Value == kind)?.Id?.Value
                    : properties.Elements<FooterReference>().SingleOrDefault(f => f.Type?.Value == kind)?.Id?.Value;
                if (id == null)
                    continue; // The section inherits the preceding part.
                var part = main.GetPartById(id);
                if (!visited.Add(part.Uri))
                    continue;
                var name = kind == HeaderFooterValues.Default ? "primary" : kind == HeaderFooterValues.First ? "first" : "even";
                ReadStory(part.RootElement ?? throw new InvalidDataException("Missing header or footer."), $"{role}-{section}-{name}");
            }
        }
        foreach (var part in new OpenXmlPart?[] { main.FootnotesPart, main.EndnotesPart, main.WordprocessingCommentsPart })
            if (part?.RootElement?.Descendants<SdtElement>().Any(IsTagged) == true)
                throw new InvalidDataException($"RoboClerk controls in {part.Uri} are unsupported.");
        return result.ToArray();

        void ReadStory(OpenXmlElement story, string storyId)
        {
            var included = new Dictionary<SdtElement, string>();
            foreach (var element in story.Descendants<SdtElement>().Where(IsTagged))
            {
                token.ThrowIfCancellationRequested();
                if (element.Ancestors<TextBoxContent>().Any())
                    throw new InvalidDataException($"RoboClerk control in an unsupported text box in {storyId}.");
                var properties = element.SdtProperties!;
                var id = properties.GetFirstChild<SdtId>()?.Val?.Value
                    ?? throw new InvalidDataException($"Missing Word control ID in {storyId}.");
                var key = storyId + "/" + unchecked((uint)id).ToString(CultureInfo.InvariantCulture);
                var definition = properties.GetFirstChild<Tag>()!.Val!.Value!;
                var parent = element.Ancestors<SdtElement>().FirstOrDefault(included.ContainsKey);
                string? source = null;
                if (definition.StartsWith("Web:KrokiDiagram(", StringComparison.OrdinalIgnoreCase)
                    && properties.GetFirstChild<ShowingPlaceholder>() == null && !element.Descendants<Drawing>().Any())
                {
                    var tag = new RoboClerkDocxTag(element, configuration);
                    if (string.IsNullOrEmpty(tag.GetParameterOrDefault("payload")))
                        source = tag.OriginalContents.ReplaceLineEndings("\n");
                }
                result.Add(new(key, definition, parent == null ? null : included[parent], source));
                included.Add(element, key);
            }
        }
    }

    private static bool IsTagged(SdtElement element) =>
        TagPattern().IsMatch(element.SdtProperties?.GetFirstChild<Tag>()?.Val?.Value ?? "");

    public static DocumentSnapshot Parse(string id, IReadOnlyList<WordControlInput> controls,
        IConfiguration configuration, bool full = true, CancellationToken token = default)
    {
        if (controls == null || controls.Count > 10000)
            throw new ArgumentException("A snapshot must contain at most 10,000 controls.");
        var seen = new HashSet<string>();
        var result = new List<ControlSnapshot>(controls.Count);
        foreach (var control in controls)
        {
            token.ThrowIfCancellationRequested();
            if (control == null || string.IsNullOrWhiteSpace(control.Tag) || control.Tag.Length > 1024 * 1024 ||
                string.IsNullOrEmpty(control.Key) || control.Key.Length > 128 || control.OriginalSource?.Length > 1024 * 1024)
                throw new ArgumentException($"Invalid control in {id}.");
            var key = KeyPattern().Match(control.Key);
            if (!key.Success || !uint.TryParse(key.Groups[2].Value, out var number) ||
                number.ToString(CultureInfo.InvariantCulture) != key.Groups[2].Value || seen.Contains(control.Key))
                throw new ArgumentException($"Invalid or duplicate Word key {id}/{control.Key}.");
            if (control.ParentKey != null && (full && !seen.Contains(control.ParentKey) ||
                !control.ParentKey.StartsWith(key.Groups[1].Value + "/", StringComparison.Ordinal)))
                throw new ArgumentException($"Invalid parent for {id}/{control.Key}.");
            seen.Add(control.Key);
            try
            {
                var tag = new VirtualDocxTag(key.Groups[2].Value, control.Tag, configuration, control.OriginalSource);
                result.Add(new ControlSnapshot(control.Key, tag));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new ArgumentException($"Invalid tag in {id}/{control.Key}. {ex.Message}", ex);
            }
        }
        return new DocumentSnapshot(id, result);
    }
}
