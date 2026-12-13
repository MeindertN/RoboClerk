using NLog.Web;
using RoboClerk.Server.Configuration;

namespace RoboClerk.Server.Hosting
{
    internal sealed class ServerHost(ServerConfiguration configuration, NLog.ILogger logger)
    {
        internal WebApplicationBuilder CreateBuilder(WebApplicationOptions? hostOptions = null)
        {
            // Keep RoboClerk overrides (including plugin credentials) out of ASP.NET host configuration.
            var builder = WebApplication.CreateBuilder(hostOptions ?? new WebApplicationOptions());
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Limits.MaxRequestBodySize = configuration.API.MaxRequestBodySize;
                options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(configuration.API.RequestTimeoutSeconds);
            });

            builder.Environment.EnvironmentName = configuration.Server.Environment;
            builder.Logging.ClearProviders();
            builder.Host.UseNLog();
            builder.Services.AddServerApi(configuration);
            return builder;
        }

        internal void Configure(WebApplication app)
        {
            RegisterLifetimeLogging(app.Lifetime);
            app.UseServerApi(configuration);
            ConfigureAddresses(app.Urls);
        }

        private void RegisterLifetimeLogging(IHostApplicationLifetime lifetime)
        {
            lifetime.ApplicationStarted.Register(() => logger.Info("RoboClerk Server has started successfully"));
            lifetime.ApplicationStopping.Register(() => logger.Info("RoboClerk Server is shutting down..."));
            lifetime.ApplicationStopped.Register(() => logger.Info("RoboClerk Server has stopped"));
        }

        private void ConfigureAddresses(ICollection<string> urls)
        {
            var server = configuration.Server;
            urls.Clear();
            urls.Add($"http://{server.HostAddress}:{server.HttpPort}");
            if (server.UseHttpsRedirection)
                urls.Add($"https://{server.HostAddress}:{server.HttpsPort}");

            logger.Info("RoboClerk Server starting on: {Urls}", string.Join(", ", urls));
        }
    }
}
