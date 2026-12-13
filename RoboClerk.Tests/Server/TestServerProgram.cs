using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using RoboClerk.ContentCreators;
using RoboClerk.Core.Configuration;
using RoboClerk.Server.Configuration;
using RoboClerk.Server.Services;
using RoboClerk.Server.Services.Projects;
using System;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using static RoboClerk.Tests.Server.ProjectConfigurationTestData;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    public class TestServerProgram : ServerStartupTestBase
    {
        private const string SharePointToml = """
            [SharePoint]
            ClientId = "file-client"
            TenantId = "file-tenant"
            ClientSecret = "ignored-file-secret"
            """;

        [UnitTestAttribute(
            Identifier = "76725d07-f1d3-4527-8b52-d5bcc38d9827",
            Purpose = "Start without arguments using the two configuration files staged beside the server assembly",
            PostCondition = "The server reads its port and the core loads the staged output format without injecting credentials")]
        [Test]
        public void NoArguments_UsesAssemblyRelativeConfigurationFiles()
        {
            var directory = Files.Path.GetDirectoryName(typeof(ServerConfiguration).Assembly.Location);
            Files.AddFile(Files.Path.Combine(directory, "RoboClerk.Server.toml"),
                new MockFileData("[Server]\nHttpPort = 8123"));
            Files.AddFile(Files.Path.Combine(directory, "RoboClerk_input", "RoboClerkConfig", "RoboClerk.toml"),
                new MockFileData(BaseConfigurationToml));

            var app = BuildWithArguments();

            var core = app.Services.GetRequiredService<IConfiguration>();
            Assert.That(app.Urls, Does.Contain("http://localhost:8123"));
            Assert.That(core.OutputFormat, Is.EqualTo("DOCX"));
            Assert.That(core.IsConfigOverridden("SPClientId"), Is.False);
            Assert.That(core.IsConfigOverridden("SPTenantId"), Is.False);
            Assert.That(core.IsConfigOverridden("SPClientSecret"), Is.False);
        }

        [UnitTestAttribute(
            Identifier = "6a61b1a7-5fab-456d-8eab-12c38edf0336",
            Purpose = "Pass long file switches and comma-separated groups of repeated overrides to both configuration readers",
            PostCondition = "The last value for each key wins and a plugin option containing spaces reaches the core intact")]
        [Test]
        public void LongSwitches_LastOverrideWinsForServerAndCore()
        {
            Files.AddFile(ServerPath, new MockFileData("[Server]\nHttpPort = 8000\nHostAddress = 'file-host'"));
            Files.AddFile(CorePath, new MockFileData(BaseConfigurationToml));

            var app = BuildWithArguments("--serverConfigurationFile", ServerPath, "--configurationFile", CorePath,
                "--options", "Server.HttpPort=8001", "OutputFormat=HTML", ",",
                "Server.HttpPort=8002", "OutputFormat=ADOC", "PluginValue=one two");

            var core = app.Services.GetRequiredService<IConfiguration>();
            Assert.That(app.Urls, Does.Contain("http://file-host:8002"));
            Assert.That(core.OutputFormat, Is.EqualTo("ADOC"));
            Assert.That(core.GetConfigOverrideValue("PluginValue"), Is.EqualTo("one two"));
        }

        [UnitTestAttribute(
            Identifier = "40c79abd-b60e-4152-986b-e9cd5eedc0d8",
            Purpose = "Combine file settings, command-line overrides and a server environment override",
            PostCondition = "The environment port wins, the command-line host wins and the configured HTTPS port is retained")]
        [Test]
        public void ServerSettings_EnvironmentOverridesCommandLineWhichOverridesFile()
        {
            Environment.SetEnvironmentVariable("ROBOCLERK_HTTP_PORT", "8202");

            var app = BuildServer("""
                [Server]
                HostAddress = "file-host"
                HttpPort = 8200
                HttpsPort = 8443
                """, "Server.HttpPort=8201", "Server.HostAddress=cli-host");

            Assert.That(app.Urls, Is.EquivalentTo(new[] { "http://cli-host:8202", "https://cli-host:8443" }));
        }

        [UnitTestAttribute(
            Identifier = "21523cd7-bd54-491a-8757-71d85163602a",
            Purpose = "Load SharePoint settings from the server file with no other credential sources",
            PostCondition = "The file provider inherits the two IDs but neither configuration accepts a secret from TOML")]
        [Test]
        public void SharePointFileSettings_ForwardIdsOnly()
        {
            var app = BuildServer(SharePointToml);

            var core = app.Services.GetRequiredService<IConfiguration>();
            Assert.That(core.GetConfigOverrideValue("SPClientId"), Is.EqualTo("file-client"));
            Assert.That(core.GetConfigOverrideValue("SPTenantId"), Is.EqualTo("file-tenant"));
            Assert.That(core.IsConfigOverridden("SPClientSecret"), Is.False);
            Assert.That(app.Services.GetRequiredService<ServerConfiguration>().SharePoint.ClientSecret, Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "146c31e0-75fa-4201-9c2a-2d0f4934cbb0",
            Purpose = "Compare SharePoint settings used by the Word endpoint and file provider when all sources supply credentials",
            PostCondition = "The server takes environment IDs, the provider keeps explicit IDs and both use the command-line secret")]
        [Test]
        public void SharePointCommandLineIds_AffectProviderOnly_SecretIsShared()
        {
            Environment.SetEnvironmentVariable("SP_CLIENT_ID", "env-client");
            Environment.SetEnvironmentVariable("SP_TENANT_ID", "env-tenant");
            Environment.SetEnvironmentVariable("SP_CLIENT_SECRET", "env-secret");

            var app = BuildServer(SharePointToml,
                "SPClientId=cli-client", "SPTenantId=cli-tenant", "SPClientSecret=cli-secret");

            var server = app.Services.GetRequiredService<ServerConfiguration>().SharePoint;
            var core = app.Services.GetRequiredService<IConfiguration>();
            Assert.That(server.ClientId, Is.EqualTo("env-client"));
            Assert.That(server.TenantId, Is.EqualTo("env-tenant"));
            Assert.That(core.GetConfigOverrideValue("SPClientId"), Is.EqualTo("cli-client"));
            Assert.That(core.GetConfigOverrideValue("SPTenantId"), Is.EqualTo("cli-tenant"));
            Assert.That(server.ClientSecret, Is.EqualTo("cli-secret"));
            Assert.That(core.GetConfigOverrideValue("SPClientSecret"), Is.EqualTo(server.ClientSecret));
        }

        [UnitTestAttribute(
            Identifier = "49a8b8ef-a694-447a-8c20-22464debfb1f",
            Purpose = "Distinguish an explicitly empty provider ID from a missing ID and an empty command-line secret",
            PostCondition = "The empty client ID is retained while the tenant and shared secret fall back to environment values")]
        [Test]
        public void SharePointEmptyOverrides_OnlyTheSecretFallsBack()
        {
            Environment.SetEnvironmentVariable("SP_TENANT_ID", "env-tenant");
            Environment.SetEnvironmentVariable("SP_CLIENT_SECRET", "env-secret");

            var app = BuildServer(SharePointToml, "SPClientId=", "SPClientSecret=");

            var core = app.Services.GetRequiredService<IConfiguration>();
            Assert.That(core.GetConfigOverrideValue("SPClientId"), Is.Empty);
            Assert.That(core.GetConfigOverrideValue("SPTenantId"), Is.EqualTo("env-tenant"));
            Assert.That(app.Services.GetRequiredService<ServerConfiguration>().SharePoint.ClientSecret, Is.EqualTo("env-secret"));
            Assert.That(core.GetConfigOverrideValue("SPClientSecret"), Is.EqualTo("env-secret"));
        }

        [UnitTestAttribute(
            Identifier = "0622733a-ce7e-447b-ab92-c1b27b3e98d8",
            Purpose = "Start with a missing optional server configuration file and a valid core file",
            PostCondition = "Command-line options still apply on top of the default settings")]
        [Test]
        public void MissingServerFile_AppliesOverridesToDefaults()
        {
            Files.AddFile(CorePath, new MockFileData(BaseConfigurationToml));

            var app = BuildWithArguments("-s", ServerPath, "-c", CorePath, "-o", "Server.UseHttpsRedirection=false");

            Assert.That(app.Urls, Is.EqualTo(new[] { "http://localhost:51046" }));
        }

        [UnitTestAttribute(
            Identifier = "51e4e79b-c802-40b5-8eec-b31c6c6cdc91",
            Purpose = "Start with malformed server TOML while environment and command-line settings are present",
            PostCondition = "The host still applies both sources of overrides and registers the core configuration")]
        [Test]
        public void InvalidServerFile_PreservesEnvironmentAndCommandLineOverrides()
        {
            Environment.SetEnvironmentVariable("ROBOCLERK_HOST_ADDRESS", "env-host");

            var app = BuildServer("[Server", "Server.HttpPort=8312");

            Assert.That(app.Urls, Does.Contain("http://env-host:8312"));
            Assert.That(app.Services.GetRequiredService<IConfiguration>().OutputFormat, Is.EqualTo("DOCX"));
        }

        [UnitTestAttribute(
            Identifier = "b559fee4-8749-42c0-972d-45ba0919ab11",
            Purpose = "Request a core configuration file that does not exist",
            PostCondition = "Startup fails and identifies the missing file")]
        [Test]
        public void MissingCoreFile_StopsStartup()
        {
            var error = Assert.Throws<FileNotFoundException>(() => BuildWithArguments("-c", CorePath));

            Assert.That(error.Message, Does.Contain(CorePath));
        }

        [UnitTestAttribute(
            Identifier = "8166c0cd-36e9-4122-b25a-03c388b0c070",
            Purpose = "Request a malformed core configuration file",
            PostCondition = "Startup fails with a parsing error that identifies the file")]
        [Test]
        public void InvalidCoreFile_StopsStartup()
        {
            Files.AddFile(CorePath, new MockFileData("PluginDirs = ["));

            var error = Assert.Throws<InvalidOperationException>(() => BuildWithArguments("-c", CorePath));

            Assert.That(error.Message, Does.Contain(CorePath));
        }

        [UnitTestAttribute(
            Identifier = "a588ea29-410a-4779-8307-5eefbe8bf1dc",
            Purpose = "Pass an option without a key-value separator through server startup",
            PostCondition = "Startup fails with a command-line parsing error")]
        [Test]
        public void MissingEqualsSign_StopsStartup()
        {
            var error = Assert.Throws<ArgumentException>(() => BuildServer("", "InvalidOption"));

            Assert.That(error.Message, Does.Contain("<IDENTIFIER>=<VALUE>"));
            Assert.That(error.Message, Does.Not.Contain("InvalidOption"));
        }

        [UnitTestAttribute(
            Identifier = "0155f980-6159-4dcc-92ad-664fea3b5170",
            Purpose = "Pass padded credentials and a URL with query parameters to the server and its plugins",
            PostCondition = "Both configurations receive the full secret and the core retains each complete plugin value")]
        [Test]
        public void AdditionalEqualsSigns_PreserveCredentialsAndQueryParameters()
        {
            const string endpoint = "https://example.test/issues?project=42&state=open";
            var app = BuildServer(SharePointToml,
                "SPClientSecret=sample-secret==", "AccessToken=sample-token=", $"RedmineAPIEndpoint={endpoint}");

            var core = app.Services.GetRequiredService<IConfiguration>();
            Assert.That(app.Services.GetRequiredService<ServerConfiguration>().SharePoint.ClientSecret, Is.EqualTo("sample-secret=="));
            Assert.That(core.GetConfigOverrideValue("SPClientSecret"), Is.EqualTo("sample-secret=="));
            Assert.That(core.GetConfigOverrideValue("AccessToken"), Is.EqualTo("sample-token="));
            Assert.That(core.GetConfigOverrideValue("RedmineAPIEndpoint"), Is.EqualTo(endpoint));
            Assert.That(app.Configuration["SPClientSecret"], Is.Not.EqualTo("sample-secret=="));
            Assert.That(app.Configuration["AccessToken"], Is.Not.EqualTo("sample-token="));
        }

        [UnitTestAttribute(
            Identifier = "14bd690a-a6f9-4112-aab6-6c98ce9619a1",
            Purpose = "Reject an unrecognized switch alongside valid configuration arguments",
            PostCondition = "Startup fails with the unsupported switch identified before a partial host can be built")]
        [Test]
        public void UnknownSwitch_StopsStartupAndIdentifiesSwitch()
        {
            Files.AddFile(ServerPath, new MockFileData("[Server]\nHttpPort = 8210"));
            Files.AddFile(CorePath, new MockFileData(BaseConfigurationToml));

            var error = Assert.Throws<ArgumentException>(() =>
                BuildWithArguments("-s", ServerPath, "-c", CorePath, "--verbose"));

            Assert.That(error.Message, Does.Contain("verbose").And.Contain("--help"));
        }

        [UnitTestAttribute(
            Identifier = "7f87c186-022a-4867-a620-9d7436f655be",
            Purpose = "Check the service lifetimes and project boundaries of a fully built server",
            PostCondition = "Shared services are singletons, local file services are transient and project services stay out of the root container")]
        [Test]
        public void RootServices_ShareServerStateAndExcludeProjectServices()
        {
            var services = BuildServer("").Services;
            using var scope = services.CreateScope();

            AssertSingleton<ServerConfiguration>();
            AssertSingleton<IConfiguration>();
            AssertSingleton<IPluginLoader>();
            AssertSingleton<IProjectManager>();
            AssertSingleton<IProjectServiceProviderFactory>();
            AssertSingleton<IContentCreatorMetadataService>();
            AssertSingleton<ISharePointService>();
            AssertTransient<IFileProviderPlugin>();
            AssertTransient<IFileSystem>();
            Assert.That(services.GetService<IContentCreatorFactory>(), Is.Null);
            Assert.That(services.GetService<ITraceabilityAnalysis>(), Is.Null);

            void AssertSingleton<T>() where T : class =>
                Assert.That(services.GetRequiredService<T>(), Is.SameAs(scope.ServiceProvider.GetRequiredService<T>()));

            void AssertTransient<T>() where T : class =>
                Assert.That(services.GetRequiredService<T>(), Is.Not.SameAs(services.GetRequiredService<T>()));
        }
    }
}
