using NSubstitute;
using NUnit.Framework;
using RoboClerk.Core.Configuration;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Configuration;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Threading.Tasks;
using Tomlyn;
using Tomlyn.Model;
using static RoboClerk.Tests.Server.ProjectConfigurationTestData;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    public class TestProjectConfigurationService
    {
        // The loaded location can differ from ProjectRoot in the TOML.
        private const string ProjectPath = "sp://site/loaded";
        private const string ConfigPath = ProjectPath + "/RoboClerkConfig/projectConfig.toml";
        private IConfiguration server;
        private IConfiguration project;
        private IFileProviderPlugin files;
        private ProjectConfigurationService service;
        private string stored;

        [SetUp]
        public void Setup()
        {
            server = CreateBaseConfiguration(new MockFileSystem());
            files = Substitute.For<IFileProviderPlugin>();
            files.Combine(Arg.Any<string[]>()).Returns(call => string.Join("/", call.Arg<string[]>()));
            stored = GetValidProjectConfig();
            files.ReadAllText(ConfigPath).Returns(_ => stored);
            files.WriteAllTextAsync(ConfigPath, Arg.Any<string>()).Returns(call =>
            {
                stored = call.ArgAt<string>(1);
                return Task.CompletedTask;
            });

            var request = new LoadProjectRequest
            {
                ProjectPath = ProjectPath,
                SPDriveId = "drive-1",
                SPSiteUrl = "https://site.sharepoint.com"
            };
            project = ProjectConfigurationService.Load(server, files, ConfigPath, request, "project-1");
            service = new ProjectConfigurationService(server, project, files, ProjectPath);
            files.ClearReceivedCalls();
        }

        [UnitTestAttribute(
            Identifier = "7e7bbf90-1186-429d-a974-b641aa6bf1f8",
            Purpose = "Prepare the provider and load a project when the request supplies a drive but omits the site URL",
            PostCondition = "Both inherit the server's site URL and the request's drive without changing the server")]
        [Test]
        public void Load_NoSiteUrl_PreservesServerOverrideForProviderAndProject()
        {
            server.AddOrUpdateConfigOverride("SPSiteUrl", "https://default.sharepoint.com");
            var request = new LoadProjectRequest { ProjectPath = ProjectPath, SPDriveId = "drive-2" };

            var provider = ProjectConfigurationService.CreateSharePointConfiguration(server, request);
            var loaded = ProjectConfigurationService.Load(server, files, ConfigPath, request, "project-2");

            foreach (var config in new[] { provider, loaded })
            {
                Assert.That(config.GetConfigOverrideValue("SPDriveId"), Is.EqualTo("drive-2"));
                Assert.That(config.GetConfigOverrideValue("SPSiteUrl"), Is.EqualTo("https://default.sharepoint.com"));
            }
            Assert.That(server.IsConfigOverridden("SPDriveId"), Is.False);
        }

        [UnitTestAttribute(
            Identifier = "9cd812bf-3242-4b00-b912-8682712bd5d8",
            Purpose = "Validate settings when the server configuration cannot be cloned by the project builder",
            PostCondition = "Validation reports the unavailable configuration instead of silently skipping the project checks")]
        [Test]
        public void Validate_UnsupportedServerConfiguration_ReportsError()
        {
            var unsupported = new ProjectConfigurationService(Substitute.For<IConfiguration>(), project, files, ProjectPath);

            var result = unsupported.Validate(GetValidProjectConfig());

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Errors, Has.Some.Contains("Configuration service"));
            Assert.That(files.ReceivedCalls(), Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "022ecfe2-efe0-4845-ac2c-61f2272ed818",
            Purpose = "Reload changed project settings using the original SharePoint location and project identity",
            PostCondition = "Only the new configuration has the changed values and the server has no project overrides")]
        [Test]
        public void Reload_PreservesIdentityAndIsolatesProjectSettings()
        {
            stored = stored.Replace("Acme Inc.", "Updated Company");
            var reloaded = service.Reload();

            files.Received(1).ReadAllText(ConfigPath);
            Assert.That(reloaded.ProjectID, Is.EqualTo("project-1"));
            Assert.That(reloaded.GetConfigOverrideValue("SPDriveId"), Is.EqualTo("drive-1"));
            Assert.That(reloaded.GetConfigOverrideValue("SPSiteUrl"), Is.EqualTo("https://site.sharepoint.com"));
            Assert.That(reloaded.ConfigVals.GetValue("CompanyName"), Is.EqualTo("Updated Company"));
            Assert.That(project.ConfigVals.GetValue("CompanyName"), Is.EqualTo("Acme Inc."));
            Assert.That(server.IsConfigOverridden("SPDriveId"), Is.False);
            Assert.That(server.IsConfigOverridden("SPSiteUrl"), Is.False);
        }

        [UnitTestAttribute(
            Identifier = "cb6840f3-a00b-43e3-9ac8-069401b811ba",
            Purpose = "Reload a project with only a drive override",
            PostCondition = "The original drive is preserved and no site override is introduced")]
        [Test]
        public void Reload_MissingSiteOverride_RemainsUnset()
        {
            var request = new LoadProjectRequest { ProjectPath = ProjectPath, SPDriveId = "other-drive" };
            var current = ProjectConfigurationService.Load(server, files, ConfigPath, request, "other-project");

            var reloaded = new ProjectConfigurationService(server, current, files, ProjectPath).Reload();

            Assert.That(reloaded.GetConfigOverrideValue("SPDriveId"), Is.EqualTo("other-drive"));
            Assert.That(reloaded.IsConfigOverridden("SPSiteUrl"), Is.False);
        }

        [UnitTestAttribute(
            Identifier = "d4277bcf-d6d6-414e-ba57-9d5cd587dd8c",
            Purpose = "Clear every configuration value through an empty replacement dictionary",
            PostCondition = "The project remains loadable with an empty ConfigValues table and no live values")]
        [Test]
        public async Task UpdateValuesAsync_EmptyReplacement_KeepsRequiredTable()
        {
            var result = await service.UpdateValuesAsync([]);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.UpdatedKeys, Is.Empty);
            Assert.That(result.RequiresProjectReload, Is.False);
            Assert.That(service.GetValues(), Is.Empty);
            Assert.That(service.Reload().ConfigVals.Keys, Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "cc033aac-c6b3-4838-a1ed-6fabaaa1f315",
            Purpose = "Read live values while a configuration write is pending and change the caller's dictionary",
            PostCondition = "Readers see the original values until the write completes and then see exactly the submitted snapshot")]
        [Test]
        public async Task UpdateValuesAsync_PendingWrite_PublishesSavedSnapshotAfterCompletion()
        {
            var write = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            files.WriteAllTextAsync(ConfigPath, Arg.Any<string>()).Returns(write.Task);
            var original = project.ConfigVals;
            var previousKeys = original.Keys;
            var values = new Dictionary<string, string> { ["CompanyName"] = "Submitted" };

            var update = service.UpdateValuesAsync(values);
            Assert.That(original.GetValue("CompanyName"), Is.EqualTo("Acme Inc."));
            values.Clear();
            write.SetResult();
            var result = await update;

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.UpdatedKeys, Is.EqualTo(new[] { "CompanyName" }));
            Assert.That(previousKeys, Does.Contain("SoftwareVersion"));
            Assert.That(original.Keys, Is.EqualTo(result.UpdatedKeys));
            Assert.That(original.GetValue("CompanyName"), Is.EqualTo("Submitted"));
            await files.Received(1).WriteAllTextAsync(ConfigPath, Arg.Is<string>(text => text.Contains("Submitted")));
        }

        [UnitTestAttribute(
            Identifier = "9841d887-9387-4c91-ba03-32187a0ff9be",
            Purpose = "Replace a non-table ConfigValues entry in a file edited outside the loaded project",
            PostCondition = "A valid table is saved with an empty string and a multiline value while other settings survive")]
        [Test]
        public async Task UpdateValuesAsync_NonTableEntry_WritesReplacementTable()
        {
            stored = "ProjectName = \"Other\"\nConfigValues = false";
            var values = new Dictionary<string, string> { ["Empty"] = "", ["Notes"] = "First\nSecond" };

            var result = await service.UpdateValuesAsync(values);

            Assert.That(result.Success, Is.True, result.Error);
            var saved = TomlSerializer.Deserialize<TomlTable>(stored);
            Assert.That(saved["ProjectName"], Is.EqualTo("Other"));
            var table = (TomlTable)saved["ConfigValues"];
            Assert.That(table["Empty"], Is.EqualTo(""));
            Assert.That(table["Notes"], Is.EqualTo(values["Notes"]));
            Assert.That(service.GetValues(), Is.EqualTo(values));
        }

        [UnitTestAttribute(
            Identifier = "2b7a505a-6ace-4fb3-86cc-2bf3110aa35d",
            Purpose = "Attempt to update values when the stored TOML can no longer be parsed",
            PostCondition = "The service reports a failure without overwriting the file or changing live values")]
        [Test]
        public async Task UpdateValuesAsync_MalformedStoredContent_LeavesProjectAlone()
        {
            var before = service.GetValues();
            stored = "[ConfigValues";

            var result = await service.UpdateValuesAsync([]);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.Not.Empty);
            Assert.That(service.GetValues(), Is.EqualTo(before));
            await files.DidNotReceive().WriteAllTextAsync(Arg.Any<string>(), Arg.Any<string>());
        }
    }
}
