namespace RoboClerk.Server.Configuration
{
    internal static class SharePointSettingsResolver
    {
        private const string ClientId = "SPClientId";
        private const string TenantId = "SPTenantId";
        private const string ClientSecret = "SPClientSecret";
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        internal static void ApplyServerOverrides(SharePointSettings settings, IReadOnlyDictionary<string, string>? overrides)
        {
            // The Word endpoint uses the server IDs. Explicit provider IDs apply only to the core.
            settings.ClientId = ReadEnvironmentSetting("SP_CLIENT_ID", settings.ClientId);
            settings.TenantId = ReadEnvironmentSetting("SP_TENANT_ID", settings.TenantId);

            var secret = overrides?.GetValueOrDefault(ClientSecret);
            settings.ClientSecret = string.IsNullOrEmpty(secret)
                ? ReadEnvironmentSetting("SP_CLIENT_SECRET", string.Empty)
                : secret;
        }

        internal static Dictionary<string, string> CreateCoreOverrides(
            SharePointSettings settings, IReadOnlyDictionary<string, string> overrides)
        {
            // The core builder retains this mutable dictionary. Each load must own its copy.
            var coreOverrides = new Dictionary<string, string>(overrides);

            // Explicitly empty provider IDs suppress fallback just like other explicit values.
            if (!string.IsNullOrEmpty(settings.ClientId))
                coreOverrides.TryAdd(ClientId, settings.ClientId);
            if (!string.IsNullOrEmpty(settings.TenantId))
                coreOverrides.TryAdd(TenantId, settings.TenantId);

            // An empty command-line secret can fall back to the environment for both consumers.
            if (!string.IsNullOrEmpty(settings.ClientSecret))
                coreOverrides[ClientSecret] = settings.ClientSecret;

            return coreOverrides;
        }

        private static string ReadEnvironmentSetting(string name, string fallback)
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(value))
                return fallback;

            logger.Info("SharePoint setting loaded from environment variable {Variable}", name);
            return value;
        }
    }
}
