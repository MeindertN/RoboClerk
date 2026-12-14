using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.ContentCreators;
using RoboClerk.Core;
using RoboClerk.Core.Configuration;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Configuration;
using RoboClerk.Server.Services.Documents;
using RoboClerk.Server.Services.Projects;
using RoboClerk.SharePointFileProvider;
using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using static RoboClerk.Tests.Server.ProjectConfigurationTestData;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    public class TestProjectServiceProviderFactory
    {
        private const string PluginName = "SharePointFileProviderPlugin";
        private const string ProjectPath = "sp://site/loaded";
        private const string ConfigPath = "site/loaded/RoboClerkConfig/projectConfig.toml";
        private readonly LoadProjectRequest request = new()
        {
            ProjectPath = ProjectPath,
            SPDriveId = "drive-1",
            SPSiteUrl = "https://site.sharepoint.com"
        };

        private MockFileSystem fileSystem;
        private IConfiguration server;
        private IPluginLoader plugins;
        private IFileProviderPlugin sharePoint;
        private ProjectServiceProviderFactory factory;

        [SetUp]
        public void Setup()
        {
            fileSystem = new MockFileSystem();
            server = CreateBaseConfiguration(fileSystem);
            plugins = Substitute.For<IPluginLoader>();
            sharePoint = Substitute.For<IFileProviderPlugin, IDisposable>();
            sharePoint.GetPathPrefix().Returns("sp://");
            sharePoint.Combine(Arg.Any<string[]>()).Returns(call => string.Join("/", call.Arg<string[]>()));
            factory = new ProjectServiceProviderFactory(server, plugins, fileSystem);
        }

        private IConfiguration LoadConfiguration(string content)
        {
            sharePoint.ReadAllText("sp://" + ConfigPath).Returns(content);
            return ProjectConfigurationService.Load(server, sharePoint, "sp://" + ConfigPath, request, "project-1");
        }

        private ServiceProvider CreateServices(IConfiguration configuration, IFileProviderPlugin files = null) =>
            (ServiceProvider)factory.Create(files ?? sharePoint, configuration, ProjectPath);

        [UnitTestAttribute(
            Identifier = "5ed331f0-1cb0-4d71-b83e-a628eaec9717",
            Purpose = "Initialize and dispose the production SharePoint provider offline with local plugin settings",
            PostCondition = "The drive override is applied and repeated disposal leaves the borrowed file provider open")]
        [Test]
        public void CreateSharePointFileProvider_RealPlugin_DisposesWithoutClosingLocalFiles()
        {
            var local = Substitute.For<IFileProviderPlugin, IDisposable>();
            var path = TestingHelpers.ConvertFilePath(@"C:\plugins\SharePointFileProviderPlugin.toml");
            local.Combine(Arg.Any<string[]>()).Returns(path);
            local.ReadAllText(path).Returns("""
                SPSiteUrl = "https://example.invalid"
                SPClientId = "test-client"
                SPClientSecret = "test-secret"
                SPTenantId = "example.invalid"
                SPDriveId = "default-drive"
                """);
            using var plugin = new SharePointFileProviderPlugin(local);
            plugins.LoadByName<IFileProviderPlugin>("plugins", PluginName, Arg.Any<Action<IServiceCollection>>()).Returns(plugin);

            Assert.That(factory.CreateSharePointFileProvider(request), Is.SameAs(plugin));
            Assert.That(plugin.GetDriveId(), Is.EqualTo(request.SPDriveId));
            plugin.Dispose();
            plugin.Dispose();

            ((IDisposable)local).DidNotReceive().Dispose();
        }

        [UnitTestAttribute(
            Identifier = "94ebb591-afa5-42cc-9544-924877b1b31d",
            Purpose = "Find the SharePoint plugin after an unavailable directory and an empty directory",
            PostCondition = "The first match is initialized once with project settings and access to local files")]
        [Test]
        public void CreateSharePointFileProvider_TriesDirectoriesInOrder_InitializesFirstMatch()
        {
            server.PluginDirs.Clear();
            server.PluginDirs.AddRange(["missing", "empty", "installed", "unused"]);
            var path = TestingHelpers.ConvertFilePath(@"C:\plugins\sharepoint.toml");
            fileSystem.AddFile(path, new MockFileData("local settings"));
            var globals = new ServiceCollection();
            plugins.LoadByName<IFileProviderPlugin>("missing", PluginName, Arg.Any<Action<IServiceCollection>>())
                .Returns(_ => throw new DirectoryNotFoundException());
            plugins.LoadByName<IFileProviderPlugin>("empty", PluginName, Arg.Any<Action<IServiceCollection>>())
                .Returns((IFileProviderPlugin)null);
            plugins.LoadByName<IFileProviderPlugin>("installed", PluginName, Arg.Any<Action<IServiceCollection>>())
                .Returns(call =>
                {
                    call.Arg<Action<IServiceCollection>>()(globals);
                    return sharePoint;
                });

            var result = factory.CreateSharePointFileProvider(request);

            Assert.That(result, Is.SameAs(sharePoint));
            Received.InOrder(() =>
            {
                plugins.LoadByName<IFileProviderPlugin>("missing", PluginName, Arg.Any<Action<IServiceCollection>>());
                plugins.LoadByName<IFileProviderPlugin>("empty", PluginName, Arg.Any<Action<IServiceCollection>>());
                plugins.LoadByName<IFileProviderPlugin>("installed", PluginName, Arg.Any<Action<IServiceCollection>>());
            });
            plugins.DidNotReceive().LoadByName<IFileProviderPlugin>("unused", PluginName, Arg.Any<Action<IServiceCollection>>());
            using var services = globals.BuildServiceProvider();
            Assert.That(services.GetRequiredService<IFileProviderPlugin>().ReadAllText(path), Is.EqualTo("local settings"));
            var settings = services.GetRequiredService<RoboClerk.Configuration.Configuration>();
            sharePoint.Received(1).InitializePlugin(settings);
            Assert.That(settings.GetConfigOverrideValue("SPDriveId"), Is.EqualTo(request.SPDriveId));
            Assert.That(settings.GetConfigOverrideValue("SPSiteUrl"), Is.EqualTo(request.SPSiteUrl));
            Assert.That(server.IsConfigOverridden("SPDriveId"), Is.False);
            Assert.That(server.IsConfigOverridden("SPSiteUrl"), Is.False);
        }

        [UnitTestAttribute(
            Identifier = "d46655c6-220e-4e66-93f4-6eac40f2bf52",
            Purpose = "Handle a SharePoint provider that fails during initialization",
            PostCondition = "The factory disposes the failed provider, returns null and never attempts to read the project")]
        [Test]
        public void CreateSharePointFileProvider_InitializationFails_ReturnsNull()
        {
            plugins.LoadByName<IFileProviderPlugin>("plugins", PluginName, Arg.Any<Action<IServiceCollection>>())
                .Returns(sharePoint);
            sharePoint.When(provider => provider.InitializePlugin(Arg.Any<IConfiguration>()))
                .Do(_ => throw new InvalidOperationException("Invalid settings"));

            Assert.That(factory.CreateSharePointFileProvider(request), Is.Null);
            sharePoint.Received(1).InitializePlugin(Arg.Any<IConfiguration>());
            ((IDisposable)sharePoint).Received(1).Dispose();
            sharePoint.DidNotReceive().ReadAllText(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "cd2b94d2-d232-48c0-8b43-35dcb1476347",
            Purpose = "Route local files and SharePoint project files through the same project provider",
            PostCondition = "Local files use the injected filesystem and configuration reads use the loaded SharePoint path")]
        [Test]
        public void Create_RoutesLocalFilesAndSharePointConfiguration()
        {
            var path = TestingHelpers.ConvertFilePath(@"C:\plugins\local.toml");
            fileSystem.AddFile(path, new MockFileData("local"));
            var configuration = LoadConfiguration(GetValidProjectConfig());
            sharePoint.ReadAllText(ConfigPath).Returns("remote");

            using var services = CreateServices(configuration);
            var files = services.GetRequiredService<IFileProviderPlugin>();

            Assert.That(files.ReadAllText(path), Is.EqualTo("local"));
            Assert.That(services.GetRequiredService<ProjectConfigurationService>().GetContent(), Is.EqualTo("remote"));
            sharePoint.Received(1).ReadAllText(ConfigPath);
            sharePoint.DidNotReceive().ReadAllText(path);
        }

        [UnitTestAttribute(
            Identifier = "c12186ba-0fce-441e-97e6-832130456ef0",
            Purpose = "Rebuild project services with new settings while retaining the initialized file providers",
            PostCondition = "The new provider reuses the file router and plugin loader and isolates configuration-dependent services")]
        [Test]
        public void Create_Reload_KeepsFileRoutingAndRebuildsProjectServices()
        {
            using var first = CreateServices(LoadConfiguration(GetValidProjectConfig()));
            var files = first.GetRequiredService<IFileProviderPlugin>();
            var original = first.GetRequiredService<IDataSources>();
            var changed = LoadConfiguration(GetValidProjectConfig().Replace("Acme Inc.", "New Company"));

            using var second = CreateServices(changed, files);

            Assert.That(second.GetRequiredService<IFileProviderPlugin>(), Is.SameAs(files));
            Assert.That(second.GetRequiredService<IPluginLoader>(), Is.SameAs(plugins));
            Assert.That(second.GetRequiredService<IConfiguration>(), Is.SameAs(changed));
            using var originalScope = first.CreateScope();
            using var nextScope = second.CreateScope();
            using var concurrentScope = second.CreateScope();
            var analysis = nextScope.ServiceProvider.GetRequiredService<ITraceabilityAnalysis>();
            Assert.That(analysis, Is.Not.SameAs(originalScope.ServiceProvider.GetRequiredService<ITraceabilityAnalysis>()));
            Assert.That(analysis, Is.Not.SameAs(concurrentScope.ServiceProvider.GetRequiredService<ITraceabilityAnalysis>()));
            Assert.Throws<InvalidOperationException>(() => second.GetRequiredService<ITraceabilityAnalysis>());
            Assert.That(second.GetRequiredService<TemplateService>(), Is.Not.SameAs(first.GetRequiredService<TemplateService>()));
            Assert.That(second.GetRequiredService<DocumentProcessingService>(),
                Is.Not.SameAs(first.GetRequiredService<DocumentProcessingService>()));
            Assert.That(second.GetRequiredService<DocumentContentControlManager>(),
                Is.Not.SameAs(first.GetRequiredService<DocumentContentControlManager>()));
            Assert.That(second.GetRequiredService<IDataSources>().GetConfigValue("CompanyName"), Is.EqualTo("New Company"));
            Assert.That(original.GetConfigValue("CompanyName"), Is.EqualTo("Acme Inc."));
        }

        [UnitTestAttribute(
            Identifier = "67f1f5d7-19e5-4f88-93d8-85ecbd9e3ad8",
            Purpose = "Resolve a project's data sources repeatedly after creating its content creator factory",
            PostCondition = "The plugin initializes and refreshes once on first use and subsequent resolutions share that instance")]
        [Test]
        public void Create_LoadsDataSourcesLazilyOncePerProvider()
        {
            var source = Substitute.For<IDataSourcePlugin>();
            plugins.LoadByName<IDataSourcePlugin>("plugins", "TestSource", Arg.Any<Action<IServiceCollection>>()).Returns(source);
            var configuration = LoadConfiguration(GetValidProjectConfig().Replace("DataSourcePlugin = []", "DataSourcePlugin = [\"TestSource\"]"));

            using var services = CreateServices(configuration);
            using var scope = services.CreateScope();
            var creators = scope.ServiceProvider.GetRequiredService<IContentCreatorFactory>();
            source.DidNotReceive().InitializePlugin(Arg.Any<IConfiguration>());

            creators.CreateContentCreator(DataSource.Config);
            var sources = services.GetRequiredService<IDataSources>();
            Assert.That(services.GetRequiredService<IDataSources>(), Is.SameAs(sources));
            source.Received(1).InitializePlugin(configuration);
            source.Received(1).RefreshItems();
        }

        [UnitTestAttribute(
            Identifier = "12f5e2da-7e6e-4195-a17c-1970bc6990bc",
            Purpose = "The SharePoint project service provider can construct the Kroki diagram creator",
            PostCondition = "The project's content creator factory resolves a fresh KrokiDiagram and its web resource dependency on each request")]
        [Test]
        public void Create_ResolvesTransientKrokiDiagram()
        {
            using var services = CreateServices(LoadConfiguration(GetValidProjectConfig()));
            using var scope = services.CreateScope();
            var creators = scope.ServiceProvider.GetRequiredService<IContentCreatorFactory>();

            var diagram = creators.CreateContentCreator(DataSource.Web, "KrokiDiagram");

            Assert.That(diagram, Is.TypeOf<KrokiDiagram>());
            Assert.That(creators.CreateContentCreator(DataSource.Web, "KrokiDiagram"), Is.Not.SameAs(diagram));
            Assert.That(services.GetRequiredService<IWebResources>(), Is.Not.SameAs(services.GetRequiredService<IWebResources>()));
        }
    }
}
