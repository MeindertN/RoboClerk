using NUnit.Framework;
using NSubstitute;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.FileProviders;
using RoboClerk.AISystem;
using RoboClerk.ContentCreators;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using NLog.Targets;
using System.Linq;
using System.IO.Abstractions.TestingHelpers;
using System.IO;
using NLog;
using Tomlyn;

namespace RoboClerk.Tests
{
    [TestFixture]
    [Description("These tests test the Program class functionality")]
    internal class TestProgram
    {
        private IConfiguration mockConfiguration = null;
        private IPluginLoader mockPluginLoader = null;
        private IServiceCollection mockServiceCollection = null;
        private MockFileSystem mockFileSystem = null;
        private ILogger mockLogger = null;
        private Logging logging = null;

        [SetUp]
        public void TestSetup()
        {
            mockConfiguration = Substitute.For<IConfiguration>();
            mockPluginLoader = Substitute.For<IPluginLoader>();
            mockServiceCollection = new ServiceCollection();
            mockFileSystem = new MockFileSystem();
            mockLogger = Substitute.For<ILogger>();
            logging = new Logging();
        }

        [TearDown]
        public void TestTearDown()
        {
            // Clean up NLog configuration after each test
            NLog.LogManager.Configuration = null;
        }

        #region AI Plugin Tests (existing)

        [UnitTestAttribute(
            Identifier = "A1B2C3D4-E5F6-7890-ABCD-EF123B567890",
            Purpose = "RegisterAIPlugin validation when AI plugin is configured and found",
            PostCondition = "AI plugin is registered in service collection")]
        [Test]
        public void RegisterAIPlugin_PluginConfiguredAndFound_PluginRegistered()
        {
            // Setup
            var mockAIPlugin = Substitute.For<IAISystemPlugin>();
            mockAIPlugin.Name.Returns("TestAIPlugin");
            mockConfiguration.AIPlugin.Returns("TestAIPlugin");
            mockConfiguration.PluginDirs.Returns(new List<string> { @"c:\temp" });
            mockPluginLoader.LoadByName<IAISystemPlugin>(Arg.Any<string>(), Arg.Is("TestAIPlugin"), Arg.Any<Action<IServiceCollection>>()).Returns(mockAIPlugin);

            // Act
            Assert.DoesNotThrow(() => Program.RegisterAIPlugin(mockServiceCollection, mockConfiguration, mockPluginLoader));

            // Assert: Verify plugin was loaded
            mockPluginLoader.Received().LoadByName<IAISystemPlugin>(
                Arg.Is(@"c:\temp"),
                Arg.Is("TestAIPlugin"),
                Arg.Any<Action<IServiceCollection>>());

            // Verify plugin was registered as singleton
            var serviceDescriptor = mockServiceCollection.FirstOrDefault(s => s.ServiceType == typeof(IAISystemPlugin));
            Assert.That(serviceDescriptor, Is.Not.Null, "AI plugin should be registered in service collection");
            Assert.That(serviceDescriptor.Lifetime, Is.EqualTo(ServiceLifetime.Singleton), "AI plugin should be registered as singleton");
        }

        [UnitTestAttribute(
            Identifier = "0B703F32-F885-4BA9-8753-B7E497A363F1",
            Purpose = "RegisterAIPlugin validation when AI plugin is not configured",
            PostCondition = "No AI plugin is registered in service collection")]
        [Test]
        public void RegisterAIPlugin_PluginNotConfigured_NoPluginRegistered()
        {
            // Setup: Empty AI plugin configuration
            mockConfiguration.AIPlugin.Returns("");

            // Act
            Assert.DoesNotThrow(() => Program.RegisterAIPlugin(mockServiceCollection, mockConfiguration, mockPluginLoader));

            // Assert: Verify plugin loader was not called
            mockPluginLoader.DidNotReceive().LoadByName<IAISystemPlugin>(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<Action<IServiceCollection>>());

            // Verify no AI plugin was registered
            var serviceDescriptor = mockServiceCollection.FirstOrDefault(s => s.ServiceType == typeof(IAISystemPlugin));
            Assert.That(serviceDescriptor, Is.Null, "No AI plugin should be registered when not configured");
        }

        [UnitTestAttribute(
            Identifier = "92032436-1A13-43EB-89F0-69FB4B1A10BC",
            Purpose = "RegisterAIPlugin validation when AI plugin is null",
            PostCondition = "No AI plugin is registered in service collection")]
        [Test]
        public void RegisterAIPlugin_PluginNull_NoPluginRegistered()
        {
            // Setup: Null AI plugin configuration
            mockConfiguration.AIPlugin.Returns((string)null);

            // Act
            Assert.DoesNotThrow(() => Program.RegisterAIPlugin(mockServiceCollection, mockConfiguration, mockPluginLoader));

            // Assert: Verify plugin loader was not called
            mockPluginLoader.DidNotReceive().LoadByName<IAISystemPlugin>(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<Action<IServiceCollection>>());

            // Verify no AI plugin was registered
            var serviceDescriptor = mockServiceCollection.FirstOrDefault(s => s.ServiceType == typeof(IAISystemPlugin));
            Assert.That(serviceDescriptor, Is.Null, "No AI plugin should be registered when configuration is null");
        }

        [UnitTestAttribute(
            Identifier = "F0A34F91-92C2-4F23-844C-D6BD29B85C58",
            Purpose = "LoadAIPlugin validation when plugin is found",
            PostCondition = "Plugin is loaded and initialized successfully")]
        [Test]
        public void LoadAIPlugin_PluginFound_PluginLoadedAndInitialized()
        {
            // Setup
            var mockAIPlugin = Substitute.For<IAISystemPlugin>();
            mockAIPlugin.Name.Returns("TestAIPlugin");
            mockConfiguration.AIPlugin.Returns("TestAIPlugin");
            mockConfiguration.PluginDirs.Returns(new List<string> { @"c:\temp" });
            mockPluginLoader.LoadByName<IAISystemPlugin>(Arg.Any<string>(), Arg.Is("TestAIPlugin"), Arg.Any<Action<IServiceCollection>>()).Returns(mockAIPlugin);

            // Act
            var result = Program.LoadAIPlugin(mockConfiguration, mockPluginLoader);

            // Assert
            Assert.That(result, Is.Not.Null, "LoadAIPlugin should return a plugin instance");
            Assert.That(result, Is.EqualTo(mockAIPlugin), "LoadAIPlugin should return the mock plugin");

            // Verify plugin was loaded from correct directory
            mockPluginLoader.Received().LoadByName<IAISystemPlugin>(
                Arg.Is(@"c:\temp"),
                Arg.Is("TestAIPlugin"),
                Arg.Any<Action<IServiceCollection>>());

            // Verify plugin was initialized
            mockAIPlugin.Received().InitializePlugin(mockConfiguration);
        }

        [UnitTestAttribute(
            Identifier = "4A519D68-58D0-4C2E-BC83-A963A63E0367",
            Purpose = "LoadAIPlugin validation when plugin is not found in any directory",
            PostCondition = "Null is returned and warning is logged")]
        [Test]
        public void LoadAIPlugin_PluginNotFound_NullReturnedAndWarningLogged()
        {
            // Setup logging target to capture messages
            var logTarget = new MemoryTarget("TestTarget");
            logTarget.Layout = "${level}: ${message}";

            var nlogConfig = NLog.LogManager.Configuration ?? new NLog.Config.LoggingConfiguration();
            nlogConfig.AddTarget(logTarget);
            nlogConfig.AddRuleForAllLevels(logTarget);
            NLog.LogManager.Configuration = nlogConfig;

            try
            {
                // Setup: Plugin not found in any directory
                mockConfiguration.AIPlugin.Returns("NonExistentPlugin");
                mockConfiguration.PluginDirs.Returns(new List<string> { "dir1", "dir2" });
                mockPluginLoader.LoadByName<IAISystemPlugin>(Arg.Any<string>(), Arg.Is("NonExistentPlugin"), Arg.Any<Action<IServiceCollection>>()).Returns((IAISystemPlugin)null);

                // Act
                var result = Program.LoadAIPlugin(mockConfiguration, mockPluginLoader);

                // Assert
                Assert.That(result, Is.Null, "LoadAIPlugin should return null when plugin is not found");

                // Verify plugin loader was called for each directory
                mockPluginLoader.Received().LoadByName<IAISystemPlugin>(
                    Arg.Is("dir1"),
                    Arg.Is("NonExistentPlugin"),
                    Arg.Any<Action<IServiceCollection>>());

                mockPluginLoader.Received().LoadByName<IAISystemPlugin>(
                    Arg.Is("dir2"),
                    Arg.Is("NonExistentPlugin"),
                    Arg.Any<Action<IServiceCollection>>());

                // Verify warning was logged
                var logMessages = logTarget.Logs;
                var warningMessages = logMessages.Where(log => log.Contains("Warn:")).ToList();
                Assert.That(warningMessages.Any(msg => msg.Contains("Could not find AI plugin 'NonExistentPlugin'")), 
                    Is.True, "Expected warning message about plugin not found");
            }
            finally
            {
                // Clean up
                NLog.LogManager.Configuration = null;
            }
        }

        [UnitTestAttribute(
            Identifier = "640A2218-3DA9-4E5E-BF2C-8CF5074700AD",
            Purpose = "LoadAIPlugin validation when plugin is found in second directory",
            PostCondition = "Plugin is loaded from second directory after first fails")]
        [Test]
        public void LoadAIPlugin_PluginFoundInSecondDirectory_PluginLoadedFromSecondDirectory()
        {
            // Setup
            var mockAIPlugin = Substitute.For<IAISystemPlugin>();
            mockAIPlugin.Name.Returns("TestAIPlugin");
            mockConfiguration.AIPlugin.Returns("TestAIPlugin");
            mockConfiguration.PluginDirs.Returns(new List<string> { "dir1", "dir2" });

            // First directory returns null, second directory returns plugin
            mockPluginLoader.LoadByName<IAISystemPlugin>(Arg.Is("dir1"), Arg.Is("TestAIPlugin"), Arg.Any<Action<IServiceCollection>>()).Returns((IAISystemPlugin)null);
            mockPluginLoader.LoadByName<IAISystemPlugin>(Arg.Is("dir2"), Arg.Is("TestAIPlugin"), Arg.Any<Action<IServiceCollection>>()).Returns(mockAIPlugin);

            // Act
            var result = Program.LoadAIPlugin(mockConfiguration, mockPluginLoader);

            // Assert
            Assert.That(result, Is.Not.Null, "LoadAIPlugin should return a plugin instance");
            Assert.That(result, Is.EqualTo(mockAIPlugin), "LoadAIPlugin should return the mock plugin");

            // Verify plugin loader was called for both directories
            mockPluginLoader.Received().LoadByName<IAISystemPlugin>(
                Arg.Is("dir1"),
                Arg.Is("TestAIPlugin"),
                Arg.Any<Action<IServiceCollection>>());

            mockPluginLoader.Received().LoadByName<IAISystemPlugin>(
                Arg.Is("dir2"),
                Arg.Is("TestAIPlugin"),
                Arg.Any<Action<IServiceCollection>>());

            // Verify plugin was initialized
            mockAIPlugin.Received().InitializePlugin(mockConfiguration);
        }

        [UnitTestAttribute(
            Identifier = "E8869796-48B0-4835-AC61-EFFC31407773",
            Purpose = "LoadAIPlugin validation when plugin loader throws exception",
            PostCondition = "Exception is caught, logged, and next directory is tried")]
        [Test]
        public void LoadAIPlugin_PluginLoaderThrowsException_ExceptionHandledAndNextDirectoryTried()
        {
            // Setup logging target to capture messages
            var logTarget = new MemoryTarget("TestTarget");
            logTarget.Layout = "${level}: ${message}";

            var nlogConfig = NLog.LogManager.Configuration ?? new NLog.Config.LoggingConfiguration();
            nlogConfig.AddTarget(logTarget);
            nlogConfig.AddRuleForAllLevels(logTarget);
            NLog.LogManager.Configuration = nlogConfig;

            try
            {
                // Setup
                var mockAIPlugin = Substitute.For<IAISystemPlugin>();
                mockAIPlugin.Name.Returns("TestAIPlugin");
                mockConfiguration.AIPlugin.Returns("TestAIPlugin");
                mockConfiguration.PluginDirs.Returns(new List<string> { "dir1", "dir2" });

                // First directory throws exception, second directory returns plugin
                mockPluginLoader.When(x => x.LoadByName<IAISystemPlugin>(Arg.Is("dir1"), Arg.Is("TestAIPlugin"), Arg.Any<Action<IServiceCollection>>()))
                    .Do(x => { throw new Exception("Plugin loader error in dir1"); });
                mockPluginLoader.LoadByName<IAISystemPlugin>(Arg.Is("dir2"), Arg.Is("TestAIPlugin"), Arg.Any<Action<IServiceCollection>>()).Returns(mockAIPlugin);

                // Act
                var result = Program.LoadAIPlugin(mockConfiguration, mockPluginLoader);

                // Assert
                Assert.That(result, Is.Not.Null, "LoadAIPlugin should return a plugin instance despite exception in first directory");
                Assert.That(result, Is.EqualTo(mockAIPlugin), "LoadAIPlugin should return the mock plugin from second directory");

                // Verify warning was logged for the exception
                var logMessages = logTarget.Logs;
                var warningMessages = logMessages.Where(log => log.Contains("Warn:")).ToList();
                Assert.That(warningMessages.Any(msg => msg.Contains("Error loading AI plugin from directory dir1")), 
                    Is.True, "Expected warning message about plugin loading error");

                // Verify plugin was initialized
                mockAIPlugin.Received().InitializePlugin(mockConfiguration);
            }
            finally
            {
                // Clean up
                NLog.LogManager.Configuration = null;
            }
        }

        [UnitTestAttribute(
            Identifier = "8E099A06-E9C2-47D2-AC0E-2933F3C0CA34",
            Purpose = "LoadAIPlugin validation when plugin initialization throws exception",
            PostCondition = "null is returned due to initialization failure")]
        [Test]
        public void LoadAIPlugin_PluginInitializationThrowsException_PluginReturnedDespiteInitFailure()
        {
            // Setup
            var mockAIPlugin = Substitute.For<IAISystemPlugin>();
            mockAIPlugin.Name.Returns("TestAIPlugin");
            mockAIPlugin.When(x => x.InitializePlugin(Arg.Any<IConfiguration>())).Do(x => { throw new Exception("Plugin initialization failed"); });
            mockConfiguration.AIPlugin.Returns("TestAIPlugin");
            mockConfiguration.PluginDirs.Returns(new List<string> { @"c:\temp" });
            mockPluginLoader.LoadByName<IAISystemPlugin>(Arg.Any<string>(), Arg.Is("TestAIPlugin"), Arg.Any<Action<IServiceCollection>>()).Returns(mockAIPlugin);

            // Act & Assert: Should not throw exception
            var result = Program.LoadAIPlugin(mockConfiguration, mockPluginLoader);

            // Assert
            Assert.That(result, Is.Null, "LoadAIPlugin should return null when initialization fails");

            // Verify plugin was loaded
            mockPluginLoader.Received().LoadByName<IAISystemPlugin>(
                Arg.Is(@"c:\temp"),
                Arg.Is("TestAIPlugin"),
                Arg.Any<Action<IServiceCollection>>());

            // Verify initialization was attempted
            mockAIPlugin.Received().InitializePlugin(mockConfiguration);
        }

        #endregion

        #region ConfigureLogging Tests

        [UnitTestAttribute(
            Identifier = "7FBA85E0-58EB-4ECC-9089-B3CE514A0F2B",
            Purpose = "ConfigureLogging validation with DEBUG log level",
            PostCondition = "NLog configuration is set up with DEBUG level")]
        [Test]
        public void ConfigureLogging_DebugLevel_DebugConfigurationSet()
        {
            logging.ConfigureLogging("DEBUG");

            Assert.That(LogManager.Configuration.LoggingRules.Single().Levels,
                Is.EquivalentTo(new[] { LogLevel.Debug, LogLevel.Info, LogLevel.Warn, LogLevel.Error, LogLevel.Fatal }));
        }

        [UnitTestAttribute(
            Identifier = "E0B4302A-B9EB-4BC3-AC6D-EB096962B039",
            Purpose = "ConfigureLogging validation with WARN log level",
            PostCondition = "NLog configuration is set up with WARN level")]
        [Test]
        public void ConfigureLogging_WarnLevel_WarnConfigurationSet()
        {
            logging.ConfigureLogging("WARN");

            Assert.That(LogManager.Configuration.LoggingRules.Single().Levels,
                Is.EquivalentTo(new[] { LogLevel.Warn, LogLevel.Error, LogLevel.Fatal }));
        }

        [UnitTestAttribute(
            Identifier = "4C0A5921-67DA-451B-A111-AF695D862871",
            Purpose = "ConfigureLogging validation with default (INFO) log level",
            PostCondition = "NLog configuration is set up with INFO level")]
        [Test]
        public void ConfigureLogging_DefaultLevel_InfoConfigurationSet()
        {
            logging.ConfigureLogging("INFO");

            Assert.That(LogManager.Configuration.LoggingRules.Single().Levels,
                Is.EquivalentTo(new[] { LogLevel.Info, LogLevel.Warn, LogLevel.Error, LogLevel.Fatal }));
        }

        [UnitTestAttribute(
            Identifier = "5D958B36-66EF-4356-A2EB-8C040AB44732",
            Purpose = "Configure logging with an unrecognized log level",
            PostCondition = "Logging falls back to INFO and enables only INFO, WARN, ERROR and FATAL")]
        [Test]
        public void ConfigureLogging_InvalidLevel_FallsBackToInfo()
        {
            logging.ConfigureLogging("INVALID");

            Assert.That(LogManager.Configuration.LoggingRules.Single().Levels,
                Is.EquivalentTo(new[] { LogLevel.Info, LogLevel.Warn, LogLevel.Error, LogLevel.Fatal }));
        }

        #endregion

        #region Configuration override tests

        [UnitTestAttribute(
            Identifier = "0128E314-6E86-46D2-B5EA-C889229D294C",
            Purpose = "Parse command-line overrides including an equals sign inside a value",
            PostCondition = "Dictionary with parsed options is returned")]
        [Test]
        public void GetConfigOptions_ValidOptions_DictionaryReturned()
        {
            // Setup
            var commandlineOptions = new List<string> { "Key1=Value1", "Key2=Value2", "Redmine.Risk.fields.severity=Score=Impact" };

            // Act
            var result = ConfigurationOverrides.Parse(commandlineOptions);

            // Assert
            Assert.That(result, Is.Not.Null, "Result should not be null");
            Assert.That(result.Count, Is.EqualTo(3), "Should have 3 parsed options");
            Assert.That(result["Key1"], Is.EqualTo("Value1"), "Key1 should have correct value");
            Assert.That(result["Key2"], Is.EqualTo("Value2"), "Key2 should have correct value");
            Assert.That(result["Redmine.Risk.fields.severity"], Is.EqualTo("Score=Impact"));
        }

        [UnitTestAttribute(
            Identifier = "2ECEE73D-70D7-4796-97BC-18FD467D2B36",
            Purpose = "Parse overrides separated by comma tokens",
            PostCondition = "Comma separators are ignored")]
        [Test]
        public void GetConfigOptions_WithCommaSeparators_CommasIgnored()
        {
            // Setup
            var commandlineOptions = new List<string> { "Key1=Value1", ",", "Key2=Value2", ",", "Key3=Value3" };

            // Act
            var result = ConfigurationOverrides.Parse(commandlineOptions);

            // Assert
            Assert.That(result, Is.Not.Null, "Result should not be null");
            Assert.That(result.Count, Is.EqualTo(3), "Should have 3 parsed options (commas ignored)");
            Assert.That(result["Key1"], Is.EqualTo("Value1"), "Key1 should have correct value");
            Assert.That(result["Key2"], Is.EqualTo("Value2"), "Key2 should have correct value");
            Assert.That(result["Key3"], Is.EqualTo("Value3"), "Key3 should have correct value");
        }

        [UnitTestAttribute(
            Identifier = "95D1F313-E2B6-40A5-9E6F-0CE9643888E4",
            Purpose = "Reject malformed overrides without echoing the argument",
            PostCondition = "The message identifies the position and expected syntax without the input value")]
        [Test]
        public void GetConfigOptions_InvalidFormat_ExceptionThrown()
        {
            // Setup
            var commandlineOptions = new List<string> { "Key1=Value1", "InvalidOptionWithoutEquals", "Key3=Value3" };

            // Act & Assert
            var ex = Assert.Throws<ArgumentException>(() => ConfigurationOverrides.Parse(commandlineOptions));
            Assert.That(ex.Message, Does.Contain("position 2").And.Contain("<IDENTIFIER>=<VALUE>"));
            Assert.That(ex.Message, Does.Not.Contain("InvalidOptionWithoutEquals"));
        }

        [UnitTestAttribute(
            Identifier = "D2B69625-C9C9-4C76-8FEF-2877E0E95F28",
            Purpose = "Parse an empty list of command-line overrides",
            PostCondition = "Empty dictionary is returned")]
        [Test]
        public void GetConfigOptions_EmptyInput_EmptyDictionaryReturned()
        {
            // Setup
            var commandlineOptions = new List<string>();

            // Act
            var result = ConfigurationOverrides.Parse(commandlineOptions);

            // Assert
            Assert.That(result, Is.Not.Null, "Result should not be null");
            Assert.That(result.Count, Is.EqualTo(0), "Should have empty dictionary");
        }

        #endregion

        #region CleanOutputDirectory Tests

        [UnitTestAttribute(
            Identifier = "E5D86761-D357-46DE-B857-ACCD50E67A32",
            Purpose = "Clean an output directory containing generated files, a .gitignore file and a subdirectory",
            PostCondition = "Cleanup removes the generated files and preserves .gitignore, nested files and files outside the output directory")]
        [Test]
        public void CleanOutputDirectory_WithMixedFiles_CorrectFilesDeleted()
        {
            var outputDir = TestingHelpers.ConvertFilePath(@"C:\project\output");
            var gitIgnore = mockFileSystem.Path.Combine(outputDir, ".gitignore");
            var archivedFile = mockFileSystem.Path.Combine(outputDir, "archive", "document1.html");
            var inputFile = TestingHelpers.ConvertFilePath(@"C:\project\input\document2.adoc");
            mockFileSystem.AddFile(gitIgnore, new MockFileData("*.html"));
            mockFileSystem.AddFile(archivedFile, new MockFileData("archived document"));
            mockFileSystem.AddFile(inputFile, new MockFileData("source document"));
            foreach (var name in new[] { "document1.html", "document2.adoc", "RoboClerkLog.txt", "temp.tmp" })
            {
                mockFileSystem.AddFile(mockFileSystem.Path.Combine(outputDir, name), new MockFileData("generated content"));
            }
            var fileProvider = new LocalFileSystemPlugin(mockFileSystem);

            Program.CleanOutputDirectory(fileProvider, outputDir, mockLogger);

            Assert.That(mockFileSystem.Directory.GetFiles(outputDir), Is.EquivalentTo(new[] { gitIgnore }));
            Assert.That(mockFileSystem.File.ReadAllText(gitIgnore), Is.EqualTo("*.html"));
            Assert.That(mockFileSystem.File.ReadAllText(archivedFile), Is.EqualTo("archived document"));
            Assert.That(mockFileSystem.File.ReadAllText(inputFile), Is.EqualTo("source document"));
            mockLogger.Received().Info("Cleaning output directory.");
        }

        [UnitTestAttribute(
            Identifier = "39269492-35FA-46E4-AF2A-ECE557B81FD3",
            Purpose = "Attempt to clean a missing output directory",
            PostCondition = "Cleanup throws DirectoryNotFoundException, leaves the directory absent and preserves the input file")]
        [Test]
        public void CleanOutputDirectory_NonExistentDirectory_ExceptionThrown()
        {
            var outputDir = TestingHelpers.ConvertFilePath(@"C:\project\output");
            var inputFile = TestingHelpers.ConvertFilePath(@"C:\project\input\document.adoc");
            mockFileSystem.AddFile(inputFile, new MockFileData("source document"));
            var fileProvider = new LocalFileSystemPlugin(mockFileSystem);

            Assert.Throws<DirectoryNotFoundException>(() => Program.CleanOutputDirectory(fileProvider, outputDir, mockLogger));

            Assert.That(mockFileSystem.Directory.Exists(outputDir), Is.False);
            Assert.That(mockFileSystem.File.ReadAllText(inputFile), Is.EqualTo("source document"));
        }

        #endregion

        #region RegisterContentCreators Tests

        [UnitTestAttribute(
            Identifier = "75CB6CD6-7CC5-4DCD-AEF6-AEC23CF99B1B",
            Purpose = "RegisterContentCreators validation with service collection",
            PostCondition = "Content creators are registered in service collection")]
        [Test]
        public void RegisterContentCreators_WithServiceCollection_ContentCreatorsRegistered()
        {
            // Setup
            var serviceCollection = new ServiceCollection();

            // Act
            Assert.DoesNotThrow(() => Program.RegisterContentCreators(serviceCollection));

            // Assert
            var registeredTypes = serviceCollection.Select(s => s.ServiceType).ToList();
            
            // Verify that some expected content creators are registered
            Assert.That(registeredTypes, Does.Contain(typeof(AIContentCreator)), "AIContentCreator should be registered");
            Assert.That(registeredTypes, Does.Contain(typeof(DocumentationRequirement)), "DocumentationRequirement should be registered");
            Assert.That(registeredTypes, Does.Contain(typeof(SoftwareRequirement)), "SoftwareRequirement should be registered");
            Assert.That(registeredTypes, Does.Contain(typeof(SystemRequirement)), "SystemRequirement should be registered");

            // Verify all are registered as transient
            var contentCreatorServices = serviceCollection.Where(s => typeof(IContentCreator).IsAssignableFrom(s.ServiceType)).ToList();
            Assert.That(contentCreatorServices.All(s => s.Lifetime == ServiceLifetime.Transient), 
                Is.True, "All content creators should be registered as transient");

            // Verify we found a reasonable number of content creators
            Assert.That(contentCreatorServices.Count, Is.GreaterThan(5), "Should register multiple content creators");
        }

        [UnitTestAttribute(
            Identifier = "6A99D617-3CE0-4441-8104-0FD0168C5F46",
            Purpose = "RegisterContentCreators validation with null service collection",
            PostCondition = "Exception is thrown for null service collection")]
        [Test]
        public void RegisterContentCreators_NullServiceCollection_ExceptionThrown()
        {
            // Act & Assert
            Assert.Throws<ArgumentNullException>(() => Program.RegisterContentCreators(null));
        }

        #endregion
    }
}
