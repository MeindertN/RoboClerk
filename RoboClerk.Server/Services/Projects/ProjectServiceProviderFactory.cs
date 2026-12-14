using RoboClerk.ContentCreators;
using RoboClerk.Core;
using RoboClerk.Core.Calculations;
using RoboClerk.Core.FileProviders;
using RoboClerk.Server.Models;
using RoboClerk.Server.Configuration;
using RoboClerk.Server.Services.Configuration;
using RoboClerk.Server.Services.Documents;
using System.IO.Abstractions;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;
using ProjectConfiguration = RoboClerk.Configuration.Configuration;

namespace RoboClerk.Server.Services.Projects
{
    internal sealed class ProjectServiceProviderFactory(
        IConfiguration baseConfiguration, IPluginLoader pluginLoader, IFileSystem fileSystem,
        ServerConfiguration? server = null) : IProjectServiceProviderFactory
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
            // Validate data sources for tagged projects as before. Word requests output later.
            // Loading a project must never execute scripts, AI or diagram generators.
            services.AddSingleton<PrepareDocument>(provider => (document, settings) =>
            {
                if (document.RoboClerkTags.Any())
                    provider.GetRequiredService<IDataSources>();
            });
            services.AddSingleton<RenderStandalone>(provider => (request, id, source) =>
            {
                // Preserve legacy first-use data validation even for configuration controls.
                provider.GetRequiredService<IDataSources>();
                return provider.GetRequiredService<DocumentRenderService>().RenderStandaloneAsync(request, id, source);
            });
            services.AddSingleton<DocumentProcessingService>();
            services.AddSingleton<WordContentControlService>();
            services.AddSingleton<ProjectRevision>();
            services.AddSingleton(server?.Performance ?? new PerformanceSettings());
            services.AddSingleton<DocumentRenderService>();
            services.AddSingleton<CalculationFiles>();
            services.AddSingleton<SavedDocumentStore>();
            services.AddItemTemplates();
            services.AddScoped<TagRenderingService>();
            services.AddScoped<CalculationTraceAnalysis>();
            services.AddScoped<ProjectCalculator>();
            services.AddScoped<IContentCreatorFactory, ContentCreatorFactory>();

            // Data sources capture the configuration. Create them lazily for each new provider.
            services.AddSingleton<IDataSourcesFactory, DataSourcesFactory>();
            services.AddSingleton<IDataSources, ProjectDataSources>();
            services.AddScoped<Func<IDataSources>>(provider => provider.GetRequiredService<IDataSources>);
            services.AddScoped<ITraceabilityAnalysis>(provider => provider.GetRequiredService<CalculationTraceAnalysis>());
            services.AddContentCreators();

            return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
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
                var documents = services.GetRequiredService<DocumentProcessingService>();
                var templates = services.GetRequiredService<TemplateService>();
                templates.ValidateBindings();
                // Reject invalid trace rules in the candidate before replacing the working project.
                // The calculation adapter receives a factory, so this does not activate data plugins.
                using var validation = services.CreateScope();
                validation.ServiceProvider.GetRequiredService<ITraceabilityAnalysis>();
                return new ProjectContext(path, settings, services as IDisposable,
                    documents, templates,
                    services.GetRequiredService<WordContentControlService>(),
                    services.GetRequiredService<ProjectConfigurationService>(),
                    services.GetRequiredService<IFileProviderPlugin>(),
                    // Resolve on first use. A failed plugin activation must be retryable.
                    services.GetRequiredService<IDataSources>,
                    services.GetRequiredService<ProjectRevision>(),
                    services.GetRequiredService<DocumentRenderService>(),
                    services.GetRequiredService<ProjectItemTemplateCatalog>());
            }
            catch
            {
                ProjectContext.DisposeResource(services);
                throw;
            }
        }
    }
}
