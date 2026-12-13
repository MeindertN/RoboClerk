using NSubstitute;
using NUnit.Framework;
using RoboClerk.Server;
using RoboClerk.Server.Configuration;
using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using static RoboClerk.Tests.Server.ProjectConfigurationTestData;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    internal class TestStartupConfigurationLoader : ServerStartupTestBase
    {
        private StartupConfigurationLoader loader;

        [SetUp]
        public void SetUpLoader()
        {
            loader = new StartupConfigurationLoader(Files, Substitute.For<NLog.ILogger>());
        }

        [UnitTestAttribute(
            Identifier = "8fe27ce7-9316-4971-adaa-ddf8081d8097",
            Purpose = "Start while another process holds the optional server file open for exclusive access",
            PostCondition = "Defaults, command-line settings and environment overrides still reach the server and core")]
        [Test]
        public void UnreadableServerFile_StillAppliesOverridesToDefaults()
        {
            Files.AddFile(CorePath, new MockFileData(BaseConfigurationToml));
            Files.AddFile(ServerPath, new MockFileData("[Server]\nHttpPort = 8123") { AllowedFileShare = FileShare.None });
            Environment.SetEnvironmentVariable("SP_TENANT_ID", "environment-tenant");
            var command = new ServerCommandLine(CorePath, ServerPath, new() { ["Server.HostAddress"] = "cli-host" });

            var (server, core) = loader.Load(command);

            Assert.That(server.Server.HttpPort, Is.EqualTo(new ServerSettings().HttpPort));
            Assert.That(server.Server.HostAddress, Is.EqualTo("cli-host"));
            Assert.That(server.SharePoint.TenantId, Is.EqualTo("environment-tenant"));
            Assert.That(core.GetConfigOverrideValue("SPTenantId"), Is.EqualTo("environment-tenant"));
        }

        [UnitTestAttribute(
            Identifier = "98ea8c6a-ec25-4374-8e8f-18f4d54423ba",
            Purpose = "Reuse parsed arguments after the SharePoint environment changes and the first core configuration is edited",
            PostCondition = "Each load retains its own credentials and the parsed arguments keep only the original overrides")]
        [Test]
        public void RepeatedLoads_KeepOverridesAndCredentialsIndependent()
        {
            Files.AddFile(CorePath, new MockFileData(BaseConfigurationToml));
            var command = ServerCommandLine.Parse(
                ["-c", CorePath, "-s", ServerPath, "-o", "PluginValue=original"], TextWriter.Null);

            Environment.SetEnvironmentVariable("SP_CLIENT_ID", "first-client");
            Environment.SetEnvironmentVariable("SP_CLIENT_SECRET", "first-secret");
            var first = loader.Load(command);
            first.Core.AddOrUpdateConfigOverride("PluginValue", "edited");

            Environment.SetEnvironmentVariable("SP_CLIENT_ID", "second-client");
            Environment.SetEnvironmentVariable("SP_CLIENT_SECRET", "second-secret");
            var second = loader.Load(command);

            Assert.That(command.Overrides, Has.Count.EqualTo(1));
            Assert.That(command.Overrides["PluginValue"], Is.EqualTo("original"));
            Assert.That(first.Server.SharePoint.ClientId, Is.EqualTo("first-client"));
            Assert.That(first.Core.GetConfigOverrideValue("SPClientSecret"), Is.EqualTo("first-secret"));
            Assert.That(second.Core.GetConfigOverrideValue("SPClientId"), Is.EqualTo("second-client"));
            Assert.That(second.Core.GetConfigOverrideValue("SPClientSecret"), Is.EqualTo("second-secret"));
            Assert.That(second.Core.GetConfigOverrideValue("PluginValue"), Is.EqualTo("original"));
        }

        [UnitTestAttribute(
            Identifier = "4de01558-1d05-4954-bac2-f5a73a21af66",
            Purpose = "Pass an empty tenant ID and secret with only server file IDs available",
            PostCondition = "The provider inherits the client ID but keeps both explicitly empty values and the server keeps its own tenant")]
        [Test]
        public void ExplicitEmptyValues_SuppressProviderDefaultsWithoutAnEnvironmentSecret()
        {
            Files.AddFile(CorePath, new MockFileData(BaseConfigurationToml));
            Files.AddFile(ServerPath, new MockFileData("""
                [SharePoint]
                ClientId = "file-client"
                TenantId = "file-tenant"
                """));
            var command = new ServerCommandLine(CorePath, ServerPath,
                new() { ["SPTenantId"] = "", ["SPClientSecret"] = "" });

            var (server, core) = loader.Load(command);

            Assert.That(server.SharePoint.TenantId, Is.EqualTo("file-tenant"));
            Assert.That(server.SharePoint.ClientSecret, Is.Empty);
            Assert.That(core.GetConfigOverrideValue("SPClientId"), Is.EqualTo("file-client"));
            Assert.That(core.ConfigOverrideOrDefault("SPTenantId", "plugin-tenant"), Is.Empty);
            Assert.That(core.ConfigOverrideOrDefault("SPClientSecret", "plugin-secret"), Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "54933c9d-837b-4539-a56d-8413ded5b7c1",
            Purpose = "Retry startup after a required core file is restored and the previous environment credentials are removed",
            PostCondition = "The failed load leaves no SharePoint overrides behind and the retry allows provider defaults")]
        [Test]
        public void FailedCoreLoad_DoesNotRetainResolvedCredentialsForRetry()
        {
            var command = new ServerCommandLine(CorePath, ServerPath, new());
            Environment.SetEnvironmentVariable("SP_TENANT_ID", "temporary-tenant");
            Environment.SetEnvironmentVariable("SP_CLIENT_SECRET", "temporary-secret");

            Assert.Throws<FileNotFoundException>(() => loader.Load(command));
            Assert.That(command.Overrides, Is.Empty);

            Environment.SetEnvironmentVariable("SP_TENANT_ID", null);
            Environment.SetEnvironmentVariable("SP_CLIENT_SECRET", null);
            Files.AddFile(CorePath, new MockFileData(BaseConfigurationToml));
            var (server, core) = loader.Load(command);

            Assert.That(server.SharePoint.ClientSecret, Is.Empty);
            Assert.That(core.ConfigOverrideOrDefault("SPTenantId", "plugin-tenant"), Is.EqualTo("plugin-tenant"));
            Assert.That(core.ConfigOverrideOrDefault("SPClientSecret", "plugin-secret"), Is.EqualTo("plugin-secret"));
        }
    }
}
