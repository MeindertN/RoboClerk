using CommandLine;
using Microsoft.Extensions.DependencyInjection;
using NLog;
using RoboClerk.AISystem;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.FileProviders;
using RoboClerk.ContentCreators;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

[assembly: AssemblyVersion("2.0.*")]
[assembly: InternalsVisibleTo("RoboClerk.Tests")]

namespace RoboClerk
{
    class Program
    {
        internal static Dictionary<string, string> GetConfigOptions(IEnumerable<string> commandlineOptions)
        {
            var options = new Dictionary<string, string>();
            foreach (var option in commandlineOptions)
            {
                if (option == ",")
                {
                    continue;
                }
                var parts = option.Split('=', 2);
                if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]))
                {
                    throw new Exception("Error parsing commandline options. Expected <IDENTIFIER>=<VALUE>.");
                }
                options[parts[0]] = parts[1];
            }
            return options;
        }

        internal static void CleanOutputDirectory(IFileProviderPlugin fileSystem, string outputDir, ILogger logger)
        {
            logger.Info("Cleaning output directory.");
            string[] files = fileSystem.GetFiles(outputDir);
            foreach (string file in files)
            {
                if (!file.Contains(".gitignore"))
                {
                    fileSystem.DeleteFile(file);
                }
            }
        }

        internal static void RegisterContentCreators(IServiceCollection services)
        {
            ArgumentNullException.ThrowIfNull(services);

            // Get the assembly containing the content creators            
            var currentDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
            var otherAssemblyPath = Path.Combine(currentDir, "RoboClerk.Core.dll");
            var assembly = Assembly.LoadFrom(otherAssemblyPath);

            // Find all types that implement IContentCreator
            var contentCreatorTypes = assembly.GetTypes()
                .Where(t => typeof(IContentCreator).IsAssignableFrom(t) && 
                           !t.IsInterface && 
                           !t.IsAbstract &&
                           !t.IsGenericType)
                .ToList();

            var logger = NLog.LogManager.GetCurrentClassLogger();
            logger.Debug($"Found {contentCreatorTypes.Count} content creator types to register");

            foreach (var type in contentCreatorTypes)
            {
                try
                {
                    // Register each content creator as transient
                    services.AddTransient(type);
                    logger.Debug($"Registered content creator: {type.Name}");
                }
                catch (Exception ex)
                {
                    logger.Warn($"Failed to register content creator {type.Name}: {ex.Message}");
                }
            }
        }

        internal static void RegisterAIPlugin(IServiceCollection services, IConfiguration config, IPluginLoader pluginLoader)
        {
            // Load and register AI plugin if configured
            if (!string.IsNullOrEmpty(config.AIPlugin))
            {
                var aiPlugin = LoadAIPlugin(config, pluginLoader);
                if (aiPlugin != null)
                {
                    services.AddSingleton(aiPlugin);
                }
            }
        }

        internal static IAISystemPlugin LoadAIPlugin(IConfiguration config, IPluginLoader pluginLoader)
        {
            // Try loading plugins from each directory
            var logger = NLog.LogManager.GetCurrentClassLogger();
            foreach (var dir in config.PluginDirs)
            {
                IAISystemPlugin plugin = null;
                try
                {
                    plugin = pluginLoader.LoadByName<IAISystemPlugin>(
                        pluginDir: dir,
                        typeName: config.AIPlugin,
                        configureGlobals: sc =>
                        {
                            sc.AddSingleton(config);
                        });
                }
                catch (Exception ex)
                {
                    logger.Warn($"Error loading AI plugin from directory {dir}: {ex.Message}. Will try other directories.");
                }
                try
                { 
                    if (plugin is not null)
                    {
                        logger.Info($"Found AI plugin: {plugin.Name}");
                        plugin.InitializePlugin(config);
                        return plugin;
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn($"Error initializing AI plugin from directory {dir}: {ex.Message}");
                    return null;
                }
            }
            logger.Warn($"Could not find AI plugin '{config.AIPlugin}' in any of the plugin directories.");
            return null;
        }

        /// <summary>
        /// Creates a SharePoint file provider plugin based on command line options.
        /// </summary>
        internal static IFileProviderPlugin CreateSharePointProvider(IConfiguration config, IPluginLoader pluginLoader, ILogger logger)
        {
            try
            {
                logger.Info("Initializing SharePoint file provider plugin");
                
                // Load SharePoint plugin from plugin directories
                var pluginsDir = config.PluginDirs;
                IFileProviderPlugin sharePointPlugin = null;
                foreach (var dir in pluginsDir)
                {

                    sharePointPlugin = pluginLoader.LoadByName<IFileProviderPlugin>(
                        pluginDir: dir,
                        typeName: "SharePointFileProviderPlugin",
                        configureGlobals: sc =>
                        {
                            sc.AddTransient<IFileSystem, FileSystem>();
                        });
                    if (sharePointPlugin != null)
                    {
                        sharePointPlugin.InitializePlugin(config);
                        break;
                    }
                }
                if (sharePointPlugin == null)
                {
                    throw new InvalidOperationException("SharePointFileProviderPlugin not found in plugins directory");
                }

                logger.Info($"Loaded SharePoint provider: {sharePointPlugin.Name}");
                return sharePointPlugin;
            }
            catch (Exception ex)
            {
                logger.Error($"Failed to create SharePoint provider: {ex.Message}");
                throw new InvalidOperationException($"Failed to initialize SharePoint provider: {ex.Message}", ex);
            }
        }

        static int Main(string[] args) => Parser.Default.ParseArguments<CommandlineOptions>(args)
            .MapResult(Run, errors => errors.Any(error => error is not (HelpRequestedError or VersionRequestedError)) ? 1 : 0);

        private static int Run(CommandlineOptions options)
        {
            var logging = new Logging();
            var logger = LogManager.GetCurrentClassLogger();
            try
            {
                var fileSystem = new FileSystem();
                var local = new LocalFileSystemPlugin(fileSystem);
                string configDir = fileSystem.Path.Combine(AppContext.BaseDirectory, "RoboClerk_input", "RoboClerkConfig");
                string configFile = options.ConfigurationFile ?? fileSystem.Path.Combine(configDir, "RoboClerk.toml");
                string projectFile = options.ProjectConfigurationFile ?? fileSystem.Path.Combine(configDir, "projectConfig.toml");
                var builder = Configuration.Configuration.CreateBuilder()
                    .WithRoboClerkConfig(local, configFile, GetConfigOptions(options.ConfigurationOptions));
                var general = builder.Build();
                logging.ConfigureLogging(general.LogLevel);
                logger.Warn($"RoboClerk Version: {Assembly.GetExecutingAssembly().GetName().Version}");

                IFileProviderPlugin files = general.FileProviderPlugin == "SharePointFileProviderPlugin"
                    ? CreateSharePointProvider(general, new PluginLoader(fileSystem, local), logger)
                    : local;
                var config = builder.WithProjectConfig(files, projectFile).Build();
                var loader = new PluginLoader(fileSystem, files);

                if (options.PreviewRequested)
                {
                    var preview = new DataSourcePreviewService(config, loader, files);
                    return DataSourcePreviewCommand.Run(options, preview, Console.Out);
                }

                logging.SetLogDestination(files, config.OutputDir);
                using var services = CreateDocumentServices(config, fileSystem, files, loader);
                if (config.ClearOutputDir)
                {
                    CleanOutputDirectory(files, config.OutputDir, logger);
                }

                var core = services.GetRequiredService<IRoboClerkCore>();
                core.GenerateDocs();
                core.SaveDocumentsToDisk();
                return 0;
            }
            catch (Exception ex)
            {
                logger.Error(ex, "RoboClerk failed to complete.");
                Console.Error.WriteLine($"RoboClerk failed to complete. {ex.Message}");
                return 1;
            }
            finally
            {
                if (logging.Configured && !options.PreviewRequested)
                    logging.WriteLogToFile();
                else
                    LogManager.Shutdown();
            }
        }

        private static ServiceProvider CreateDocumentServices(IConfiguration config, IFileSystem fileSystem,
            IFileProviderPlugin files, IPluginLoader loader)
        {
            var services = new ServiceCollection();
            services.AddSingleton(config);
            services.AddSingleton(fileSystem);
            services.AddSingleton(files);
            services.AddSingleton(loader);
            services.AddSingleton<ITraceabilityAnalysis, TraceabilityAnalysis>();
            services.AddSingleton<IRoboClerkCore, RoboClerkTextCore>();
            services.AddTransient<IWebResources, WebResources>();
            RegisterContentCreators(services);
            services.AddSingleton<IContentCreatorFactory, ContentCreatorFactory>();

            string checkpoint = config.CheckpointConfig.CheckpointFile;
            if (string.IsNullOrEmpty(checkpoint))
                services.AddSingleton<IDataSources, PluginDataSources>();
            else
                services.AddSingleton<IDataSources>(_ => new CheckpointDataSources(config, loader, files, checkpoint));

            RegisterAIPlugin(services, config, loader);
            return services.BuildServiceProvider();
        }
    }
}
