using NUnit.Framework;
using NSubstitute;
using RoboClerk.Core.Configuration;
using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Generic;
using System.Reflection;

namespace RoboClerk.Tests
{
    [TestFixture]
    public class TestPluginLoader
    {
        private MockFileSystem _fileSystem;
        private IFileProviderPlugin _fileProviderPlugin;
        private IPluginAssemblyLoader _assemblyLoader;
        private PluginLoader _pluginLoader;
        private readonly string _pluginDir = TestingHelpers.ConvertFilePath(@"C:\plugins");

        [SetUp]
        public void Setup()
        {
            _fileSystem = new MockFileSystem();
            _fileProviderPlugin = Substitute.For<IFileProviderPlugin>();
            _assemblyLoader = Substitute.For<IPluginAssemblyLoader>();
            _pluginLoader = new PluginLoader(_fileSystem, _fileProviderPlugin, _assemblyLoader);
        }

        [UnitTestAttribute(
            Identifier = "41f44c9d-bf2d-46a8-95a8-c60e6182dacd",
            Purpose = "Test LoadAll throws DirectoryNotFoundException when plugin directory does not exist",
            PostCondition = "DirectoryNotFoundException is thrown")]
        [Test]
        public void LoadAll_DirectoryNotFound_ThrowsException()
        {
            Assert.Throws<DirectoryNotFoundException>(() => _pluginLoader.LoadAll<IPlugin>(_pluginDir));
        }

        [UnitTestAttribute(
            Identifier = "4e7f3684-ab20-4749-bb01-5d3f0704e2b5",
            Purpose = "Test LoadAll returns configured ServiceProvider when directory is empty",
            PostCondition = "ServiceProvider is returned with configured globals and file provider")]
        [Test]
        public void LoadAll_EmptyDirectory_ReturnsServiceProviderWithDefaults()
        {
            _fileSystem.AddDirectory(_pluginDir);
            _assemblyLoader.LoadFromDirectory(_pluginDir).Returns(new List<Assembly>());

            bool configured = false;
            var provider = _pluginLoader.LoadAll<IPlugin>(_pluginDir, services => {
                configured = true;
                services.AddSingleton<string>("test");
            });

            Assert.That(configured, Is.True);
            Assert.That(provider.GetService<IFileProviderPlugin>(), Is.Not.Null);
            Assert.That(provider.GetService<string>(), Is.EqualTo("test"));
        }

        [UnitTestAttribute(
            Identifier = "a1632430-28ad-4a0f-8516-dd0e452b907c",
            Purpose = "Test LoadByName throws DirectoryNotFoundException when plugin directory does not exist",
            PostCondition = "DirectoryNotFoundException is thrown")]
        [Test]
        public void LoadByName_DirectoryNotFound_ThrowsException()
        {
            Assert.Throws<DirectoryNotFoundException>(() => _pluginLoader.LoadByName<IPlugin>(_pluginDir, "MyPlugin"));
        }

        private class SelectedPlugin : DataSourcePluginBase
        {
            public SelectedPlugin(IFileProviderPlugin files) : base(files) { }
            public override void InitializePlugin(IConfiguration configuration) { }
            public override void RefreshItems() { }
        }

        private class UnrelatedPlugin : SelectedPlugin
        {
            public UnrelatedPlugin(IFileProviderPlugin files) : base(files) { }

            public override void ConfigureServices(IServiceCollection services)
                => throw new InvalidOperationException("An unrelated plugin was registered.");
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "b2ddaa7a-1bf7-43ad-bea0-597b6b15f65f",
            Purpose = "Named data source lookups only register services for the requested plugin",
            PostCondition = "An unrelated plugin with failing service registration cannot prevent a named lookup or a search in the next directory")]
        public void LoadByName_OnlyRegistersSelectedDataSource()
        {
            _fileSystem.AddDirectory(_pluginDir);
            _assemblyLoader.LoadFromDirectory(_pluginDir).Returns(new[] { typeof(SelectedPlugin).Assembly });

            Assert.That(_pluginLoader.LoadByName<IDataSourcePlugin>(_pluginDir, "MissingPlugin"), Is.Null);
            Assert.That(_pluginLoader.LoadByName<IDataSourcePlugin>(_pluginDir, nameof(SelectedPlugin)), Is.TypeOf<SelectedPlugin>());
        }

        [UnitTestAttribute(
            Identifier = "b5c21913-cf63-4859-ac32-cbd94e1ef7f2",
            Purpose = "Test LoadByName returns null when plugin is not found",
            PostCondition = "Returns null")]
        [Test]
        public void LoadByName_PluginNotFound_ReturnsNull()
        {
            _fileSystem.AddDirectory(_pluginDir);
            _assemblyLoader.LoadFromDirectory(_pluginDir).Returns(new List<Assembly>());

            var result = _pluginLoader.LoadByName<IPlugin>(_pluginDir, "MyPlugin");
            Assert.That(result, Is.Null);
        }
    }
}
