using System.Text.Json.Serialization;

namespace RoboClerk
{
    /// <summary>
    /// Optional capability of a data source plugin. Inspect one source record without
    /// refreshing the import, changing its collections or writing to the data source.
    /// </summary>
    public interface IDataSourcePreview
    {
        DataSourcePreviewItem PreviewItem(string itemId);
    }

    [JsonConverter(typeof(JsonStringEnumConverter<PreviewStatus>))]
    public enum PreviewStatus { Valid, Unset, Warning, Error }

    public record PreviewField(string Source, object? Value);

    public record PreviewMapping(string Target, string Source, object? RawValue, object? Value,
        PreviewStatus Status, string? Message = null);

    public record PreviewDiagnostic(PreviewStatus Status, string Message);

    public sealed class DataSourcePreviewItem(string itemId)
    {
        public string ItemId { get; } = itemId;
        public string? SourceType { get; set; }
        public string? ItemType { get; set; }
        public List<PreviewField> AvailableFields { get; } = [];
        public List<PreviewMapping> Mappings { get; } = [];
        public List<PreviewDiagnostic> Diagnostics { get; } = [];
        public string? SuggestedConfiguration { get; set; }
        public bool HasErrors => Diagnostics.Any(d => d.Status == PreviewStatus.Error)
            || Mappings.Any(m => m.Status == PreviewStatus.Error);
    }

    public record DataSourcePreviewResult(string Plugin, IReadOnlyList<DataSourcePreviewItem> Items)
    {
        public bool HasErrors => Items.Any(item => item.HasErrors);
    }
}
