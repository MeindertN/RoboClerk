using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RoboClerk.Server.Services.Projects
{
    internal static class ProjectPaths
    {
        private const string ConfigDirectory = "RoboClerkConfig";
        private const string ConfigFile = "projectConfig.toml";

        // The initial path also keys the project cache, before the project provider exists.
        internal static string GetInitialConfigurationPath(string? projectPath) =>
            $"{projectPath}/{ConfigDirectory}/{ConfigFile}";

        internal static string GetConfigurationPath(string projectPath, IFileProviderPlugin fileProvider) =>
            fileProvider.Combine(projectPath, ConfigDirectory, ConfigFile);

        internal static string NormalizePath(string? path)
        {
            if (string.IsNullOrEmpty(path))
                return string.Empty;

            // Keep the scheme separate so that collapsing separators preserves sp:// and https://.
            var normalized = path.Replace('\\', '/');
            var scheme = Regex.Match(normalized, @"^([a-zA-Z]+)://+");
            var remainder = Regex.Replace(normalized[scheme.Length..], "/+", "/").TrimEnd('/');
            return scheme.Success ? $"{scheme.Groups[1].Value}://{remainder}" : remainder;
        }

        internal static bool IsSharePointPath(string? path) =>
            path?.StartsWith("sp://", StringComparison.OrdinalIgnoreCase) == true;

        internal static string GenerateProjectIdentifier(string driveId, string configFilePath)
        {
            // Existing project IDs depend on retaining repeated interior slashes in the hash input.
            var path = configFilePath.Trim('/').Replace('\\', '/');
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{driveId}:{path}"));
            return $"sp-{Convert.ToHexStringLower(hash.AsSpan(0, 8))}";
        }
    }
}
