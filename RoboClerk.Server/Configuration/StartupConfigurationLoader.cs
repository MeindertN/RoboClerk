using RoboClerk.Core.FileProviders;
using System.IO.Abstractions;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;
using RoboClerkConfiguration = RoboClerk.Configuration.Configuration;

namespace RoboClerk.Server.Configuration
{
    internal sealed class StartupConfigurationLoader(IFileSystem fileSystem, NLog.ILogger logger)
    {
        internal (ServerConfiguration Server, IConfiguration Core) Load(ServerCommandLine commandLine)
        {
            var directory = fileSystem.Path.GetDirectoryName(typeof(StartupConfigurationLoader).Assembly.Location) ?? "";
            var serverPath = commandLine.ServerConfigurationFile
                ?? fileSystem.Path.Combine(directory, "RoboClerk.Server.toml");
            var corePath = commandLine.ConfigurationFile
                ?? fileSystem.Path.Combine(directory, "RoboClerk_input", "RoboClerkConfig", "RoboClerk.toml");

            var server = new ServerConfigurationLoader(fileSystem).LoadConfiguration(serverPath, commandLine.Overrides);
            var overrides = SharePointSettingsResolver.CreateCoreOverrides(server.SharePoint, commandLine.Overrides);

            // The core file is required. Let its read or parse error stop startup.
            var core = RoboClerkConfiguration.CreateBuilder()
                .WithRoboClerkConfig(new LocalFileSystemPlugin(fileSystem), corePath, overrides)
                .Build();
            logger.Info("RoboClerk configuration loaded from {Path}", corePath);
            return (server, core);
        }
    }
}
