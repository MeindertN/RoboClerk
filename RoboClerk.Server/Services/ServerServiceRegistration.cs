using RoboClerk.ContentCreators;
using RoboClerk.Core.FileProviders;
using RoboClerk.Server.Configuration;
using RoboClerk.Server.Services.Projects;
using System.IO.Abstractions;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services
{
    internal static class ServerServiceRegistration
    {
        internal static IServiceCollection AddRoboClerkServer(this IServiceCollection services,
            ServerConfiguration serverConfig, IConfiguration coreConfig)
        {
            services.AddSingleton(serverConfig);
            services.AddSingleton(coreConfig);

            services.AddTransient<IFileSystem, FileSystem>();
            services.AddTransient<IFileProviderPlugin, LocalFileSystemPlugin>();
            services.AddSingleton<IPluginLoader, PluginLoader>();
            services.AddSingleton<ISharePointService, SharePointService>();

            // Metadata is shared. Each project owns its creators, data sources and trace analysis.
            services.AddSingleton<IContentCreatorMetadataService, ContentCreatorMetadataService>();
            services.AddSingleton<IProjectServiceProviderFactory, ProjectServiceProviderFactory>();
            services.AddSingleton<IProjectManager, ProjectManager>();

            return services;
        }
    }
}
