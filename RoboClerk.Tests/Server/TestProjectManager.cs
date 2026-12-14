using NUnit.Framework;
using NSubstitute;
using RoboClerk.Server.Services;
using RoboClerk.Server.Configuration;
using RoboClerk.Server.Models;
using RoboClerk.Core;
using RoboClerk.Core.Configuration;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using DocumentFormat.OpenXml.Wordprocessing;
using Tomlyn;
using Tomlyn.Model;
using static RoboClerk.Tests.Server.ProjectConfigurationTestData;
using static RoboClerk.Tests.Server.WordDocumentTestData;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    [Description("Tests for the ProjectManager service that manages SharePoint projects")]
    public partial class TestProjectManager
    {
        private IPluginLoader mockPluginLoader;
        private IFileProviderPlugin mockSharePointProvider;
        private ServiceProvider services;
        private IProjectManager projectManager;
        private string projectId;
        private const string driveId = "drive123";
        private const string providerPath = "testsite/project";
        private const string projectPath = "sp://" + providerPath;
        private const string projectConfigPath = providerPath + "/RoboClerkConfig/projectConfig.toml";
        private const string templateDirectory = providerPath + "/Templates";

        [SetUp]
        public void Setup()
        {
            var mockFileSystem = new MockFileSystem();
            var baseConfig = CreateBaseConfiguration(mockFileSystem);

            mockPluginLoader = Substitute.For<IPluginLoader>();
            mockSharePointProvider = Substitute.For<IFileProviderPlugin>();
            mockSharePointProvider.GetPathPrefix().Returns("sp://");
            // SmartFileProviderPlugin handles the sp:// prefix before routing these calls.
            mockSharePointProvider.Combine(Arg.Any<string[]>())
                .Returns(call => string.Join("/", call.Arg<string[]>()));
            mockSharePointProvider.GetFileName(Arg.Any<string>())
                .Returns(call => mockFileSystem.Path.GetFileName(call.Arg<string>()));
            mockSharePointProvider.GetDirectoryName(Arg.Any<string>())
                .Returns(call => mockFileSystem.Path.GetDirectoryName(call.Arg<string>())?.Replace('\\', '/'));
            mockSharePointProvider.FileExists(Arg.Any<string>()).Returns(true);
            // Unspecified optional templates are absent, not empty custom programs.
            mockSharePointProvider.ReadAllBytes(Arg.Is<string>(path => path.Contains("ItemTemplates/")))
                .Returns((byte[])null);

            mockPluginLoader.LoadByName<IFileProviderPlugin>(
                Arg.Any<string>(), 
                "SharePointFileProviderPlugin", 
                Arg.Any<Action<IServiceCollection>>())
                .Returns(mockSharePointProvider);

            services = new ServiceCollection()
                .AddRoboClerkServer(new ServerConfiguration(), baseConfig)
                .Replace(ServiceDescriptor.Singleton(mockPluginLoader))
                .Replace(ServiceDescriptor.Singleton<IFileSystem>(mockFileSystem))
                .BuildServiceProvider();
            projectManager = services.GetRequiredService<IProjectManager>();
        }

        [TearDown]
        public void TearDown()
        {
            services.Dispose();
        }

        #region Helpers

        private static LoadProjectRequest CreateLoadRequest() => new()
        {
            ProjectPath = projectPath,
            SPDriveId = driveId,
            SPSiteUrl = "https://test.sharepoint.com"
        };

        private void SetupProjectConfiguration(string path, string content)
        {
            // Initial load uses the full URI. Subsequent calls pass through the smart provider.
            mockSharePointProvider.ReadAllText("sp://" + path).Returns(_ => content);
            mockSharePointProvider.ReadAllText(path).Returns(_ => content);
            mockSharePointProvider.WriteAllTextAsync(path, Arg.Any<string>())
                .Returns(call =>
                {
                    content = call.ArgAt<string>(1);
                    return Task.CompletedTask;
                });
        }

        private async Task<ProjectLoadResult> LoadTestProject(string configContent = null, SdtBlock control = null)
        {
            SetupProjectConfiguration(projectConfigPath, configContent ?? GetValidProjectConfig());
            mockSharePointProvider.ReadAllBytes(Arg.Is<string>(path => path.EndsWith(".docx"))).Returns(CreateValidDocx(control));

            var result = await projectManager.LoadProjectAsync(CreateLoadRequest());
            Assert.That(result.Success, Is.True, $"Project load failed: {result.Error}");
            projectId = result.ProjectId;
            return result;
        }

        #endregion

        #region Positive Flow Tests (Previously from TestProjectManagerSuite)

        [UnitTestAttribute(
            Identifier = "8ace733d-c1b9-4005-b2c4-4ddde5cbbad2",
            Purpose = "LoadProjectAsync selects only Word documents from a project with mixed template formats",
            PostCondition = "The project has a generated ID and only its DOCX template is listed and read")]
        [Test]
        public async Task LoadProjectAsync_ValidProject_ReturnsSuccess()
        {
            var result = await LoadTestProject(GetValidProjectConfig() + """

                [Document.TextDoc]
                identifier = "TextDoc"
                title = "Text Document"
                abbreviation = "TXT"
                template = "text.adoc"
                """);

            Assert.That(projectId, Does.StartWith("sp-"));
            Assert.That(result.ProjectName, Is.EqualTo("TestProject"));
            Assert.That(result.Documents, Is.EqualTo(new[] { new DocumentInfo("Doc1", "Test Document", "template.docx") }));
            mockSharePointProvider.Received(1).ReadAllBytes($"{templateDirectory}/template.docx");
            mockSharePointProvider.DidNotReceive().ReadAllBytes($"{templateDirectory}/text.adoc");
        }

        [UnitTestAttribute(
            Identifier = "ff336815-ae36-4bbf-ab35-8089cfc93bb5",
            Purpose = "LoadProjectAsync reuses a project already loaded for the same drive and path",
            PostCondition = "The project identity and documents are unchanged and no files are reread")]
        [Test]
        public async Task LoadProjectAsync_AlreadyLoaded_ReusesProject()
        {
            var loaded = await LoadTestProject();
            mockSharePointProvider.ClearReceivedCalls();

            var cached = await projectManager.LoadProjectAsync(CreateLoadRequest());

            Assert.That(cached.Success, Is.True, cached.Error);
            Assert.That(cached.ProjectId, Is.EqualTo(loaded.ProjectId));
            Assert.That(cached.ProjectName, Is.EqualTo(loaded.ProjectName));
            Assert.That(cached.Documents, Is.EqualTo(loaded.Documents));
            mockSharePointProvider.DidNotReceive().ReadAllText(Arg.Any<string>());
            mockSharePointProvider.DidNotReceive().ReadAllBytes(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "dc3eedf4-0c75-4f14-a377-d5fc0fd80f91",
            Purpose = "GetContentCreatorMetadataAsync returns metadata for loaded project",
            PostCondition = "Configuration metadata offers the current keys before and after a refresh")]
        [Test]
        public async Task GetContentCreatorMetadataAsync_LoadedProject_ReturnsMetadata()
        {
            await LoadTestProject();
            var metadata = await projectManager.GetContentCreatorMetadataAsync(projectId);
            var config = metadata.Single(creator => creator.Source == "Config");
            Assert.That(config.Tags.Select(tag => tag.TagID),
                Is.EquivalentTo(new[] { "CompanyName", "SoftwareName", "SoftwareVersion", "ProjectIdentifier" }));

            var update = await projectManager.UpdateConfigurationValuesAsync(projectId,
                new Dictionary<string, string> { ["Release"] = "2.0" });
            Assert.That(update.Success, Is.True, update.Error);
            var refreshed = await projectManager.GetContentCreatorMetadataAsync(projectId, refresh: true);
            var keys = refreshed.Single(creator => creator.Source == "Config").Tags.Select(tag => tag.TagID);
            Assert.That(keys, Is.EqualTo(new[] { "Release" }));
        }

        [UnitTestAttribute(
            Identifier = "7341072b-584e-4fba-8ee0-9bc413f1e78b",
            Purpose = "GetTemplateFileContentAsync returns content for valid file",
            PostCondition = "File content is returned")]
        [Test]
        public async Task GetTemplateFileContentAsync_ValidFile_ReturnsContent()
        {
            await LoadTestProject();
            var expected = CreateValidDocx();
            mockSharePointProvider.ReadAllBytesAsync($"{templateDirectory}/another.DOCX").Returns(expected);

            var content = await projectManager.GetTemplateFileContentAsync(projectId, "another.DOCX");

            Assert.That(content, Is.EqualTo(expected));
        }

        [UnitTestAttribute(
            Identifier = "6935f813-3bdb-4714-b8c9-c3bfedd1b88f",
            Purpose = "GetConfigurationValuesAsync returns a copy of the project's ConfigValues",
            PostCondition = "The returned values match the project and editing them does not affect the loaded configuration")]
        [Test]
        public async Task GetConfigurationValuesAsync_LoadedProject_ReturnsValues()
        {
            await LoadTestProject();
            var values = await projectManager.GetConfigurationValuesAsync(projectId);
            Assert.That(values["SoftwareName"], Is.EqualTo("RoboClerk"));
            Assert.That(values["ProjectIdentifier"], Is.EqualTo("007"));

            values.Clear();
            var current = await projectManager.GetConfigurationValuesAsync(projectId);
            Assert.That(current["SoftwareName"], Is.EqualTo("RoboClerk"));
        }

        [UnitTestAttribute(
            Identifier = "0f90f4a9-fb46-405d-82c0-f23ca695570d",
            Purpose = "UpdateConfigurationValuesAsync replaces ConfigValues and preserves the rest of the project",
            PostCondition = "The saved TOML and loaded values contain exactly the requested keys without a project reload")]
        [Test]
        public async Task UpdateConfigurationValuesAsync_ValidUpdate_ReturnsSuccess()
        {
            await LoadTestProject();
            var updates = new Dictionary<string, string>
            {
                ["SoftwareVersion"] = "1.0",
                ["NewKey"] = "Value with \"quotes\""
            };

            var result = await projectManager.UpdateConfigurationValuesAsync(projectId, updates);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.RequiresProjectReload, Is.False);
            Assert.That(result.UpdatedKeys, Is.EquivalentTo(updates.Keys));
            Assert.That(await projectManager.GetConfigurationValuesAsync(projectId), Is.EqualTo(updates));

            var saved = await projectManager.GetProjectConfigurationContentAsync(projectId);
            var model = TomlSerializer.Deserialize<TomlTable>(saved);
            var savedValues = (TomlTable)model["ConfigValues"];
            Assert.That(savedValues.Keys, Is.EquivalentTo(updates.Keys));
            foreach (var update in updates)
                Assert.That(savedValues[update.Key], Is.EqualTo(update.Value));
            Assert.That(model["ProjectName"], Is.EqualTo("TestProject"));
            Assert.That(((TomlTable)model["Document"]).ContainsKey("Doc1"), Is.True);
        }

        [UnitTestAttribute(
            Identifier = "ea5da193-2468-40ef-b476-0d84d00059f3",
            Purpose = "UpdateConfigurationValuesAsync reports a failed SharePoint write",
            PostCondition = "The update reports the provider's error and leaves both loaded values and saved TOML unchanged")]
        [Test]
        public async Task UpdateConfigurationValuesAsync_WriteFails_ReturnsError()
        {
            await LoadTestProject();
            var originalValues = await projectManager.GetConfigurationValuesAsync(projectId);
            mockSharePointProvider.WriteAllTextAsync(Arg.Any<string>(), Arg.Any<string>())
                .Returns(Task.FromException(new IOException("Write failed")));

            var result = await projectManager.UpdateConfigurationValuesAsync(projectId,
                new Dictionary<string, string> { ["SoftwareVersion"] = "1.0" });

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("Write failed"));
            Assert.That(await projectManager.GetConfigurationValuesAsync(projectId), Is.EqualTo(originalValues));
            Assert.That(await projectManager.GetProjectConfigurationContentAsync(projectId), Is.EqualTo(GetValidProjectConfig()));
        }

        [UnitTestAttribute(
            Identifier = "dde4fe7f-880d-4a66-8bf0-8f208b31d2c2",
            Purpose = "UpdateProjectConfigurationAsync updates full configuration",
            PostCondition = "The saved values appear in the active project and Word tags after old virtual controls are cleared")]
        [Test]
        public async Task UpdateProjectConfigurationAsync_ValidConfig_ReturnsSuccess()
        {
            await LoadTestProject();
            var request = CreateTagRequest() with { RoboClerkTag = "Config:ConfigurationValue(key=CompanyName)" };
            var tag = await projectManager.GetTagContentWithContentControlAsync(projectId, request);
            Assert.That(tag.Success, Is.True, tag.Error);
            Assert.That(tag.Content, Is.EqualTo("Acme Inc."));
            var newConfig = GetValidProjectConfig().Replace("Acme Inc.", "Updated Company");

            var result = await projectManager.UpdateProjectConfigurationAsync(projectId, newConfig);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.RequiresProjectReload, Is.True);
            Assert.That(result.UpdatedKeys, Is.EqualTo(new[] { "ALL" }));
            Assert.That(await projectManager.GetProjectConfigurationContentAsync(projectId), Is.EqualTo(newConfig));
            var values = await projectManager.GetConfigurationValuesAsync(projectId);
            Assert.That(values["CompanyName"], Is.EqualTo("Updated Company"));
            var stats = await projectManager.GetVirtualTagStatisticsAsync(projectId);
            Assert.That(stats.GetValueOrDefault("Doc1"), Is.Zero);

            var refreshedTag = await projectManager.GetTagContentWithContentControlAsync(projectId, request);
            Assert.That(refreshedTag.Success, Is.True, refreshedTag.Error);
            Assert.That(refreshedTag.Content, Is.EqualTo("Updated Company"));
        }

        [UnitTestAttribute(
            Identifier = "93fc69ee-0917-45ec-85ce-e7c5a8fdcddb",
            Purpose = "Reload one of two open projects with the same Word tag and different configuration values",
            PostCondition = "Only the updated project's saved TOML and rendered company name change")]
        [Test]
        public async Task UpdateProjectConfigurationAsync_TwoLoadedProjects_KeepsWordTagsIsolated()
        {
            var first = await LoadTestProject();
            const string secondFolder = "testsite/second";
            const string secondPath = "sp://" + secondFolder;
            var secondConfig = GetValidProjectConfig().Replace(projectPath, secondPath).Replace("Acme Inc.", "Second Company");
            SetupProjectConfiguration($"{secondFolder}/RoboClerkConfig/projectConfig.toml", secondConfig);
            var second = await projectManager.LoadProjectAsync(CreateLoadRequest() with { ProjectPath = secondPath });
            Assert.That(second.Success, Is.True, second.Error);
            Assert.That(second.ProjectId, Is.Not.EqualTo(first.ProjectId));

            async Task<string> RenderCompanyName(string id, string path)
            {
                var request = CreateTagRequest() with
                {
                    DocumentId = $"{path}/Templates/template.docx",
                    RoboClerkTag = "Config:ConfigurationValue(key=CompanyName)"
                };
                var tag = await projectManager.GetTagContentWithContentControlAsync(id, request);
                Assert.That(tag.Success, Is.True, tag.Error);
                return tag.Content;
            }

            Assert.That(await RenderCompanyName(first.ProjectId, projectPath), Is.EqualTo("Acme Inc."));
            Assert.That(await RenderCompanyName(second.ProjectId, secondPath), Is.EqualTo("Second Company"));

            var updated = GetValidProjectConfig().Replace("Acme Inc.", "Updated Company");
            var result = await projectManager.UpdateProjectConfigurationAsync(first.ProjectId, updated);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(await projectManager.GetProjectConfigurationContentAsync(first.ProjectId), Is.EqualTo(updated));
            Assert.That(await projectManager.GetProjectConfigurationContentAsync(second.ProjectId), Is.EqualTo(secondConfig));
            Assert.That(await RenderCompanyName(first.ProjectId, projectPath), Is.EqualTo("Updated Company"));
            Assert.That(await RenderCompanyName(second.ProjectId, secondPath), Is.EqualTo("Second Company"));
        }

        [UnitTestAttribute(
            Identifier = "cca349c8-edfe-4077-9ae4-bd902aee99f9",
            Purpose = "UpdateProjectConfigurationAsync stops when SharePoint rejects the full configuration write",
            PostCondition = "The update reports the write error without reloading templates or clearing virtual controls")]
        [Test]
        public async Task UpdateProjectConfigurationAsync_WriteFails_DoesNotReloadProject()
        {
            await LoadTestProject();
            var tag = await projectManager.GetTagContentWithContentControlAsync(projectId, CreateTagRequest());
            Assert.That(tag.Success, Is.True, tag.Error);
            mockSharePointProvider.WriteAllTextAsync(Arg.Any<string>(), Arg.Any<string>())
                .Returns(Task.FromException(new IOException("Write failed")));
            mockSharePointProvider.ClearReceivedCalls();
            var proposal = GetValidProjectConfig().Replace("Acme Inc.", "Updated Company");

            var result = await projectManager.UpdateProjectConfigurationAsync(projectId, proposal);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("Write failed"));
            Assert.That(result.RequiresProjectReload, Is.False);
            mockSharePointProvider.DidNotReceive().ReadAllBytes(Arg.Any<string>());
            var stats = await projectManager.GetVirtualTagStatisticsAsync(projectId);
            Assert.That(stats["Doc1"], Is.EqualTo(1));
        }

        [UnitTestAttribute(
            Identifier = "94954eb6-b0c2-41d2-9e48-9d6afc4a2013",
            Purpose = "UpdateProjectConfigurationAsync distinguishes a successful save from a failed project reload",
            PostCondition = "The result explains that the file was saved but reload failed and the previous values remain active")]
        [Test]
        public async Task UpdateProjectConfigurationAsync_ReloadFailsAfterSave_ReportsPendingReload()
        {
            await LoadTestProject();
            var proposal = GetValidProjectConfig().Replace("Acme Inc.", "Updated Company");
            mockSharePointProvider.ReadAllText(projectConfigPath).Returns(_ => throw new IOException("Read failed"));

            var result = await projectManager.UpdateProjectConfigurationAsync(projectId, proposal);

            await mockSharePointProvider.Received(1).WriteAllTextAsync(projectConfigPath, proposal);
            Assert.That(result.Success, Is.False);
            Assert.That(result.RequiresProjectReload, Is.True);
            Assert.That(result.Error, Does.Contain("saved").IgnoreCase);
            Assert.That(result.Error, Does.Contain("reload").IgnoreCase);
            var values = await projectManager.GetConfigurationValuesAsync(projectId);
            Assert.That(values["CompanyName"], Is.EqualTo("Acme Inc."));
        }

        [UnitTestAttribute(
            Identifier = "4e4eb2e2-8a58-4a61-8109-301273517292",
            Purpose = "Finish a full configuration write after the project has been unloaded",
            PostCondition = "The result reports a saved file requiring reload and the project stays unloaded")]
        [Test]
        public async Task UpdateProjectConfigurationAsync_UnloadedDuringWrite_DoesNotReopenProject()
        {
            await LoadTestProject();
            var write = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            mockSharePointProvider.WriteAllTextAsync(projectConfigPath, Arg.Any<string>()).Returns(write.Task);
            mockSharePointProvider.ClearReceivedCalls();

            var update = projectManager.UpdateProjectConfigurationAsync(projectId, GetValidProjectConfig());
            await projectManager.UnloadProjectAsync(projectId);
            write.SetResult();
            var result = await update;

            Assert.That(result.Success, Is.False);
            Assert.That(result.RequiresProjectReload, Is.True);
            Assert.That(result.Error, Does.Contain("saved").IgnoreCase);
            mockSharePointProvider.DidNotReceive().ReadAllText(Arg.Any<string>());
            await Assert.ThrowsAsync<ArgumentException>(() => projectManager.GetConfigurationValuesAsync(projectId));
        }

        [UnitTestAttribute(
            Identifier = "d28c988f-b89a-45e9-a4d6-9e52aa9ad6d8",
            Purpose = "GetProjectConfigurationContentAsync returns raw config content",
            PostCondition = "Config content string is returned")]
        [Test]
        public async Task GetProjectConfigurationContentAsync_LoadedProject_ReturnsContent()
        {
            await LoadTestProject();
            var content = await projectManager.GetProjectConfigurationContentAsync(projectId);
            Assert.That(content, Is.EqualTo(GetValidProjectConfig()));
        }

        [UnitTestAttribute(
            Identifier = "3a535d55-274b-4710-af4d-08a72d8c7e51",
            Purpose = "ValidateConfigurationUpdatesAsync checks a proposed configuration without applying it",
            PostCondition = "The proposal is valid and both stored and loaded values remain unchanged")]
        [Test]
        public async Task ValidateConfigurationUpdatesAsync_ValidConfig_ReturnsValid()
        {
            await LoadTestProject();
            var proposal = GetValidProjectConfig().Replace("Acme Inc.", "Updated Company");

            var result = await projectManager.ValidateConfigurationUpdatesAsync(projectId, proposal);

            Assert.That(result.IsValid, Is.True);
            Assert.That(result.Errors, Is.Empty);
            await mockSharePointProvider.DidNotReceive().WriteAllTextAsync(Arg.Any<string>(), Arg.Any<string>());
            var values = await projectManager.GetConfigurationValuesAsync(projectId);
            Assert.That(values["CompanyName"], Is.EqualTo("Acme Inc."));
        }

        [UnitTestAttribute(
            Identifier = "2fdfa035-b9b4-4f1c-9a9e-0a0ee3573115",
            Purpose = "ValidateConfigurationUpdatesAsync rejects malformed TOML",
            PostCondition = "Validation reports errors and does not write the configuration")]
        [Test]
        public async Task ValidateConfigurationUpdatesAsync_InvalidToml_ReturnsErrors()
        {
            await LoadTestProject();

            var result = await projectManager.ValidateConfigurationUpdatesAsync(projectId, "[ConfigValues");

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Errors, Is.Not.Empty);
            await mockSharePointProvider.DidNotReceive().WriteAllTextAsync(Arg.Any<string>(), Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "d39c82f4-9d9f-41d5-8f6b-a1b0ca09c418",
            Purpose = "ValidateConfigurationUpdatesAsync rejects valid TOML missing a required section",
            PostCondition = "Validation identifies the missing ConfigValues section without writing the configuration")]
        [Test]
        public async Task ValidateConfigurationUpdatesAsync_MissingConfigValues_ReturnsErrors()
        {
            await LoadTestProject();
            var proposal = GetValidProjectConfig().Replace("[ConfigValues]", "[OtherValues]");

            var result = await projectManager.ValidateConfigurationUpdatesAsync(projectId, proposal);

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Errors, Has.Some.Contains("ConfigValues"));
            await mockSharePointProvider.DidNotReceive().WriteAllTextAsync(Arg.Any<string>(), Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "ef08ce2c-49f1-4241-b1e2-7420cc912895",
            Purpose = "GetAvailableTemplateFilesAsync distinguishes available templates from configured documents",
            PostCondition = "Only unconfigured DOCX templates are listed by default and configured templates can be included")]
        [Test]
        public async Task GetAvailableTemplateFilesAsync_LoadedProject_ReturnsFiles()
        {
            await LoadTestProject();
            mockSharePointProvider.DirectoryExists(templateDirectory).Returns(true);
            mockSharePointProvider.GetFiles(templateDirectory, "*.docx", SearchOption.AllDirectories)
                .Returns(new[] { $"{templateDirectory}/template.DOCX", $"{templateDirectory}/Extras/section.docx" });
            mockSharePointProvider.GetRelativePath(templateDirectory, $"{templateDirectory}/Extras/section.docx")
                .Returns("Extras/section.docx");

            var result = await projectManager.GetAvailableTemplateFilesAsync(projectId);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.TotalTemplateFiles, Is.EqualTo(2));
            Assert.That(result.ConfiguredDocuments, Is.EqualTo(1));
            Assert.That(result.UnconfiguredTemplateFiles, Is.EqualTo(1));
            var available = result.AvailableTemplateFiles.Single();
            Assert.That(available.FileName, Is.EqualTo("section.docx"));
            Assert.That(available.RelativePath, Is.EqualTo("Extras/section.docx"));
            Assert.That(available.FullPath, Is.EqualTo($"{projectPath}/Templates/Extras/section.docx"));

            var all = await projectManager.GetAvailableTemplateFilesAsync(projectId, includeConfiguredTemplates: true);
            Assert.That(all.Success, Is.True, all.Error);
            Assert.That(all.TotalTemplateFiles, Is.EqualTo(result.TotalTemplateFiles));
            Assert.That(all.AvailableTemplateFiles.Select(file => file.FileName),
                Is.EqualTo(new[] { "section.docx", "template.DOCX" }));
        }

        [UnitTestAttribute(
            Identifier = "33f3af31-ede1-4d8a-b2ae-f05105866b33",
            Purpose = "RefreshProjectDataSourcesAsync refreshes an initialized data source plugin",
            PostCondition = "The loaded plugin receives one refresh request and the operation succeeds")]
        [Test]
        public async Task RefreshProjectDataSourcesAsync_LoadedProject_ReturnsSuccess()
        {
            var plugin = Substitute.For<IDataSourcePlugin>();
            mockPluginLoader.LoadByName<IDataSourcePlugin>(
                Arg.Any<string>(), "TestSource", Arg.Any<Action<IServiceCollection>>()).Returns(plugin);
            await LoadTestProject(GetValidProjectConfig().Replace("DataSourcePlugin = []", "DataSourcePlugin = [\"TestSource\"]"));

            // The first access initializes the data sources and refreshes the plugin during setup.
            var initial = await projectManager.RefreshProjectDataSourcesAsync(projectId);
            Assert.That(initial.Success, Is.True, initial.Error);
            plugin.ClearReceivedCalls();

            var result = await projectManager.RefreshProjectDataSourcesAsync(projectId);

            Assert.That(result.Success, Is.True, result.Error);
            plugin.Received(1).RefreshItems();
        }

        [UnitTestAttribute(
            Identifier = "42bb130b-18ba-4922-804c-8210a8cfc705",
            Purpose = "Refresh a tagged template without processing tags after changing the project's data source",
            PostCondition = "Metadata and configuration reads leave the new plugin unloaded until a Word request initializes it and a source refresh stages a separate plugin")]
        [Test]
        public async Task RefreshProjectDocumentsAsync_WithoutTagProcessing_DefersNewSourceUntilWordRequest()
        {
            var original = Substitute.For<IDataSourcePlugin, IDisposable>();
            var replacement = Substitute.For<IDataSourcePlugin>();
            var staged = Substitute.For<IDataSourcePlugin>();
            mockPluginLoader.LoadByName<IDataSourcePlugin>(
                Arg.Any<string>(), "OriginalSource", Arg.Any<Action<IServiceCollection>>()).Returns(original);
            mockPluginLoader.LoadByName<IDataSourcePlugin>(
                Arg.Any<string>(), "ReplacementSource", Arg.Any<Action<IServiceCollection>>()).Returns(replacement, staged);
            var configuration = GetValidProjectConfig().Replace("DataSourcePlugin = []", "DataSourcePlugin = [\"OriginalSource\"]");
            var request = CreateTagRequest();
            await LoadTestProject(configuration, CreateControl(request.RoboClerkTag, "Draft"));
            original.Received(1).InitializePlugin(Arg.Any<IConfiguration>());
            SetupProjectConfiguration(projectConfigPath, configuration.Replace("OriginalSource", "ReplacementSource")
                .Replace("SoftwareName = \"RoboClerk\"", "SoftwareName = \"Revised\""));

            var documents = await projectManager.RefreshProjectDocumentsAsync(projectId, processTags: false);

            Assert.That(documents.Success, Is.True, documents.Error);
            ((IDisposable)original).Received(1).Dispose();
            Assert.That(await projectManager.GetContentCreatorMetadataAsync(projectId, refresh: true), Is.Not.Empty);
            Assert.That((await projectManager.GetConfigurationValuesAsync(projectId))["SoftwareName"], Is.EqualTo("Revised"));
            mockPluginLoader.DidNotReceive().LoadByName<IDataSourcePlugin>(
                Arg.Any<string>(), "ReplacementSource", Arg.Any<Action<IServiceCollection>>());

            var rendered = await projectManager.GetTagContentWithContentControlAsync(projectId, request);
            Assert.That(rendered.Success, Is.True, rendered.Error);
            Assert.That(rendered.Content, Is.EqualTo("Revised"));
            replacement.Received(1).RefreshItems();
            var sources = await projectManager.RefreshProjectDataSourcesAsync(projectId);
            Assert.That(sources.Success, Is.True, sources.Error);
            replacement.Received(1).InitializePlugin(Arg.Any<IConfiguration>());
            replacement.Received(1).RefreshItems();
            staged.Received(1).InitializePlugin(Arg.Any<IConfiguration>());
            staged.Received(1).RefreshItems();
        }

        [UnitTestAttribute(
            Identifier = "98aacecd-e104-43c3-8d42-0abfe951dd21",
            Purpose = "Load a tagged Word template while a required data source is offline and retry after it recovers",
            PostCondition = "The first load stops after one initialization, reports Redmine without blaming SharePoint and leaves the project available for a fresh load")]
        [Test]
        public async Task LoadProjectAsync_DataSourceOffline_StopsAtFirstTagAndAllowsRetry()
        {
            const string reason = "The Redmine server at http://localhost:3001/ is not reachable.";
            var offline = Substitute.For<IDataSourcePlugin, IDisposable>();
            offline.When(plugin => plugin.RefreshItems()).Do(_ => throw new InvalidOperationException(reason));
            var recovered = Substitute.For<IDataSourcePlugin>();
            mockPluginLoader.LoadByName<IDataSourcePlugin>(Arg.Any<string>(), "RedmineSLMSPlugin", Arg.Any<Action<IServiceCollection>>())
                .Returns(offline, recovered);
            SetupProjectConfiguration(projectConfigPath, GetValidProjectConfig()
                .Replace("DataSourcePlugin = []", "DataSourcePlugin = [\"RedmineSLMSPlugin\"]"));
            var controls = new Table(new TableRow(new TableCell(
                CreateControl("Config:ConfigurationValue(key=SoftwareName)", "Name", 1),
                CreateControl("Config:ConfigurationValue(key=SoftwareVersion)", "Version", 2))));
            mockSharePointProvider.ReadAllBytes(Arg.Is<string>(path => path.EndsWith(".docx"))).Returns(CreateValidDocx(controls));
            var request = CreateLoadRequest() with { ProjectIdentifier = "redmine-offline" };

            var failed = await projectManager.LoadProjectAsync(request);

            Assert.That(failed.Success, Is.False);
            Assert.That(failed.Error, Does.Contain(reason).And.Not.Contain("SharePoint"));
            Assert.That(projectManager.ValidateProjectForWordAddInAsync(request.ProjectIdentifier, request), Is.False);
            offline.Received(1).RefreshItems();
            ((IDisposable)offline).Received(1).Dispose();
            recovered.DidNotReceive().InitializePlugin(Arg.Any<IConfiguration>());

            var retry = await projectManager.LoadProjectAsync(request);
            Assert.That(retry.Success, Is.True, retry.Error);
            recovered.Received(1).RefreshItems();
        }

        [UnitTestAttribute(
            Identifier = "da7b2f4f-cafd-46d9-aa80-9284e4280974",
            Purpose = "Refresh tagged documents after switching to a data source that cannot initialize",
            PostCondition = "Refresh reports the data source failure and keeps the working project configuration")]
        [Test]
        public async Task RefreshProjectDocumentsAsync_DataSourceOffline_KeepsWorkingProject()
        {
            await LoadTestProject(control: CreateControl(CreateTagRequest().RoboClerkTag, "Draft"));
            var offline = Substitute.For<IDataSourcePlugin>();
            offline.When(plugin => plugin.InitializePlugin(Arg.Any<IConfiguration>()))
                .Do(_ => throw new InvalidOperationException("Source offline"));
            mockPluginLoader.LoadByName<IDataSourcePlugin>(Arg.Any<string>(), "Offline", Arg.Any<Action<IServiceCollection>>())
                .Returns(offline);
            SetupProjectConfiguration(projectConfigPath, GetValidProjectConfig()
                .Replace("DataSourcePlugin = []", "DataSourcePlugin = [\"Offline\"]").Replace("Acme Inc.", "New Company"));

            var result = await projectManager.RefreshProjectDocumentsAsync(projectId, processTags: true);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("Source offline"));
            Assert.That((await projectManager.GetConfigurationValuesAsync(projectId))["CompanyName"], Is.EqualTo("Acme Inc."));
        }

        [UnitTestAttribute(
            Identifier = "30b9e275-7ba0-449b-a8e7-90ffd02f02a6",
            Purpose = "Retry a project data source refresh after the first plugin fails to initialize",
            PostCondition = "The first request reports the error and releases the plugin while a second request initializes a new instance without reloading the project")]
        [Test]
        public async Task RefreshProjectDataSourcesAsync_InitializationFails_RetriesOnNextRequest()
        {
            var failed = Substitute.For<IDataSourcePlugin, IDisposable>();
            failed.When(plugin => plugin.InitializePlugin(Arg.Any<IConfiguration>()))
                .Do(_ => throw new InvalidOperationException("Source offline"));
            var recovered = Substitute.For<IDataSourcePlugin>();
            mockPluginLoader.LoadByName<IDataSourcePlugin>(
                Arg.Any<string>(), "TestSource", Arg.Any<Action<IServiceCollection>>()).Returns(failed, recovered);
            await LoadTestProject(GetValidProjectConfig().Replace("DataSourcePlugin = []", "DataSourcePlugin = [\"TestSource\"]"));
            failed.DidNotReceive().InitializePlugin(Arg.Any<IConfiguration>());
            mockSharePointProvider.ClearReceivedCalls();

            var first = await projectManager.RefreshProjectDataSourcesAsync(projectId);
            Assert.That(first.Success, Is.False);
            Assert.That(first.Error, Does.Contain("Source offline"));
            ((IDisposable)failed).Received(1).Dispose();

            var retry = await projectManager.RefreshProjectDataSourcesAsync(projectId);
            Assert.That(retry.Success, Is.True, retry.Error);
            recovered.Received(1).InitializePlugin(Arg.Any<IConfiguration>());
            recovered.Received(1).RefreshItems();
            mockSharePointProvider.DidNotReceive().ReadAllText(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "715f925a-8acb-403e-b13b-b4e08f71006c",
            Purpose = "RefreshProjectDocumentsAsync reloads the project after a rename and document replacement",
            PostCondition = "The old virtual controls are cleared and the cached project exposes the new name and replacement document")]
        [Test]
        public async Task RefreshProjectDocumentsAsync_LoadedProject_ReturnsSuccess()
        {
            await LoadTestProject();
            var tag = await projectManager.GetTagContentWithContentControlAsync(projectId, CreateTagRequest());
            Assert.That(tag.Success, Is.True, tag.Error);
            var updatedConfig = GetValidProjectConfig()
                .Replace("TestProject", "RenamedProject")
                .Replace("Doc1", "Doc2")
                .Replace("template.docx", "replacement.docx");
            mockSharePointProvider.ReadAllText(Arg.Is<string>(path => path.EndsWith("projectConfig.toml")))
                .Returns(updatedConfig);

            var result = await projectManager.RefreshProjectDocumentsAsync(projectId, processTags: false);

            Assert.That(result.Success, Is.True, result.Error);
            mockSharePointProvider.Received(1).ReadAllBytes($"{templateDirectory}/replacement.docx");
            var stats = await projectManager.GetVirtualTagStatisticsAsync(projectId);
            Assert.That(stats.GetValueOrDefault("Doc1"), Is.Zero);
            var project = await projectManager.LoadProjectAsync(CreateLoadRequest());
            Assert.That(project.Success, Is.True, project.Error);
            Assert.That(project.ProjectId, Is.EqualTo(projectId));
            Assert.That(project.ProjectName, Is.EqualTo("RenamedProject"));
            Assert.That(project.Documents, Is.EqualTo(new[]
            {
                new DocumentInfo("Doc2", "Test Document", "replacement.docx")
            }));
        }

        [UnitTestAttribute(
            Identifier = "67d4e44f-47b0-4127-8a05-622cdd7dee4b",
            Purpose = "Refresh a project after changing its template directory",
            PostCondition = "Document loading and subsequent template downloads use the updated directory")]
        [Test]
        public async Task RefreshProjectDocumentsAsync_ChangedTemplateDirectory_UsesNewLocation()
        {
            await LoadTestProject();
            var updated = GetValidProjectConfig().Replace("/Templates", "/Revised");
            mockSharePointProvider.ReadAllText(Arg.Is<string>(path => path.EndsWith("projectConfig.toml")))
                .Returns(updated);
            var expected = CreateValidDocx();
            mockSharePointProvider.ReadAllBytesAsync($"{providerPath}/Revised/template.docx").Returns(expected);

            var result = await projectManager.RefreshProjectDocumentsAsync(projectId, processTags: false);

            Assert.That(result.Success, Is.True, result.Error);
            mockSharePointProvider.Received(1).ReadAllBytes($"{providerPath}/Revised/template.docx");
            var actual = await projectManager.GetTemplateFileContentAsync(projectId, "template.docx");
            Assert.That(actual, Is.EqualTo(expected));
        }

        [UnitTestAttribute(
            Identifier = "4ad89225-0489-4d66-8552-ddb51a14b51d",
            Purpose = "RefreshDocumentAsync reloads a single document in a project with multiple templates",
            PostCondition = "Only the requested template is read again and only its virtual tags are cleared")]
        [Test]
        public async Task RefreshDocumentAsync_ValidDocId_ReturnsSuccess()
        {
            await LoadTestProject(GetValidProjectConfig() + """

                [Document.Doc2]
                identifier = "Doc2"
                title = "Second Document"
                abbreviation = "SD"
                template = "second.docx"
                """);
            var request = CreateTagRequest();
            var secondRequest = request with { DocumentId = $"{projectPath}/Templates/second.docx" };
            var first = await projectManager.GetTagContentWithContentControlAsync(projectId, request);
            var second = await projectManager.GetTagContentWithContentControlAsync(projectId, secondRequest);
            Assert.That(first.Success, Is.True, first.Error);
            Assert.That(second.Success, Is.True, second.Error);
            var before = await projectManager.GetVirtualTagStatisticsAsync(projectId);
            Assert.That(before["Doc1"], Is.EqualTo(1));
            mockSharePointProvider.ClearReceivedCalls();

            var result = await projectManager.RefreshDocumentAsync(projectId, "Doc1");

            Assert.That(result.Success, Is.True, result.Error);
            mockSharePointProvider.Received(1).ReadAllBytes($"{templateDirectory}/template.docx");
            mockSharePointProvider.DidNotReceive().ReadAllBytes($"{templateDirectory}/second.docx");
            var after = await projectManager.GetVirtualTagStatisticsAsync(projectId);
            Assert.That(after.GetValueOrDefault("Doc1"), Is.Zero);
            Assert.That(after["Doc2"], Is.EqualTo(1));
        }

        [UnitTestAttribute(
            Identifier = "dd2984b7-b145-40d4-bd04-8770c13a36ca",
            Purpose = "Refresh one document while the SharePoint template is unavailable",
            PostCondition = "The refresh fails and the previous document and its virtual controls remain usable")]
        [Test]
        public async Task RefreshDocumentAsync_ReadFails_PreservesLoadedControls()
        {
            await LoadTestProject();
            var request = CreateTagRequest();
            var initial = await projectManager.GetTagContentWithContentControlAsync(projectId, request);
            Assert.That(initial.Success, Is.True, initial.Error);
            mockSharePointProvider.ReadAllBytes(Arg.Is<string>(path => path.EndsWith(".docx"))).Returns(_ => throw new IOException("Offline"));

            var result = await projectManager.RefreshDocumentAsync(projectId, "Doc1");

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("Offline"));
            var stats = await projectManager.GetVirtualTagStatisticsAsync(projectId);
            Assert.That(stats["Doc1"], Is.EqualTo(1));
            var cached = await projectManager.GetTagContentWithContentControlAsync(projectId, request);
            Assert.That(cached.Success, Is.True, cached.Error);
            Assert.That(cached.Content, Is.EqualTo(initial.Content));
        }

        [UnitTestAttribute(
            Identifier = "d5cb25e1-d174-4563-9d04-55a79f18dd58",
            Purpose = "RefreshDocumentAsync rejects an unknown document in a loaded project",
            PostCondition = "The result identifies the missing document and no template is read")]
        [Test]
        public async Task RefreshDocumentAsync_UnknownDocument_ReturnsFailureWithoutReadingTemplate()
        {
            await LoadTestProject();
            mockSharePointProvider.ClearReceivedCalls();

            var result = await projectManager.RefreshDocumentAsync(projectId, "MissingDoc");

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("MissingDoc"));
            mockSharePointProvider.DidNotReceive().ReadAllBytes(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "a54d7581-8973-4221-81d8-9a15523fefef",
            Purpose = "GetVirtualTagStatisticsAsync reports the initial state of a freshly loaded project",
            PostCondition = "The project has no virtual tags before any content control requests")]
        [Test]
        public async Task GetVirtualTagStatisticsAsync_LoadedProject_ReturnsStats()
        {
            await LoadTestProject();
            var stats = await projectManager.GetVirtualTagStatisticsAsync(projectId);
            Assert.That(stats, Is.Empty);
        }

        private static RoboClerkContentControlTagRequest CreateTagRequest()
        {
            return new RoboClerkContentControlTagRequest
            {
                DocumentId = $"{projectPath}/Templates/template.docx",
                ContentControlId = "12345",
                RoboClerkTag = "Config:ConfigurationValue(key=SoftwareName)"
            };
        }

        [UnitTestAttribute(
            Identifier = "bb23bd92-7c1a-4fdd-bf72-47c89e54ee5e",
            Purpose = "Resolve a nested configuration value in an existing Word content control after its key changes",
            PostCondition = "The response contains the expanded value and no virtual control is created")]
        [Test]
        public async Task GetTagContentWithContentControlAsync_ExistingControl_ExpandsNestedTag()
        {
            var request = CreateTagRequest();
            var control = CreateControl("Config:ConfigurationValue(key=CompanyName)", "Original content",
                int.Parse(request.ContentControlId));
            var config = GetValidProjectConfig().Replace("SoftwareName = \"RoboClerk\"",
                "SoftwareName = \"RoboClerk @@Config:ConfigurationValue(key=SoftwareVersion)@@\"");
            await LoadTestProject(config, control);

            var result = await projectManager.GetTagContentWithContentControlAsync(projectId, request);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.Content, Is.EqualTo("RoboClerk 0.1"));
            Assert.That(await projectManager.GetVirtualTagStatisticsAsync(projectId), Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "97c6d5b4-7087-484c-8dfb-e58657e10a54",
            Purpose = "Generate content for a control absent from the template and then change its configuration key",
            PostCondition = "Each request returns the current value and the document has one virtual control")]
        [Test]
        public async Task GetTagContentWithContentControlAsync_VirtualTag_ReturnsContent()
        {
            await LoadTestProject();
            var request = CreateTagRequest();
            var result = await projectManager.GetTagContentWithContentControlAsync(projectId, request);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.Content, Is.EqualTo("RoboClerk"));
            Assert.That(result.UpdatedTag, Is.Null);

            var updatedRequest = request with { RoboClerkTag = "Config:ConfigurationValue(key=CompanyName)" };
            var updated = await projectManager.GetTagContentWithContentControlAsync(projectId, updatedRequest);

            Assert.That(updated.Success, Is.True, updated.Error);
            Assert.That(updated.Content, Is.EqualTo("Acme Inc."));
            var stats = await projectManager.GetVirtualTagStatisticsAsync(projectId);
            Assert.That(stats["Doc1"], Is.EqualTo(1));
        }

        [UnitTestAttribute(
            Identifier = "149103e7-550a-4960-a93e-a077acac495c",
            Purpose = "Report a content creator that returns an empty result for a Word control",
            PostCondition = "A comment yields a failure message and no replacement content")]
        [Test]
        public async Task GetTagContentWithContentControlAsync_EmptyContent_ReturnsFailure()
        {
            await LoadTestProject();
            var request = CreateTagRequest() with { RoboClerkTag = "Comment:Note()" };

            var result = await projectManager.GetTagContentWithContentControlAsync(projectId, request);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("No content generated"));
            Assert.That(result.Content, Is.Null.Or.Empty);
        }

        [UnitTestAttribute(
            Identifier = "98fd07af-5d96-4c59-ab53-90442585c0c9",
            Purpose = "Reject a tag request for a matching template name in a subdirectory",
            PostCondition = "The request reports a directory mismatch without creating a virtual control")]
        [Test]
        public async Task GetTagContentWithContentControlAsync_TemplateInSubdirectory_RejectsRequest()
        {
            await LoadTestProject();
            var request = CreateTagRequest() with
            {
                DocumentId = $"{projectPath}/Templates/Subfolder/template.docx"
            };

            var result = await projectManager.GetTagContentWithContentControlAsync(projectId, request);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("not in the template directory"));
            Assert.That(await projectManager.GetVirtualTagStatisticsAsync(projectId), Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "9413c69d-201f-48cf-9d31-3ec87a9fba93",
            Purpose = "Reject a tag request for a DOCX file absent from the project configuration",
            PostCondition = "The request reports the missing document without creating a virtual control")]
        [Test]
        public async Task GetTagContentWithContentControlAsync_UnconfiguredDocument_RejectsRequest()
        {
            await LoadTestProject();
            var request = CreateTagRequest() with
            {
                DocumentId = $"{projectPath}/Templates/other.docx"
            };

            var result = await projectManager.GetTagContentWithContentControlAsync(projectId, request);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("not found in project configuration"));
            Assert.That(await projectManager.GetVirtualTagStatisticsAsync(projectId), Is.Empty);
        }
        
        [UnitTestAttribute(
            Identifier = "b5f32488-1c39-4b53-969d-eb06a7fc0537",
            Purpose = "ValidateProjectForWordAddInAsync validates properly",
            PostCondition = "Returns true for valid loaded project")]
        [Test]
        public async Task ValidateProjectForWordAddInAsync_LoadedProject_ReturnsTrue()
        {
            await LoadTestProject();
            var result = projectManager.ValidateProjectForWordAddInAsync(projectId, CreateLoadRequest());
            Assert.That(result, Is.True);
        }

        [UnitTestAttribute(
            Identifier = "4ec3f768-d7b6-42ac-ab6e-637a3e555fb9",
            Purpose = "UnloadProjectAsync removes project",
            PostCondition = "Project is no longer loaded")]
        [Test]
        public async Task UnloadProjectAsync_LoadedProject_UnloadsSuccessfully()
        {
            await LoadTestProject();
            await projectManager.UnloadProjectAsync(projectId);
            
            // Verify calls fail after unload
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.GetConfigurationValuesAsync(projectId));
        }

        #endregion

        #region Concurrent project requests

        private static readonly TimeSpan requestTimeout = TimeSpan.FromSeconds(5);

        private (Task Started, TaskCompletionSource Release) PauseFirstConfigurationWrite()
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var stored = GetValidProjectConfig();
            mockSharePointProvider.ReadAllText(projectConfigPath).Returns(_ => stored);
            mockSharePointProvider.WriteAllTextAsync(projectConfigPath, Arg.Any<string>())
                .Returns(async call =>
                {
                    var content = call.ArgAt<string>(1);
                    if (started.TrySetResult())
                        await release.Task;
                    stored = content;
                });
            return (started.Task, release);
        }

        [UnitTestAttribute(
            Identifier = "d9fc4804-a131-4f19-90f4-8b7f26ad5867",
            Purpose = "Submit a values edit while a full configuration save is pending for the same project",
            PostCondition = "The edit waits for the save and preserves its project name while updating both stored and loaded values")]
        [Test]
        public async Task UpdateConfigurationValuesAsync_FullSavePending_EditsSavedConfiguration()
        {
            await LoadTestProject();
            var write = PauseFirstConfigurationWrite();
            var proposal = GetValidProjectConfig().Replace("TestProject", "RenamedProject");
            var values = new Dictionary<string, string> { ["CompanyName"] = "Second Company" };
            var save = projectManager.UpdateProjectConfigurationAsync(projectId, proposal);
            Task<ConfigurationUpdateResult> edit;
            try
            {
                await write.Started.WaitAsync(requestTimeout);
                mockSharePointProvider.ClearReceivedCalls();
                edit = projectManager.UpdateConfigurationValuesAsync(projectId, values);
                Assert.That(edit.IsCompleted, Is.False);
                mockSharePointProvider.DidNotReceive().ReadAllText(projectConfigPath);
            }
            finally
            {
                write.Release.TrySetResult();
            }

            var results = await Task.WhenAll(save, edit).WaitAsync(requestTimeout);
            foreach (var result in results)
                Assert.That(result.Success, Is.True, result.Error);
            var content = await projectManager.GetProjectConfigurationContentAsync(projectId).WaitAsync(requestTimeout);
            var saved = TomlSerializer.Deserialize<TomlTable>(content);
            Assert.That(saved["ProjectName"], Is.EqualTo("RenamedProject"));
            Assert.That(((TomlTable)saved["ConfigValues"])["CompanyName"], Is.EqualTo(values["CompanyName"]));
            var current = await projectManager.GetConfigurationValuesAsync(projectId).WaitAsync(requestTimeout);
            Assert.That(current, Is.EqualTo(values));
        }

        [UnitTestAttribute(
            Identifier = "2eb0687a-5ac8-4a6a-bb71-9b19728321ea",
            Purpose = "Edit a second project while a SharePoint write is pending for the first project",
            PostCondition = "The second project saves and publishes its values before the first write completes")]
        [Test]
        public async Task UpdateConfigurationValuesAsync_OtherProjectWritePending_CompletesIndependently()
        {
            var first = await LoadTestProject();
            const string secondFolder = "testsite/second";
            const string secondPath = "sp://" + secondFolder;
            SetupProjectConfiguration($"{secondFolder}/RoboClerkConfig/projectConfig.toml",
                GetValidProjectConfig().Replace(projectPath, secondPath));
            var second = await projectManager.LoadProjectAsync(CreateLoadRequest() with { ProjectPath = secondPath });
            Assert.That(second.Success, Is.True, second.Error);

            var write = PauseFirstConfigurationWrite();
            var pending = projectManager.UpdateConfigurationValuesAsync(first.ProjectId,
                new Dictionary<string, string> { ["CompanyName"] = "First Company" });
            try
            {
                await write.Started.WaitAsync(requestTimeout);
                var values = new Dictionary<string, string> { ["CompanyName"] = "Second Company" };
                var result = await projectManager.UpdateConfigurationValuesAsync(second.ProjectId, values).WaitAsync(requestTimeout);
                Assert.That(result.Success, Is.True, result.Error);
                var current = await projectManager.GetConfigurationValuesAsync(second.ProjectId).WaitAsync(requestTimeout);
                Assert.That(current, Is.EqualTo(values));
                Assert.That(pending.IsCompleted, Is.False);
            }
            finally
            {
                write.Release.TrySetResult();
            }

            var firstResult = await pending.WaitAsync(requestTimeout);
            Assert.That(firstResult.Success, Is.True, firstResult.Error);
        }

        [UnitTestAttribute(
            Identifier = "fb05263b-ee58-4269-9f1f-3205cd1ce710",
            Purpose = "Reopen a project with the same ID before its previous session finishes saving",
            PostCondition = "The late save reports that reload is required without refreshing or replacing the reopened project's values")]
        [Test]
        public async Task UpdateProjectConfigurationAsync_ReopenedDuringWrite_LeavesNewSessionIntact()
        {
            var original = await LoadTestProject();
            var write = PauseFirstConfigurationWrite();
            var proposal = GetValidProjectConfig().Replace("Acme Inc.", "Previous Company");
            var pending = projectManager.UpdateProjectConfigurationAsync(original.ProjectId, proposal);
            try
            {
                await write.Started.WaitAsync(requestTimeout);
                await projectManager.UnloadProjectAsync(original.ProjectId).WaitAsync(requestTimeout);
                mockSharePointProvider.ReadAllText("sp://" + projectConfigPath)
                    .Returns(GetValidProjectConfig().Replace("Acme Inc.", "Reopened Company"));
                var reopened = await projectManager.LoadProjectAsync(CreateLoadRequest()).WaitAsync(requestTimeout);
                Assert.That(reopened.Success, Is.True, reopened.Error);
                Assert.That(reopened.ProjectId, Is.EqualTo(original.ProjectId));
                mockSharePointProvider.ClearReceivedCalls();
            }
            finally
            {
                write.Release.TrySetResult();
            }

            var result = await pending.WaitAsync(requestTimeout);
            Assert.That(result.Success, Is.False);
            Assert.That(result.RequiresProjectReload, Is.True);
            Assert.That(result.Error, Does.Contain("saved").IgnoreCase);
            mockSharePointProvider.DidNotReceive().ReadAllText(Arg.Any<string>());
            mockSharePointProvider.DidNotReceive().ReadAllBytes(Arg.Any<string>());
            var current = await projectManager.GetConfigurationValuesAsync(original.ProjectId).WaitAsync(requestTimeout);
            Assert.That(current["CompanyName"], Is.EqualTo("Reopened Company"));
        }

        #endregion

        #region LoadProjectAsync (Negative) Tests

        [UnitTestAttribute(
            Identifier = "61655379-06C4-43BE-963D-95C257E4379C",
            Purpose = "LoadProjectAsync fails for non-SharePoint path",
            PostCondition = "Error result is returned")]
        [Test]
        public async Task LoadProjectAsync_NonSharePointPath_ReturnsError()
        {
            // Arrange
            var request = new LoadProjectRequest
            {
                ProjectPath = TestingHelpers.ConvertFilePath(@"C:\local\path"),
                SPDriveId = "drive123"
            };

            // Act
            var result = await projectManager.LoadProjectAsync(request);

            // Assert
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("SharePoint"));
        }

        [UnitTestAttribute(
            Identifier = "c58d9044-f672-445f-b322-1f1a1ad4a453",
            Purpose = "LoadProjectAsync handles an unavailable SharePoint provider",
            PostCondition = "The load reports a file provider error without reading project data")]
        [Test]
        public async Task LoadProjectAsync_SharePointPluginUnavailable_ReturnsFailure()
        {
            mockPluginLoader.LoadByName<IFileProviderPlugin>(
                Arg.Any<string>(), "SharePointFileProviderPlugin", Arg.Any<Action<IServiceCollection>>())
                .Returns((IFileProviderPlugin)null);

            var result = await projectManager.LoadProjectAsync(CreateLoadRequest());

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("SharePoint file provider"));
            mockSharePointProvider.DidNotReceive().ReadAllText(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "e9e7305c-05db-4b7d-9cd8-49ae330edf0c",
            Purpose = "Retry a project whose initial template read failed",
            PostCondition = "The failed project is absent from the cache and the retry loads the recovered template")]
        [Test]
        public async Task LoadProjectAsync_TemplateUnavailable_DoesNotCachePartialProject()
        {
            var request = CreateLoadRequest() with { ProjectIdentifier = "retry-project" };
            SetupProjectConfiguration(projectConfigPath, GetValidProjectConfig());
            mockSharePointProvider.ReadAllBytes(Arg.Is<string>(path => path.EndsWith(".docx")))
                .Returns(_ => throw new IOException("Offline"), _ => CreateValidDocx());

            var failed = await projectManager.LoadProjectAsync(request);

            Assert.That(failed.Success, Is.False);
            Assert.That(failed.Error, Does.Contain("Offline"));
            Assert.That(projectManager.ValidateProjectForWordAddInAsync(request.ProjectIdentifier, request), Is.False);
            var retried = await projectManager.LoadProjectAsync(request);
            Assert.That(retried.Success, Is.True, retried.Error);
            mockSharePointProvider.Received(2).ReadAllBytes($"{templateDirectory}/template.docx");
        }

        [UnitTestAttribute(
            Identifier = "b6e8ac18-7e90-4fd1-a351-d4bebcb1a2e2",
            Purpose = "LoadProjectAsync rejects projects without Word templates and allows a corrected project to load",
            PostCondition = "The failed load does not cache the project and a retry honors the explicit project ID")]
        [Test]
        public async Task LoadProjectAsync_NoDocx_AllowsRetryWithCorrectedConfiguration()
        {
            var request = CreateLoadRequest() with { ProjectIdentifier = "explicit-id" };
            mockSharePointProvider.ReadAllText(Arg.Any<string>())
                .Returns(GetValidProjectConfig().Replace("template.docx", "template.adoc"));

            var rejected = await projectManager.LoadProjectAsync(request);

            Assert.That(rejected.Success, Is.False);
            Assert.That(rejected.Error, Does.Contain("DOCX"));
            Assert.That(projectManager.ValidateProjectForWordAddInAsync(request.ProjectIdentifier, request), Is.False);
            mockSharePointProvider.DidNotReceive().ReadAllBytes(Arg.Any<string>());

            mockSharePointProvider.ReadAllText(Arg.Any<string>()).Returns(GetValidProjectConfig());
            mockSharePointProvider.ReadAllBytes(Arg.Is<string>(path => path.EndsWith(".docx"))).Returns(CreateValidDocx());
            var retried = await projectManager.LoadProjectAsync(request);

            Assert.That(retried.Success, Is.True, retried.Error);
            Assert.That(retried.ProjectId, Is.EqualTo(request.ProjectIdentifier));
            Assert.That(retried.Documents.Single().Template, Is.EqualTo("template.docx"));
        }

        #endregion

        #region UnloadProjectAsync Tests

        [UnitTestAttribute(
            Identifier = "23D6C844-8A4A-4050-8D3C-005C0FDCB5E9",
            Purpose = "UnloadProjectAsync completes without error for non-existent project",
            PostCondition = "Method completes without throwing")]
        [Test]
        public async Task UnloadProjectAsync_NonExistentProject_NoError()
        {
            // Act & Assert - should not throw
            await projectManager.UnloadProjectAsync("non-existent-project");
        }

        #endregion

        #region GetVirtualTagStatisticsAsync Tests

        [UnitTestAttribute(
            Identifier = "BCED46CA-BB5A-42D6-958F-C4D04187D0AB",
            Purpose = "GetVirtualTagStatisticsAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task GetVirtualTagStatisticsAsync_NonExistentProject_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.GetVirtualTagStatisticsAsync("non-existent"));
        }

        #endregion

        #region GetProjectConfigurationContentAsync Tests

        [UnitTestAttribute(
            Identifier = "0073EE2F-AC10-4041-B2EF-8B3AC6657EA0",
            Purpose = "GetProjectConfigurationContentAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task GetProjectConfigurationContentAsync_NonExistentProject_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.GetProjectConfigurationContentAsync("non-existent"));
        }

        #endregion

        #region ValidateConfigurationUpdatesAsync Tests

        [UnitTestAttribute(
            Identifier = "1015C419-4A8F-4897-85E8-8DFFB3EACE1F",
            Purpose = "ValidateConfigurationUpdatesAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task ValidateConfigurationUpdatesAsync_NonExistentProject_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.ValidateConfigurationUpdatesAsync("non-existent", "content"));
        }

        #endregion

        #region RefreshProjectDataSourcesAsync Tests

        [UnitTestAttribute(
            Identifier = "7457D1B7-927F-4809-932B-FA39A48D6A2A",
            Purpose = "RefreshProjectDataSourcesAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task RefreshProjectDataSourcesAsync_NonExistentProject_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.RefreshProjectDataSourcesAsync("non-existent"));
        }

        #endregion

        #region RefreshProjectDocumentsAsync Tests

        [UnitTestAttribute(
            Identifier = "1371BBC7-E778-4F7A-B71E-B6C74B0EFA34",
            Purpose = "RefreshProjectDocumentsAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task RefreshProjectDocumentsAsync_NonExistentProject_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.RefreshProjectDocumentsAsync("non-existent", false));
        }

        #endregion

        #region RefreshDocumentAsync Tests

        [UnitTestAttribute(
            Identifier = "64D534D0-DA0A-4E47-9869-C744E628B78A",
            Purpose = "RefreshDocumentAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task RefreshDocumentAsync_NonExistentProject_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.RefreshDocumentAsync("non-existent", "doc1"));
        }

        #endregion

        #region GetTagContentWithContentControlAsync Tests

        [UnitTestAttribute(
            Identifier = "CCC91070-FEE9-4A27-BD92-A324FF6CA90F",
            Purpose = "GetTagContentWithContentControlAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task GetTagContentWithContentControlAsync_NonExistentProject_Throws()
        {
            // Arrange
            var request = new RoboClerkContentControlTagRequest
            {
                DocumentId = "doc.docx",
                ContentControlId = "cc1",
                RoboClerkTag = "@@SLMS:SR()@@"
            };

            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.GetTagContentWithContentControlAsync("non-existent", request));
        }

        #endregion

        #region GetContentCreatorMetadataAsync Tests

        [UnitTestAttribute(
            Identifier = "AA6C2F08-FDEE-4F4C-A44F-70C049BDDA84",
            Purpose = "GetContentCreatorMetadataAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task GetContentCreatorMetadataAsync_NonExistentProject_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.GetContentCreatorMetadataAsync("non-existent"));
        }

        #endregion

        #region GetTemplateFileContentAsync Tests

        [UnitTestAttribute(
            Identifier = "434A039A-04BA-4A61-9A56-1643D5AC0E10",
            Purpose = "GetTemplateFileContentAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task GetTemplateFileContentAsync_NonExistentProject_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.GetTemplateFileContentAsync("non-existent", "file.docx"));
        }

        [UnitTestAttribute(
            Identifier = "8B53D3F8-12A9-40DA-B1B0-E4D0917A5BDF",
            Purpose = "GetTemplateFileContentAsync throws for empty filename",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task GetTemplateFileContentAsync_EmptyFilename_Throws()
        {
            await LoadTestProject();
            await Assert.ThrowsAsync<ArgumentException>(() => projectManager.GetTemplateFileContentAsync(projectId, string.Empty));
            await mockSharePointProvider.DidNotReceive().ReadAllBytesAsync(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "078F1BBF-8BBA-4CDC-AF1E-34B43B086F6D",
            Purpose = "GetTemplateFileContentAsync rejects non-docx files",
            PostCondition = "ArgumentException is thrown for non-docx files")]
        [Test]
        public async Task GetTemplateFileContentAsync_NonDocxFile_Throws()
        {
            await LoadTestProject();
            await Assert.ThrowsAsync<ArgumentException>(() => projectManager.GetTemplateFileContentAsync(projectId, "notes.txt"));
            await mockSharePointProvider.DidNotReceive().ReadAllBytesAsync(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "0F131F41-0CF2-4DDB-AA69-4239C943EE06",
            Purpose = "GetTemplateFileContentAsync rejects directory traversal attempts",
            PostCondition = "ArgumentException is thrown for path traversal")]
        [Test]
        public async Task GetTemplateFileContentAsync_DirectoryTraversal_Throws()
        {
            await LoadTestProject();
            foreach (var name in new[] { "../outside.docx", "folder/child.docx", @"folder\child.docx" })
            {
                await Assert.ThrowsAsync<ArgumentException>(() => projectManager.GetTemplateFileContentAsync(projectId, name));
            }
            await mockSharePointProvider.DidNotReceive().ReadAllBytesAsync(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "ca662058-7313-47dd-ad60-dcf85dfbe460",
            Purpose = "GetTemplateFileContentAsync distinguishes a missing DOCX file from an invalid filename",
            PostCondition = "FileNotFoundException is thrown and the missing file is never read")]
        [Test]
        public async Task GetTemplateFileContentAsync_MissingFile_Throws()
        {
            await LoadTestProject();
            mockSharePointProvider.FileExists($"{templateDirectory}/missing.docx").Returns(false);

            await Assert.ThrowsAsync<FileNotFoundException>(() => projectManager.GetTemplateFileContentAsync(projectId, "missing.docx"));
            await mockSharePointProvider.DidNotReceive().ReadAllBytesAsync(Arg.Any<string>());
        }

        #endregion

        #region GetConfigurationValuesAsync Tests

        [UnitTestAttribute(
            Identifier = "218118E4-8AB4-4CCD-812B-CBCADE1EFB9F",
            Purpose = "GetConfigurationValuesAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task GetConfigurationValuesAsync_NonExistentProject_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.GetConfigurationValuesAsync("non-existent"));
        }

        #endregion

        #region UpdateConfigurationValuesAsync Tests

        [UnitTestAttribute(
            Identifier = "D86D101A-1010-4F0B-AD06-372886150A3F",
            Purpose = "UpdateConfigurationValuesAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task UpdateConfigurationValuesAsync_NonExistentProject_Throws()
        {
            // Arrange
            var values = new Dictionary<string, string> { { "key", "value" } };

            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.UpdateConfigurationValuesAsync("non-existent", values));
        }

        #endregion

        #region UpdateProjectConfigurationAsync Tests

        [UnitTestAttribute(
            Identifier = "659013CF-C1FD-40F7-8FB4-4D77AC03560A",
            Purpose = "UpdateProjectConfigurationAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task UpdateProjectConfigurationAsync_NonExistentProject_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.UpdateProjectConfigurationAsync("non-existent", "content"));
        }

        #endregion

        #region GetAvailableTemplateFilesAsync Tests

        [UnitTestAttribute(
            Identifier = "6B8F983C-789B-4E11-8690-6736EE82AA39",
            Purpose = "GetAvailableTemplateFilesAsync throws for non-existent project",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public async Task GetAvailableTemplateFilesAsync_NonExistentProject_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() =>
                projectManager.GetAvailableTemplateFilesAsync("non-existent"));
        }

        #endregion

        #region ValidateProjectForWordAddInAsync Tests

        [UnitTestAttribute(
            Identifier = "8303014B-C3A8-438D-83AD-DC06791563D5",
            Purpose = "ValidateProjectForWordAddInAsync returns false for non-existent project",
            PostCondition = "False is returned")]
        [Test]
        public void ValidateProjectForWordAddInAsync_NonExistentProject_ReturnsFalse()
        {
            // Arrange
            var request = new LoadProjectRequest { ProjectPath = "sp://test" };

            // Act
            var result = projectManager.ValidateProjectForWordAddInAsync("non-existent", request);

            // Assert
            Assert.That(result, Is.False);
        }

        #endregion
    }
}
