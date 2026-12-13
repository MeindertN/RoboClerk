using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.FileProviders;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;

namespace RoboClerk.Tests
{
    internal class TestSourceCodeAnalysisPlugin : SourceCodeAnalysisPluginBase
    {
        public TestSourceCodeAnalysisPlugin(IFileProviderPlugin fileSystem)
            : base(fileSystem)
        {
            name = "TestSourceCodeAnalysisPlugin";
        }

        public override void ConfigureServices(IServiceCollection services)
        {
            //this test plugin does not need to register any services
        }

        public IReadOnlyList<RoboClerk.TestConfiguration> Configurations => TestConfigurations;
        public List<string> SourceFiles => sourceFiles;

        public override void RefreshItems()
        {
            ScanDirectoriesForSourceFiles();
        }
    }

    [TestFixture]
    [Description("Source configuration and file discovery for source code analysis plugins")]
    internal class TestSourceCodeAnalysisPluginBase
    {
        private IConfiguration config;
        private IFileProviderPlugin fileProvider;

        [SetUp]
        public void TestSetup()
        {
            var files = new MockFileSystem();
            foreach (var path in new[]
            {
                @"C:\RoboClerkTest\TestStuff1.cs",
                @"C:\RoboClerkTest\TestStuff2.txt",
                @"C:\RoboClerkTest\TestStuff3.cs",
                @"C:\RoboClerkTest\SubDir\TestStuff4.cs",
                @"C:\RoboClerkTest\Unrelated.cs",
                @"C:\RoboClerkTest2\TestStuff5.cs",
                @"C:\RoboClerkTest2\TestStuff6.txt"
            })
            {
                files.AddFile(TestingHelpers.ConvertFilePath(path), new MockFileData("source"));
            }

            fileProvider = new LocalFileSystemPlugin(files);
            config = Substitute.For<IConfiguration>();
            config.PluginConfigDir.Returns(TestingHelpers.ConvertFilePath(@"C:\"));
            config.ProjectRoot.Returns(TestingHelpers.ConvertFilePath(@"C:\RoboClerkTest"));
        }

        private void ConfigureSources(bool subDirs, bool includeTextFiles = false, string secondDirectory = @"C:\RoboClerkTest2")
        {
            var recursive = subDirs ? "true" : "false";
            var firstMasks = includeTextFiles ? "['Test*.cs', 'Test*.txt']" : "['Test*.cs']";
            var toml = $"""
                UseGit = false

                [[TestConfigurations]]
                Language = "csharp"
                TestDirectory = '{TestingHelpers.ConvertFilePath(@"C:\RoboClerkTest")}'
                SubDirs = {recursive}
                FileMasks = {firstMasks}
                Project = "TestProject1"

                [[TestConfigurations]]
                Language = "csharp"
                TestDirectory = '{TestingHelpers.ConvertFilePath(secondDirectory)}'
                SubDirs = {recursive}
                FileMasks = ["Test*.cs"]
                Project = "TestProject2"
                """;
            fileProvider.WriteAllText(TestingHelpers.ConvertFilePath(@"C:\TestSourceCodeAnalysisPlugin.toml"), toml);
        }

        private void AssertDiscoveredFiles(params string[] firstProjectPaths)
        {
            using var plugin = new TestSourceCodeAnalysisPlugin(fileProvider);
            plugin.InitializePlugin(config);
            plugin.RefreshItems();

            var first = plugin.Configurations.Single(c => c.Project == "TestProject1");
            var second = plugin.Configurations.Single(c => c.Project == "TestProject2");
            var expectedFirst = firstProjectPaths.Select(TestingHelpers.ConvertFilePath).ToArray();
            var expectedSecond = TestingHelpers.ConvertFilePath(@"C:\RoboClerkTest2\TestStuff5.cs");

            Assert.That(first.SourceFiles, Is.EquivalentTo(expectedFirst));
            Assert.That(second.SourceFiles, Is.EquivalentTo(new[] { expectedSecond }));
            Assert.That(plugin.SourceFiles, Is.EquivalentTo(expectedFirst.Append(expectedSecond)));
        }

        [UnitTestAttribute(
            Identifier = "FEDA10DA-717C-47C2-9933-9F304C935B93",
            Purpose = "Construct a source analysis plugin with a local file provider",
            PostCondition = "Construction succeeds without a configuration file")]
        [Test]
        public void CreateSourceCodeAnalysisPlugin()
        {
            using var plugin = new TestSourceCodeAnalysisPlugin(fileProvider);
        }

        [UnitTestAttribute(
            Identifier = "B73B72B4-628A-42B9-A7F6-8AA24775CD9C",
            Purpose = "Initialize two local source configurations",
            PostCondition = "Both projects retain their directories, recursive search setting and C# file mask")]
        [Test]
        public void TestSourceCodeAnalysisPlugin1()
        {
            ConfigureSources(subDirs: true);
            using var plugin = new TestSourceCodeAnalysisPlugin(fileProvider);
            plugin.InitializePlugin(config);

            Assert.That(plugin.Configurations.Select(c => (c.Project, c.TestDirectory)), Is.EquivalentTo(new[]
            {
                ("TestProject1", TestingHelpers.ConvertFilePath(@"C:\RoboClerkTest")),
                ("TestProject2", TestingHelpers.ConvertFilePath(@"C:\RoboClerkTest2"))
            }));
            foreach (var source in plugin.Configurations)
            {
                Assert.That(source.SubDirs, Is.True);
                Assert.That(source.FileMasks, Is.EqualTo(new[] { "Test*.cs" }));
            }
        }

        [UnitTestAttribute(
            Identifier = "5D8F1310-1D33-49C1-93C9-0072428EF215",
            Purpose = "Scan both project roots without searching subdirectories",
            PostCondition = "Each project contains only its matching top-level C# tests and the combined list contains all three once")]
        [Test]
        public void TestSourceCodeAnalysisPlugin3()
        {
            ConfigureSources(subDirs: false);

            AssertDiscoveredFiles(@"C:\RoboClerkTest\TestStuff1.cs", @"C:\RoboClerkTest\TestStuff3.cs");
        }

        [UnitTestAttribute(
            Identifier = "DA02C319-2C9E-4FA0-BCAB-B9DDA56A1E8B",
            Purpose = "Scan both project roots and their subdirectories for C# tests",
            PostCondition = "The first project includes its nested test and all four matching files appear once in the combined list")]
        [Test]
        public void TestSourceCodeAnalysisPlugin4()
        {
            ConfigureSources(subDirs: true);

            AssertDiscoveredFiles(
                @"C:\RoboClerkTest\TestStuff1.cs",
                @"C:\RoboClerkTest\TestStuff3.cs",
                @"C:\RoboClerkTest\SubDir\TestStuff4.cs");
        }

        [UnitTestAttribute(
            Identifier = "8C3E62E3-8B03-4765-8B97-26F5B79E6CFA",
            Purpose = "Add a text file mask to the first project only and scan without recursion",
            PostCondition = "Only the first project includes its text file and the combined list contains exactly four matches")]
        [Test]
        public void TestSourceCodeAnalysisPlugin5()
        {
            ConfigureSources(subDirs: false, includeTextFiles: true);

            AssertDiscoveredFiles(
                @"C:\RoboClerkTest\TestStuff1.cs",
                @"C:\RoboClerkTest\TestStuff2.txt",
                @"C:\RoboClerkTest\TestStuff3.cs");
        }

        [UnitTestAttribute(
            Identifier = "AAE8D0FE-61C4-4E89-A042-BDECEE4D4EAE",
            Purpose = "Initialize with a missing second source directory",
            PostCondition = "DirectoryNotFoundException identifies the missing directory")]
        [Test]
        public void TestSourceCodeAnalysisPlugin6()
        {
            const string missing = @"C:\RoboClerkTest3";
            ConfigureSources(subDirs: false, secondDirectory: missing);
            using var plugin = new TestSourceCodeAnalysisPlugin(fileProvider);

            var error = Assert.Throws<DirectoryNotFoundException>(() => plugin.InitializePlugin(config));
            Assert.That(error.Message, Does.Contain(TestingHelpers.ConvertFilePath(missing)));
        }
    }
}
