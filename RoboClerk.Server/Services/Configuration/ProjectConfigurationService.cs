using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Projects;
using Tomlyn;
using Tomlyn.Model;
using ConfigurationBuilder = RoboClerk.Configuration.ConfigurationBuilder;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;
using RoboClerkConfiguration = RoboClerk.Configuration.Configuration;

namespace RoboClerk.Server.Services.Configuration
{
    /// <summary>Reads and persists the configuration of one loaded project.</summary>
    internal sealed class ProjectConfigurationService(
        IConfiguration baseConfiguration, IConfiguration configuration, IFileProviderPlugin fileProvider, string projectPath)
    {
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        private string ConfigurationPath => ProjectPaths.GetConfigurationPath(projectPath, fileProvider);

        // The builder mutates its input and a loaded project cannot be loaded a second time.
        private static RoboClerkConfiguration CloneBase(IConfiguration baseConfiguration) =>
            baseConfiguration is RoboClerkConfiguration serverConfig
                ? serverConfig.Clone()
                : throw new InvalidOperationException("Configuration service is not of expected type");

        public static RoboClerkConfiguration CreateSharePointConfiguration(IConfiguration baseConfiguration, LoadProjectRequest request)
        {
            var sharePoint = CloneBase(baseConfiguration);
            sharePoint.AddOrUpdateConfigOverride("SPDriveId", request.SPDriveId);
            if (!string.IsNullOrEmpty(request.SPSiteUrl))
                sharePoint.AddOrUpdateConfigOverride("SPSiteUrl", request.SPSiteUrl);
            return sharePoint;
        }

        private static RoboClerkConfiguration Read(RoboClerkConfiguration projectBase, IFileProviderPlugin fileProvider,
            string configurationPath, string projectId)
        {
            var loaded = ConfigurationBuilder.FromExisting(projectBase)
                .WithProjectConfig(fileProvider, configurationPath)
                .Build();
            loaded.ProjectID = projectId;
            return loaded;
        }

        public static RoboClerkConfiguration Load(IConfiguration baseConfiguration, IFileProviderPlugin fileProvider,
            string configurationPath, LoadProjectRequest request, string projectId) =>
            Read(CreateSharePointConfiguration(baseConfiguration, request), fileProvider, configurationPath, projectId);

        public RoboClerkConfiguration Reload()
        {
            var projectBase = CloneBase(baseConfiguration);
            foreach (var key in new[] { "SPDriveId", "SPSiteUrl" })
            {
                if (configuration.IsConfigOverridden(key))
                    projectBase.AddOrUpdateConfigOverride(key, configuration.GetConfigOverrideValue(key));
            }
            return Read(projectBase, fileProvider, ConfigurationPath, configuration.ProjectID);
        }

        public string GetContent() => fileProvider.ReadAllText(ConfigurationPath);

        public Dictionary<string, string> GetValues() => configuration.ConfigVals.ToDictionary();

        public ConfigurationValidationResult Validate(string content)
        {
            try
            {
                ConfigurationBuilder.FromExisting(CloneBase(baseConfiguration))
                    .WithProjectConfig(content)
                    .Build();
                return new ConfigurationValidationResult { IsValid = true };
            }
            catch (Exception ex)
            {
                var errors = new List<string> { $"Configuration validation failed: {ex.Message}" };
                if (ex.InnerException != null)
                    errors.Add($"Details: {ex.InnerException.Message}");

                return new ConfigurationValidationResult { IsValid = false, Errors = errors };
            }
        }

        public async Task<ConfigurationUpdateResult> UpdateValuesAsync(Dictionary<string, string> values)
        {
            try
            {
                var path = ConfigurationPath;
                var model = TomlSerializer.Deserialize<TomlTable>(fileProvider.ReadAllText(path))!;
                // The add-in sends the complete table, including an empty table to clear all values.
                var updates = new Dictionary<string, string>(values);
                var table = new TomlTable();
                foreach (var (key, value) in updates)
                    table[key] = value;
                model["ConfigValues"] = table;

                await fileProvider.WriteAllTextAsync(path, TomlSerializer.Serialize(model));

                // Existing content creators share this instance. Publish only after a successful write.
                configuration.ConfigVals.ReplaceAll(updates);

                logger.Info("Updated configuration values for project {ProjectId}", configuration.ProjectID);
                return new ConfigurationUpdateResult { Success = true, UpdatedKeys = [.. updates.Keys] };
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Failed to update configuration values for project {ProjectId}", configuration.ProjectID);
                return new ConfigurationUpdateResult { Success = false, Error = $"Failed to update configuration values: {ex.Message}" };
            }
        }

        public async Task<ConfigurationUpdateResult> SaveAsync(string content)
        {
            try
            {
                await fileProvider.WriteAllTextAsync(ConfigurationPath, content);
                logger.Info("Saved configuration for project {ProjectId}", configuration.ProjectID);
                return new ConfigurationUpdateResult { Success = true, UpdatedKeys = ["ALL"], RequiresProjectReload = true };
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Failed to save configuration for project {ProjectId}", configuration.ProjectID);
                return new ConfigurationUpdateResult { Success = false, Error = $"Failed to update configuration: {ex.Message}" };
            }
        }
    }
}
