using RoboClerk.Core.Configuration;
using RoboClerk.Core.FileProviders;
using System.IO.Abstractions.TestingHelpers;

namespace RoboClerk.Tests.Server
{
    internal static class ProjectConfigurationTestData
    {
        internal const string BaseConfigurationToml = """
            PluginDirs = ["plugins"]
            PluginConfigurationDir = "plugins"
            ClearOutputDir = "False"
            LogLevel = "INFO"
            OutputFormat = "DOCX"
            FileProviderPlugin = "SharePointFileProviderPlugin"
            """;

        internal static IConfiguration CreateBaseConfiguration(MockFileSystem mockFileSystem)
        {
            var configPath = TestingHelpers.ConvertFilePath(@"C:\RoboClerk.toml");
            mockFileSystem.AddFile(configPath, new MockFileData(BaseConfigurationToml));
            return RoboClerk.Configuration.Configuration.CreateBuilder()
                .WithRoboClerkConfig(new LocalFileSystemPlugin(mockFileSystem), configPath)
                .Build();
        }

        internal static string GetValidProjectConfig() => """
            ProjectName = "TestProject"
            ProjectRoot = "sp://testsite/project"
            TemplateDirectory = "sp://testsite/project/Templates"
            PluginConfigurationDir = "sp://testsite/project/Plugins"
            MediaDirectory = ""
            OutputDirectory = "sp://testsite/project/Output"
            DataSourcePlugin = []
            AISystemPlugin = ""

            [Truth.SystemRequirement]
            name = "System Requirement"
            abbreviation = "SR"

            [Truth.SoftwareRequirement]
            name = "Software Requirement"
            abbreviation = "SWR"

            [Truth.DocumentationRequirement]
            name = "Documentation"
            abbreviation = "DOC"

            [Truth.SoftwareSystemTest]
            name = "Test Case"
            abbreviation = "TC"

            [Truth.UnitTest]
            name = "Unit Test"
            abbreviation = "UT"

            [Truth.Risk]
            name = "Risk"
            abbreviation = "RSK"

            [Truth.Anomaly]
            name = "Bug"
            abbreviation = "BG"

            [Truth.SOUP]
            name = "SOUP"
            abbreviation = "SOUP"

            [Truth.DocContent]
            name = "DocContent"
            abbreviation = "DCT"

            [Document.Doc1]
            identifier = "Doc1"
            title = "Test Document"
            abbreviation = "TD"
            template = "template.docx"

            [TraceConfig]
                [TraceConfig.SystemRequirement]
                    SoftwareRequirement.forward = ["ALL"]
                    SoftwareRequirement.backward = ["ALL"]
                    SoftwareRequirement.forwardLink = "Child"
                    SoftwareRequirement.backwardLink = "Parent"

            [CheckpointConfiguration]
            CheckpointFile = ""
            UpdatedSystemRequirementIDs = []
            UpdatedSoftwareRequirementIDs = []
            UpdatedSoftwareSystemTestIDs = []
            UpdatedUnitTestIDs = []
            UpdatedRiskIDs = []
            UpdatedAnomalyIDs = []
            UpdatedSOUPIDs = []
            UpdatedDocumentationRequirementIDs = []
            UpdatedDocContentIDs = []

            [AIFeedback]
            ProvideTemplateContentFeedback = "False"
            TruthItemsAIFeedback = ["SoftwareRequirement"]

            [ConfigValues]
            CompanyName = "Acme Inc."
            SoftwareName = "RoboClerk"
            SoftwareVersion = "0.1"
            ProjectIdentifier = "007"

            """;
    }
}
