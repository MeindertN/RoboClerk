using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services
{
    // A failed project dependency must escape the renderer's per-tag InvalidOperationException fallback.
    internal sealed class DataSourceInitializationException(Exception cause)
        : Exception($"Could not load project data. {cause.Message}", cause);

    public class DataSourcesFactory : IDataSourcesFactory
    {
        private readonly IPluginLoader pluginLoader;
        private readonly IFileProviderPlugin fileProvider;
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public DataSourcesFactory(IPluginLoader pluginLoader, IFileProviderPlugin fileProvider)
        {
            ArgumentNullException.ThrowIfNull(pluginLoader);
            ArgumentNullException.ThrowIfNull(fileProvider);
            this.pluginLoader = pluginLoader;
            this.fileProvider = fileProvider;
        }

        public IDataSources CreateDataSources(IConfiguration configuration)
        {
            try
            {
                var checkpoint = configuration.CheckpointConfig.CheckpointFile;
                if (checkpoint == string.Empty)
                {
                    logger.Info("Creating plugin data sources");
                    return new PluginDataSources(configuration, pluginLoader, fileProvider);
                }

                return new CheckpointDataSources(configuration, pluginLoader, fileProvider, checkpoint);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Failed to create data sources");
                throw new DataSourceInitializationException(ex);
            }
        }
    }
}
