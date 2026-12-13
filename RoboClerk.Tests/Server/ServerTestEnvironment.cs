using System;
using System.Collections.Generic;

namespace RoboClerk.Tests.Server
{
    // Use only in non-parallel fixtures. The loader reads process-wide settings even without a TOML file.
    internal sealed class ServerTestEnvironment : IDisposable
    {
        private readonly Dictionary<string, string> previous = new();

        internal ServerTestEnvironment()
        {
            string[] keys =
            [
                "ROBOCLERK_HTTP_PORT", "ROBOCLERK_HOST_ADDRESS", "ROBOCLERK_LOG_LEVEL",
                "ROBOCLERK_CORS_ORIGINS", "SP_CLIENT_ID", "SP_TENANT_ID", "SP_CLIENT_SECRET",
                "GIT_GITHUB_TOKEN", "GIT_GITLAB_TOKEN", "GIT_AZURE_DEVOPS_PAT", "GIT_BITBUCKET_TOKEN",
                "GIT_CLONE_TIMEOUT",
                // HTTPS redirection checks host configuration before the listening addresses.
                "HTTPS_PORT", "ASPNETCORE_HTTPS_PORT", "DOTNET_HTTPS_PORT",
                "ANCM_HTTPS_PORT", "ASPNETCORE_ANCM_HTTPS_PORT", "DOTNET_ANCM_HTTPS_PORT"
            ];
            foreach (var key in keys)
            {
                previous[key] = Environment.GetEnvironmentVariable(key);
                Environment.SetEnvironmentVariable(key, null);
            }
        }

        public void Dispose()
        {
            foreach (var (key, value) in previous)
                Environment.SetEnvironmentVariable(key, value);
            previous.Clear();
        }
    }
}
