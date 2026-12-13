using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.Core.Configuration;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;

namespace RoboClerk.Tests
{
    [TestFixture]
    internal class TestDataSourceDisposal
    {
        private IConfiguration configuration;
        private IPluginLoader loader;
        private IFileProviderPlugin files;
        private IDataSourcePlugin first;
        private IDataSourcePlugin second;

        [SetUp]
        public void SetUp()
        {
            configuration = Substitute.For<IConfiguration>();
            configuration.PluginDirs.Returns(new List<string> { "plugins" });
            configuration.DataSourcePlugins.Returns(new List<string> { "first", "second" });
            files = Substitute.For<IFileProviderPlugin, IDisposable>();
            loader = Substitute.For<IPluginLoader, IDisposable>();
            first = Substitute.For<IDataSourcePlugin, IDisposable>();
            second = Substitute.For<IDataSourcePlugin, IDisposable>();
            loader.LoadByName<IDataSourcePlugin>("plugins", "first", Arg.Any<Action<IServiceCollection>>()).Returns(first);
            loader.LoadByName<IDataSourcePlugin>("plugins", "second", Arg.Any<Action<IServiceCollection>>()).Returns(second);
        }

        [UnitTestAttribute(
            Identifier = "f96687a8-1b16-4077-9145-f2b141b2c52e",
            Purpose = "Verify ownership when the loader returns the same plugin twice and the data sources are disposed repeatedly",
            PostCondition = "Each plugin is disposed once and the injected loader and file provider remain open")]
        [Test]
        public void Dispose_RepeatedPluginAndRepeatedDisposal_OnlyReleasesOwnedInstancesOnce()
        {
            configuration.DataSourcePlugins.Returns(new List<string> { "first", "first", "second" });
            var sources = new PluginDataSources(configuration, loader, files);

            sources.Dispose();
            sources.Dispose();

            ((IDisposable)first).Received(1).Dispose();
            ((IDisposable)second).Received(1).Dispose();
            ((IDisposable)loader).DidNotReceive().Dispose();
            ((IDisposable)files).DidNotReceive().Dispose();
        }

        [UnitTestAttribute(
            Identifier = "f9ba8dd5-afb9-4831-a199-d0c9c1236528",
            Purpose = "Verify partial plugin construction is cleaned up even when a plugin throws during disposal",
            PostCondition = "Both plugins receive one disposal call and the original initialization error reaches the caller")]
        [Test]
        public void InitializePlugin_FailsAndCleanupThrows_ReleasesBothPluginsAndPreservesError()
        {
            var failure = new InvalidOperationException("Initialization failed");
            second.When(p => p.InitializePlugin(configuration)).Do(_ => throw failure);
            ((IDisposable)first).When(p => p.Dispose()).Do(_ => throw new InvalidOperationException("Cleanup failed"));

            var error = Assert.Throws<InvalidOperationException>(() => new PluginDataSources(configuration, loader, files));

            Assert.That(error, Is.SameAs(failure));
            ((IDisposable)first).Received(1).Dispose();
            ((IDisposable)second).Received(1).Dispose();
        }

        [UnitTestAttribute(
            Identifier = "75953edb-a608-4663-a26b-72252863bab0",
            Purpose = "Verify cleanup when a plugin fails its initial refresh",
            PostCondition = "The failing plugin is disposed once and no further plugins are loaded")]
        [Test]
        public void RefreshItems_FailsDuringConstruction_ReleasesLoadedPlugin()
        {
            first.When(p => p.RefreshItems()).Do(_ => throw new InvalidOperationException("Refresh failed"));

            Assert.Throws<InvalidOperationException>(() => new PluginDataSources(configuration, loader, files));

            ((IDisposable)first).Received(1).Dispose();
            loader.DidNotReceive().LoadByName<IDataSourcePlugin>("plugins", "second", Arg.Any<Action<IServiceCollection>>());
        }

        [UnitTestAttribute(
            Identifier = "94af6036-3b26-477f-b447-f76429dfcf2a",
            Purpose = "Verify the checkpoint stream and its supporting plugins have separate lifetimes",
            PostCondition = "The stream closes after reading and the plugins are disposed once when the checkpoint data sources close")]
        [Test]
        public void CheckpointDataSources_ValidCheckpoint_ReleasesStreamBeforePlugins()
        {
            using var stream = ConfigureCheckpoint("{}");
            var sources = new CheckpointDataSources(configuration, loader, files, "checkpoint.json");
            Assert.That(stream.CanRead, Is.False);
            ((IDisposable)first).DidNotReceive().Dispose();

            sources.Dispose();
            sources.Dispose();

            ((IDisposable)first).Received(1).Dispose();
            ((IDisposable)second).Received(1).Dispose();
        }

        [UnitTestAttribute(
            Identifier = "567c5a3a-1b36-4eac-9e03-cc2c78a44080",
            Purpose = "Verify resource cleanup when checkpoint deserialization fails",
            PostCondition = "The stream and both plugins are released and the caller receives the JSON error")]
        [Test]
        public void CheckpointDataSources_InvalidCheckpoint_ReleasesStreamAndPlugins()
        {
            using var stream = ConfigureCheckpoint("{");

            Assert.Throws<JsonException>(() => new CheckpointDataSources(configuration, loader, files, "checkpoint.json"));

            Assert.That(stream.CanRead, Is.False);
            ((IDisposable)first).Received(1).Dispose();
            ((IDisposable)second).Received(1).Dispose();
        }

        private Stream ConfigureCheckpoint(string content)
        {
            var path = TestingHelpers.ConvertFilePath(@"C:\temp\checkpoint.json");
            var fileSystem = new MockFileSystem();
            fileSystem.AddFile(path, new MockFileData(content));
            // MockFileStream keeps reporting CanRead after disposal. Use a stream with observable closure.
            var stream = new MemoryStream(fileSystem.File.ReadAllBytes(path));
            configuration.CheckpointConfig.Returns(new CheckpointConfig());
            files.Combine(Arg.Any<string[]>()).Returns(path);
            files.FileExists(path).Returns(true);
            files.OpenRead(path).Returns(stream);
            return stream;
        }
    }
}
