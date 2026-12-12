using CommandLine;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.Core.Configuration;
using System;
using System.IO;
using System.Text.Json;

namespace RoboClerk.Tests
{
    [TestFixture]
    public class TestDataSourcePreview
    {
        private IConfiguration configuration;
        private IPluginLoader loader;
        private IFileProviderPlugin fileProvider;
        private DataSourcePreviewService service;

        [SetUp]
        public void SetUp()
        {
            configuration = Substitute.For<IConfiguration>();
            configuration.PluginDirs.Returns(["first", "second"]);
            loader = Substitute.For<IPluginLoader>();
            fileProvider = Substitute.For<IFileProviderPlugin>();
            service = new DataSourcePreviewService(configuration, loader, fileProvider);
        }

        private IDataSourcePlugin RegisterPreviewPlugin()
        {
            var plugin = Substitute.For<IDataSourcePlugin, IDataSourcePreview>();
            loader.LoadByName<IDataSourcePlugin>("first", "ExamplePlugin", Arg.Any<Action<IServiceCollection>>())
                .Returns((IDataSourcePlugin)null);
            loader.LoadByName<IDataSourcePlugin>("second", "ExamplePlugin", Arg.Any<Action<IServiceCollection>>())
                .Returns(plugin);
            return plugin;
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "4a41ae73-d11a-40d0-8fb7-b16e6bdf75e6",
            Purpose = "A preview can select a single installed plugin and request multiple records independently of the configured import",
            PostCondition = "Only the selected plugin is initialized and each distinct ID is previewed once without refreshing or writing files")]
        public void TestPreviewLoadsOnlySelectedPlugin()
        {
            configuration.DataSourcePlugins.Returns(["UnrelatedPlugin"]);
            var plugin = RegisterPreviewPlugin();
            var provider = (IDataSourcePreview)plugin;
            provider.PreviewItem(Arg.Any<string>()).Returns(call => new DataSourcePreviewItem(call.Arg<string>()));

            var report = service.Preview("ExamplePlugin", ["case-1", "case-2", "case-1"]);

            Assert.That(report.Items, Has.Count.EqualTo(2));
            Assert.That(report.Items[1].ItemId, Is.EqualTo("case-2"));
            plugin.Received(1).InitializePlugin(configuration);
            plugin.DidNotReceive().RefreshItems();
            provider.Received(1).PreviewItem("case-1");
            provider.Received(1).PreviewItem("case-2");
            loader.DidNotReceive().LoadByName<IDataSourcePlugin>(Arg.Any<string>(), "UnrelatedPlugin", Arg.Any<Action<IServiceCollection>>());
            fileProvider.DidNotReceiveWithAnyArgs().WriteAllText(default, default);
            fileProvider.DidNotReceiveWithAnyArgs().DeleteFile(default);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "9e376c7e-86ca-4e8e-89f9-bd14401c8789",
            Purpose = "Preview fails clearly for an installed plugin that has no preview implementation",
            PostCondition = "The error names the plugin and neither initialization nor refresh is attempted")]
        public void TestPreviewUnsupportedPlugin()
        {
            var plugin = Substitute.For<IDataSourcePlugin>();
            loader.LoadByName<IDataSourcePlugin>("first", "LegacyPlugin", Arg.Any<Action<IServiceCollection>>()).Returns(plugin);

            var error = Assert.Throws<NotSupportedException>(() => service.Preview("LegacyPlugin", ["1"]));

            Assert.That(error.Message, Does.Contain("LegacyPlugin").And.Contain("does not support previews"));
            plugin.DidNotReceive().InitializePlugin(Arg.Any<IConfiguration>());
            plugin.DidNotReceive().RefreshItems();
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "c76b4d24-a3bf-4ab8-9668-380d405035c6",
            Purpose = "The CLI prints a single JSON report containing all requested items even when one item fails",
            PostCondition = "The report includes the raw and typed values and diagnostics and the command returns a failing exit code")]
        public void TestPreviewJsonAndFailedExitCode()
        {
            var provider = (IDataSourcePreview)RegisterPreviewPlugin();
            var failed = new DataSourcePreviewItem("7");
            failed.Diagnostics.Add(new(PreviewStatus.Error, "Missing issue"));
            var valid = new DataSourcePreviewItem("8");
            valid.Mappings.Add(new("Risk.fields.severity", "Impact", "3-High", 3, PreviewStatus.Valid));
            provider.PreviewItem("7").Returns(failed);
            provider.PreviewItem("8").Returns(valid);
            var options = Parser.Default.ParseArguments<CommandlineOptions>(
                ["--preview-data-source", "ExamplePlugin", "--item", "7, 8", "--preview-json"]).Value;
            using var output = new StringWriter();

            int exitCode = DataSourcePreviewCommand.Run(options, service, output);

            using var json = JsonDocument.Parse(output.ToString());
            var items = json.RootElement.GetProperty("items");
            var mapping = items[1].GetProperty("mappings")[0];
            Assert.That(exitCode, Is.EqualTo(1));
            Assert.That(items[0].GetProperty("diagnostics")[0].GetProperty("status").GetString(), Is.EqualTo("Error"));
            Assert.That(mapping.GetProperty("rawValue").GetString(), Is.EqualTo("3-High"));
            Assert.That(mapping.GetProperty("value").GetInt32(), Is.EqualTo(3));
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "089f8bec-381e-4c48-b81d-2700d2fe68ec",
            Purpose = "The preview CLI shows available fields, converted values, warnings and a configuration suggestion in text mode",
            PostCondition = "The mapping preview alias produces a readable report and warnings alone allow a successful exit")]
        public void TestPreviewTextReport()
        {
            var provider = (IDataSourcePreview)RegisterPreviewPlugin();
            var item = new DataSourcePreviewItem("123") { SuggestedConfiguration = "[Risk.fields]" };
            item.AvailableFields.Add(new("Tags", new[] { "A", "B" }));
            item.Mappings.Add(new("Risk.fields.category", "Tags", new[] { "A", "B" }, "A, B", PreviewStatus.Warning, "Combined choices"));
            provider.PreviewItem("123").Returns(item);
            var options = Parser.Default.ParseArguments<CommandlineOptions>(["--preview-mappings", "ExamplePlugin", "--item", "123"]).Value;
            using var output = new StringWriter();

            Assert.That(DataSourcePreviewCommand.Run(options, service, output), Is.Zero);
            Assert.That(output.ToString(), Does.Contain("Tags").And.Contain("Risk.fields.category")
                .And.Contain("A, B").And.Contain("Combined choices").And.Contain("[Risk.fields]"));
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "4737d00d-bada-43c6-b3b2-89b6075dc986",
            Purpose = "Incomplete preview arguments cannot fall through to document generation",
            PostCondition = "Partial requests are recognized as preview commands and rejected before any plugin loads")]
        public void TestIncompletePreview()
        {
            foreach (var options in new CommandlineOptions[]
            {
                new() { PreviewItems = "1" },
                new() { PreviewDataSource = "ExamplePlugin" },
                new() { PreviewJson = true },
                new() { PreviewMappings = "ExamplePlugin", PreviewItems = "1,,2" }
            })
            {
                Assert.That(options.PreviewRequested, Is.True);
                Assert.Throws<ArgumentException>(() => DataSourcePreviewCommand.Run(options, service, TextWriter.Null));
            }
            Assert.That(new CommandlineOptions().PreviewRequested, Is.False);
            Assert.That(loader.ReceivedCalls(), Is.Empty);
        }
    }
}
