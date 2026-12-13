using NLog;
using NLog.Web;
using RoboClerk.Server;
using RoboClerk.Server.Configuration;
using RoboClerk.Server.Hosting;
using RoboClerk.Server.Services;
using System.IO.Abstractions;

internal class Program
{
    internal static int Main(string[] args)
    {
        ServerCommandLine? commandLine;
        try
        {
            commandLine = ServerCommandLine.Parse(args, Console.Out);
        }
        catch (ArgumentException error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }

        if (commandLine == null)
            return 0;

        var fileSystem = new FileSystem();
        var logger = ConfigureLogging(fileSystem);
        try
        {
            BuildApplication(commandLine, fileSystem, logger).Run();
            return 0;
        }
        catch (Exception exception)
        {
            logger.Error(exception, "Stopped program because of exception");
            throw;
        }
        finally
        {
            LogManager.Shutdown();
        }
    }

    private static NLog.Logger ConfigureLogging(IFileSystem fileSystem)
    {
        // Docker can supply its own NLog configuration beside the executable.
        var path = fileSystem.Path.Combine(AppContext.BaseDirectory, "nlog.config");
        var hasFile = fileSystem.File.Exists(path);
        var setup = LogManager.Setup();
        var configuration = hasFile ? setup.LoadConfigurationFromFile(path) : setup.LoadConfigurationFromAppSettings();
        var logger = configuration.GetCurrentClassLogger();
        logger.Debug("Starting RoboClerk Server (NLog config: {Source})", hasFile ? path : "appsettings");
        return logger;
    }

    internal static WebApplication BuildApplication(ServerCommandLine commandLine, IFileSystem fileSystem,
        NLog.ILogger logger, WebApplicationOptions? hostOptions = null)
    {
        var (serverConfig, coreConfig) = new StartupConfigurationLoader(fileSystem, logger).Load(commandLine);
        logger.Warn("RoboClerk Version: {Version}", typeof(Program).Assembly.GetName().Version);

        var host = new ServerHost(serverConfig, logger);
        var builder = host.CreateBuilder(hostOptions);
        builder.Services.AddRoboClerkServer(serverConfig, coreConfig);

        var app = builder.Build();
        host.Configure(app);
        return app;
    }
}
