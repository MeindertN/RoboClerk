using RoboClerk.Core.Configuration;

namespace RoboClerk
{
    public sealed class DataSourcePreviewService(IConfiguration configuration, IPluginLoader pluginLoader,
        IFileProviderPlugin fileProvider)
    {
        public DataSourcePreviewResult Preview(string pluginName, IReadOnlyList<string> itemIds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(pluginName);
            ArgumentNullException.ThrowIfNull(itemIds);
            if (itemIds.Count == 0 || itemIds.Any(string.IsNullOrWhiteSpace))
            {
                throw new ArgumentException("Specify at least one non-empty item ID.");
            }

            var plugin = PluginDataSources.LoadPlugin(pluginName, configuration, pluginLoader, fileProvider);
            if (plugin is not IDataSourcePreview preview)
            {
                throw new NotSupportedException($"Data source plugin '{pluginName}' does not support previews.");
            }

            plugin.InitializePlugin(configuration);
            var items = itemIds.Distinct(StringComparer.Ordinal).Select(preview.PreviewItem).ToList();
            return new DataSourcePreviewResult(pluginName, items);
        }
    }
}
