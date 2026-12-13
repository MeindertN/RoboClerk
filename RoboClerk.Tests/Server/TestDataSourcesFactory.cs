using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.FileProviders;
using RoboClerk.Server.Services;
using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    public class TestDataSourcesFactory
    {
        private IPluginLoader pluginLoader;
        private IFileProviderPlugin fileProvider;
        private IConfiguration configuration;

        [SetUp]
        public void Setup()
        {
            pluginLoader = Substitute.For<IPluginLoader>();
            fileProvider = Substitute.For<IFileProviderPlugin>();
            configuration = Substitute.For<IConfiguration>();
            configuration.CheckpointConfig.Returns(new CheckpointConfig());
            configuration.PluginDirs.Returns(new List<string> { "plugins" });
            configuration.DataSourcePlugins.Returns(new List<string>());
        }

        [UnitTestAttribute(
            Identifier = "866CB64A-2BD7-487D-BB3A-100BD6B8F706",
            Purpose = "Construct the factory before a project needs its data sources",
            PostCondition = "Construction does not load plugins or access project files")]
        [Test]
        public void Constructor_DefersPluginAndFileAccess()
        {
            _ = new DataSourcesFactory(pluginLoader, fileProvider);

            Assert.That(pluginLoader.ReceivedCalls(), Is.Empty);
            Assert.That(fileProvider.ReceivedCalls(), Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "87C99E85-0A32-45A1-85A0-F132F768C993",
            Purpose = "Create data sources for a project without a checkpoint file",
            PostCondition = "Plugin data sources are created without accessing any checkpoint files")]
        [Test]
        public void CreateDataSources_NoCheckpointFile_ReturnsPluginDataSources()
        {
            var factory = new DataSourcesFactory(pluginLoader, fileProvider);

            using var sources = factory.CreateDataSources(configuration) as PluginDataSources;

            Assert.That(sources, Is.Not.Null);
            Assert.That(fileProvider.ReceivedCalls(), Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "CB6A8A40-C081-4DC3-8CD9-E7E486A85F91",
            Purpose = "Create data sources with a checkpoint file relative to the template directory",
            PostCondition = "The checkpoint source reads the saved system requirement through the supplied file provider")]
        [Test]
        public void CreateDataSources_WithCheckpointFile_ReturnsCheckpointDataSources()
        {
            var files = new MockFileSystem();
            var directory = TestingHelpers.ConvertFilePath(@"C:\templates");
            files.AddFile(files.Path.Combine(directory, "checkpoint.json"), new MockFileData("""
                { "SystemRequirements": [{ "ItemID": "SR-42", "RequirementDescription": "Saved requirement" }] }
                """));
            configuration.TemplateDir.Returns(directory);
            configuration.CheckpointConfig.CheckpointFile = "checkpoint.json";
            var factory = new DataSourcesFactory(pluginLoader, new LocalFileSystemPlugin(files));

            using var sources = factory.CreateDataSources(configuration) as CheckpointDataSources;

            Assert.That(sources, Is.Not.Null);
            Assert.That(sources.GetSystemRequirement("SR-42").RequirementDescription, Is.EqualTo("Saved requirement"));
        }

        [UnitTestAttribute(
            Identifier = "8A9B3BD6-E136-401D-9797-400A9E1E1259",
            Purpose = "Load the configured data source using the injected plugin loader",
            PostCondition = "The loader receives the project services and the selected plugin is initialized and refreshed once")]
        [Test]
        public void CreateDataSources_UsesPluginLoader()
        {
            var plugin = Substitute.For<IDataSourcePlugin>();
            var services = new ServiceCollection();
            configuration.DataSourcePlugins.Returns(new List<string> { "TestSource" });
            pluginLoader.LoadByName<IDataSourcePlugin>("plugins", "TestSource", Arg.Invoke<IServiceCollection>(services))
                .Returns(plugin);
            var factory = new DataSourcesFactory(pluginLoader, fileProvider);

            using var sources = (PluginDataSources)factory.CreateDataSources(configuration);
            using var provider = services.BuildServiceProvider();

            pluginLoader.Received(1).LoadByName<IDataSourcePlugin>("plugins", "TestSource", Arg.Any<Action<IServiceCollection>>());
            Assert.That(provider.GetRequiredService<IConfiguration>(), Is.SameAs(configuration));
            Assert.That(provider.GetRequiredService<IFileProviderPlugin>(), Is.SameAs(fileProvider));
            plugin.Received(1).InitializePlugin(configuration);
            plugin.Received(1).RefreshItems();
        }

        [UnitTestAttribute(
            Identifier = "287BBB47-2A5B-42A9-B2EA-1313C4061132",
            Purpose = "Read a template from the data sources returned by the factory",
            PostCondition = "The supplied file provider combines the project path and reads the requested template")]
        [Test]
        public void CreateDataSources_UsesFileProvider()
        {
            const string directory = "sp://project/templates";
            const string path = directory + "/section.adoc";
            configuration.TemplateDir.Returns(directory);
            fileProvider.Combine(directory, "section.adoc").Returns(path);
            fileProvider.ReadAllText(path).Returns("Project section");
            var factory = new DataSourcesFactory(pluginLoader, fileProvider);

            using var sources = (PluginDataSources)factory.CreateDataSources(configuration);

            Assert.That(sources.GetTemplateFile("section.adoc"), Is.EqualTo("Project section"));
            fileProvider.Received(1).Combine(directory, "section.adoc");
            fileProvider.Received(1).ReadAllText(path);
        }

        [UnitTestAttribute(
            Identifier = "5F75EBA1-107D-46C3-8B26-512F59F6E3C0",
            Purpose = "Construct the factory without a plugin loader",
            PostCondition = "Construction throws an argument error naming the missing plugin loader")]
        [Test]
        public void Constructor_MissingPluginLoader_Throws()
        {
            var error = Assert.Throws<ArgumentNullException>(() => new DataSourcesFactory(null, fileProvider));
            Assert.That(error.ParamName, Is.EqualTo("pluginLoader"));
        }

        [UnitTestAttribute(
            Identifier = "3551342A-3EC3-41D8-909C-AB9F4375F233",
            Purpose = "Construct the factory without a file provider",
            PostCondition = "Construction throws an argument error naming the missing file provider")]
        [Test]
        public void Constructor_MissingFileProvider_Throws()
        {
            var error = Assert.Throws<ArgumentNullException>(() => new DataSourcesFactory(pluginLoader, null));
            Assert.That(error.ParamName, Is.EqualTo("fileProvider"));
        }
    }
}
