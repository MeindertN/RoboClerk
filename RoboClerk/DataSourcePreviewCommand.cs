using System;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace RoboClerk
{
    internal static class DataSourcePreviewCommand
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
        private static readonly JsonSerializerOptions TextOptions = new(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        internal static int Run(CommandlineOptions options, DataSourcePreviewService service, TextWriter output)
        {
            string name = options.PreviewDataSource ?? options.PreviewMappings;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(options.PreviewItems)
                || (options.PreviewDataSource != null && options.PreviewMappings != null))
            {
                throw new ArgumentException("Specify one plugin and at least one item ID, for example --preview-data-source RedmineSLMSPlugin --item 1234,1250");
            }

            var result = service.Preview(name, options.PreviewItems.Split(',', StringSplitOptions.TrimEntries));
            if (options.PreviewJson)
            {
                output.WriteLine(JsonSerializer.Serialize(result, JsonOptions));
            }
            else
            {
                WriteReport(result, output);
            }
            return result.HasErrors ? 1 : 0;
        }

        private static void WriteReport(DataSourcePreviewResult result, TextWriter output)
        {
            output.WriteLine($"Data source preview for {result.Plugin}");
            foreach (var item in result.Items)
            {
                output.WriteLine();
                string type = item.ItemType == null || item.SourceType == item.ItemType
                    ? item.SourceType : $"{item.SourceType} -> {item.ItemType}";
                output.WriteLine($"Item {item.ItemId}  {type}".TrimEnd());
                foreach (var diagnostic in item.Diagnostics)
                {
                    output.WriteLine($"  [{diagnostic.Status}] {diagnostic.Message}");
                }
                if (item.AvailableFields.Count > 0)
                {
                    output.WriteLine("Available fields");
                    foreach (var field in item.AvailableFields)
                    {
                        output.WriteLine($"  {field.Source} = {JsonSerializer.Serialize(field.Value, TextOptions)}");
                    }
                }
                if (item.Mappings.Count > 0)
                {
                    output.WriteLine("Mappings  (source value -> RoboClerk value)");
                    foreach (var mapping in item.Mappings)
                    {
                        output.WriteLine($"  [{mapping.Status}] {mapping.Target} = {mapping.Source}  " +
                            $"{JsonSerializer.Serialize(mapping.RawValue, TextOptions)} -> {JsonSerializer.Serialize(mapping.Value, TextOptions)}");
                        if (mapping.Message != null)
                        {
                            output.WriteLine($"    {mapping.Message}");
                        }
                    }
                }
                if (!string.IsNullOrWhiteSpace(item.SuggestedConfiguration))
                {
                    output.WriteLine("Suggested configuration");
                    output.WriteLine(item.SuggestedConfiguration.TrimEnd());
                }
            }
        }
    }
}
