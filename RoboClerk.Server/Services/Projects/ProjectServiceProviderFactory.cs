using RoboClerk.ContentCreators;
using RoboClerk.Core;
using RoboClerk.Core.FileProviders;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Configuration;
using RoboClerk.Server.Services.Documents;
using System.IO.Abstractions;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;
using ProjectConfiguration = RoboClerk.Configuration.Configuration;

namespace RoboClerk.Server.Services.Projects
{
    internal sealed class ProjectServiceProviderFactory(
        IConfiguration baseConfiguration, IPluginLoader pluginLoader, IFileSystem fileSystem) : IProjectServiceProviderFactory
    {
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public IFileProviderPlugin? CreateSharePointFileProvider(LoadProjectRequest request)
        {
            IFileProviderPlugin? provider = null;
            try
            {
                var settings = ProjectConfigurationService.CreateSharePointConfiguration(baseConfiguration, request);
                provider = LoadSharePointPlugin(settings);
                if (provider == null)
                {
                    logger.Error("Could not find the SharePoint file provider in any plugin directory");
                    return null;
                }

                provider.InitializePlugin(settings);
                logger.Info("Initialized the SharePoint file provider for drive {DriveId}", request.SPDriveId);
                return provider;
            }
            catch (Exception ex)
            {
                ProjectContext.DisposeResource(provider);
                logger.Error(ex, "Failed to initialize the SharePoint file provider for drive {DriveId}", request.SPDriveId);
                return null;
            }
        }

        private IFileProviderPlugin? LoadSharePointPlugin(ProjectConfiguration settings)
        {
            foreach (var directory in settings.PluginDirs)
            {
                try
                {
                    var plugin = pluginLoader.LoadByName<IFileProviderPlugin>(directory, "SharePointFileProviderPlugin",
                        services =>
                        {
                            // The plugin reads its own settings locally before SharePoint is available.
                            services.AddSingleton<IFileProviderPlugin>(new LocalFileSystemPlugin(fileSystem));
                            services.AddSingleton(settings);
                        });
                    if (plugin != null)
                        return plugin;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Failed to load the SharePoint file provider from {Directory}", directory);
                }
            }
            return null;
        }

        public IServiceProvider Create(IFileProviderPlugin fileProvider, IConfiguration configuration, string projectPath)
        {
            var files = GetProjectFileProvider(fileProvider);
            var services = new ServiceCollection();
            services.AddSingleton<IFileProviderPlugin>(files);
            services.AddSingleton(configuration);
            services.AddSingleton(pluginLoader);
            services.AddSingleton(new ProjectConfigurationService(baseConfiguration, configuration, files, projectPath));
            services.AddSingleton<TemplateService>();
            services.AddSingleton<DocumentContentControlManager>();
            services.AddSingleton<DocumentProcessingService>();
            services.AddSingleton<WordContentControlService>();
            services.AddSingleton<TagRenderingService>();
            // An unprocessed refresh only parses Open XML and must not initialize the creator factory.
            services.AddSingleton(provider => new Lazy<TagRenderingService>(provider.GetRequiredService<TagRenderingService>));

            // Data sources capture the configuration. Create them lazily for each new provider.
            services.AddSingleton<IDataSourcesFactory, DataSourcesFactory>();
            services.AddSingleton<IDataSources>(provider =>
                provider.GetRequiredService<IDataSourcesFactory>().CreateDataSources(configuration));
            services.AddSingleton<ITraceabilityAnalysis, TraceabilityAnalysis>();
            services.AddContentCreators();

            return services.BuildServiceProvider();
        }

        private SmartFileProviderPlugin GetProjectFileProvider(IFileProviderPlugin fileProvider)
        {
            // A reload already has a router with the initialized SharePoint provider.
            if (fileProvider is SmartFileProviderPlugin existing)
                return existing;

            var files = new SmartFileProviderPlugin(new LocalFileSystemPlugin(fileSystem));
            files.RegisterProvider(fileProvider);
            return files;
        }
    }

    internal static class ProjectContextFactory
    {
        // Keep container access here. The context must own its provider without being disposed by it.
        public static ProjectContext CreateProject(this IProjectServiceProviderFactory factory,
            IFileProviderPlugin files, ProjectConfiguration settings, string path)
        {
            var services = factory.Create(files, settings, path);
            try
            {
                return new ProjectContext(path, settings, services as IDisposable,
                    services.GetRequiredService<DocumentProcessingService>(),
                    services.GetRequiredService<TemplateService>(),
                    services.GetRequiredService<WordContentControlService>(),
                    services.GetRequiredService<ProjectConfigurationService>(),
                    services.GetRequiredService<IFileProviderPlugin>(),
                    // Resolve on first use. A failed plugin activation must be retryable.
                    services.GetRequiredService<IDataSources>);
            }
            catch
            {
                ProjectContext.DisposeResource(services);
                throw;
            }
        }
    }
}
