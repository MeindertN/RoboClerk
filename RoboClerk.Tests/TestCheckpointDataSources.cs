using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.Extensions;
using NUnit.Framework;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.FileProviders;
using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;

namespace RoboClerk.Tests
{
    [TestFixture]
    [Description("These tests test the RoboClerk Checkpoint Datasources")]
    internal class TestCheckpointDataSources
    {
        private IFileSystem mockFileSystem = null;
        private IFileProviderPlugin mockFileProviderPlugin = null;
        private IDataSourcePlugin mockPlugin = null;
        private IDataSourcePlugin mockDepMgmtPlugin = null;
        private IPluginLoader mockPluginLoader = null;
        private IConfiguration mockConfiguration = null;

        [SetUp]
        public void TestSetup()
        {
            string filecontent2 = @"
{
  ""SystemRequirements"": [
    {
      ""TypeOfRequirement"": 0,
      ""ItemID"": ""11""
    }
],
  ""SoftwareRequirements"": [
    {
      ""TypeOfRequirement"": 1,
      ""ItemID"": ""12""
    }
],
  ""DocumentationRequirements"": [
    {
      ""TypeOfRequirement"": 2,
      ""ItemID"": ""44""
    }
],
  ""DocContents"": [
    {
      ""ItemID"": ""45""
    }
],
  ""Risks"": [
    {
      ""ItemID"": ""15""
    }
],
  ""SOUPs"": [
    {
      ""ItemID"": ""17""
    }
],
  ""SoftwareSystemTests"": [
    {
      ""ItemID"": ""20""
    }
],
  ""UnitTests"": [
    {
      ""ItemID"": ""TestDatasources.cs:49""
    }
],
  ""Anomalies"": [
    {
      ""ItemID"": ""19""
    }
]
}";
            mockFileSystem = new MockFileSystem(new Dictionary<string, MockFileData>
            {
                { TestingHelpers.ConvertFilePath(@"c:\temp\fake.json"), new MockFileData(filecontent2) },
                { TestingHelpers.ConvertFilePath(@"c:\out\placeholder.bin"), new MockFileData(new byte[] { 0x11, 0x33, 0x55, 0xd1 }) },
            });
            mockFileProviderPlugin = new LocalFileSystemPlugin(mockFileSystem);

            mockPlugin = (IDataSourcePlugin)Substitute.For<IPlugin,IDataSourcePlugin>();
            ((IPlugin)mockPlugin).Name.Returns("SLMS Test Plugin");
            ((IPlugin)mockPlugin).Description.Returns("SLMS Test Plugin Description");
            mockPlugin.GetDependencies().Returns(new List<ExternalDependency>());
            mockDepMgmtPlugin = (IDataSourcePlugin)Substitute.For<IPlugin,IDataSourcePlugin>();
            ((IPlugin)mockDepMgmtPlugin).Name.Returns("Dependency Test Plugin");
            ((IPlugin)mockDepMgmtPlugin).Description.Returns("Dependency Test Plugin Description");
            mockDepMgmtPlugin.GetSystemRequirements().Returns(new List<RequirementItem>());
            mockDepMgmtPlugin.GetSoftwareRequirements().Returns(new List<RequirementItem>());
            mockDepMgmtPlugin.GetDocumentationRequirements().Returns(new List<RequirementItem>());
            mockDepMgmtPlugin.GetDocContents().Returns(new List<DocContentItem>());
            mockDepMgmtPlugin.GetAnomalies().Returns(new List<AnomalyItem>());
            mockDepMgmtPlugin.GetUnitTests().Returns(new List<UnitTestItem>());
            mockDepMgmtPlugin.GetSoftwareSystemTests().Returns(new List<SoftwareSystemTestItem>());
            mockDepMgmtPlugin.GetSOUP().Returns(new List<SOUPItem>());
            mockDepMgmtPlugin.GetRisks().Returns(new List<RiskItem>());
            mockDepMgmtPlugin.GetUnitTests().Returns(new List<UnitTestItem>());
            mockPluginLoader = Substitute.For<IPluginLoader>();
            mockConfiguration = Substitute.For<IConfiguration>();

            mockConfiguration.DataSourcePlugins.ReturnsForAnyArgs(new List<string> { "testPlugin2", "testDepPlugin" });
            mockConfiguration.PluginDirs.ReturnsForAnyArgs(new List<string> { TestingHelpers.ConvertFilePath("c:\\temp\\does_not_exist"), TestingHelpers.ConvertFilePath("c:\\temp\\") });
            mockConfiguration.TemplateDir.Returns(TestingHelpers.ConvertFilePath("c:\\temp"));
            mockConfiguration.CheckpointConfig.Returns(new CheckpointConfig());
            mockPluginLoader.LoadByName<IDataSourcePlugin>(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Action<IServiceCollection>>()).Returns((IDataSourcePlugin)null);
            mockPluginLoader.Configure().LoadByName<IDataSourcePlugin>(Arg.Is(TestingHelpers.ConvertFilePath("c:\\temp\\does_not_exist")), Arg.Is("testPlugin2"), Arg.Any<Action<IServiceCollection>>()).Returns((IDataSourcePlugin)mockPlugin);
            mockPluginLoader.Configure().LoadByName<IDataSourcePlugin>(Arg.Is(TestingHelpers.ConvertFilePath("c:\\temp\\does_not_exist")), Arg.Is("testDepPlugin"), Arg.Any<Action<IServiceCollection>>()).Returns((IDataSourcePlugin)mockDepMgmtPlugin);
        }

        [UnitTestAttribute(
        Identifier = "52FBE3FA-153F-4330-A119-5496DE0EF153",
        Purpose = "Open a legacy checkpoint that omits eliminated collections",
        PostCondition = "Active records remain available and the omitted collections are empty")]
        [Test]
        public void CreateCheckpointDatasources()
        {
            using var checkpoint = new CheckpointDataSources(mockConfiguration, mockPluginLoader, mockFileProviderPlugin, "fake.json");

            Assert.That(checkpoint.GetAllSOUP().Single().ItemID, Is.EqualTo("17"));
            Assert.That(checkpoint.GetAllEliminatedSOUP(), Is.Empty);
            Assert.That(checkpoint.GetAllEliminatedAnomalies(), Is.Empty);
            Assert.That(checkpoint.GetAllEliminatedDocContents(), Is.Empty);
        }

        private CheckpointDataSources SaveAndReopenCheckpoint()
        {
            const string fileName = "roundtrip.json";
            using var source = new PluginDataSources(mockConfiguration, mockPluginLoader, mockFileProviderPlugin);
            var path = mockFileSystem.Path.Combine(mockConfiguration.TemplateDir, fileName);
            mockFileSystem.File.WriteAllText(path, source.ToJSON());

            // Reopen without source plugins so the saved file is the only source of records.
            mockConfiguration.DataSourcePlugins.Returns(new List<string>());
            return new CheckpointDataSources(mockConfiguration, mockPluginLoader, mockFileProviderPlugin, fileName);
        }

        [UnitTestAttribute(
            Identifier = "e75040c2-ca10-473d-adaf-4f6152b55cc1",
            Purpose = "Save and reopen eliminated SOUP, anomaly and document content records without live plugins",
            PostCondition = "The checkpoint retains each record's identity, details, links and elimination reason")]
        [Test]
        public void CheckpointRoundTrip_PreservesEliminatedComponentsAnomaliesAndContent()
        {
            var component = new SOUPItem { ItemID = "LIB-1", SOUPName = "Parser", SOUPVersion = "2.1", SOUPLinkedLib = true };
            var anomaly = new AnomalyItem { ItemID = "BUG-1", AnomalyState = "Closed", AnomalySeverity = "High" };
            anomaly.AddLinkedItem(new ItemLink(component.ItemID, ItemLinkType.Affects));
            var content = new DocContentItem { ItemID = "DOC-1", DocContent = "Résumé\nSecond line" };
            mockPlugin.GetEliminatedSOUP().Returns(new[]
            {
                new EliminatedSOUPItem(component, "Old version", EliminationReason.FilteredOut)
            });
            mockPlugin.GetEliminatedAnomalies().Returns(new[]
            {
                new EliminatedAnomalyItem(anomaly, "Component excluded", EliminationReason.LinkedItemMissing)
            });
            mockPlugin.GetEliminatedDocContents().Returns(new[]
            {
                new EliminatedDocContentItem(content, "Ignored document", EliminationReason.IgnoredLinkTarget)
            });

            using var checkpoint = SaveAndReopenCheckpoint();

            var savedComponent = checkpoint.GetAllEliminatedSOUP().Single();
            Assert.That((savedComponent.ItemID, savedComponent.SOUPName, savedComponent.SOUPVersion, savedComponent.SOUPLinkedLib),
                Is.EqualTo(("LIB-1", "Parser", "2.1", true)));
            var savedAnomaly = checkpoint.GetAllEliminatedAnomalies().Single();
            Assert.That((savedAnomaly.ItemID, savedAnomaly.AnomalyState, savedAnomaly.AnomalySeverity),
                Is.EqualTo(("BUG-1", "Closed", "High")));
            Assert.That((savedAnomaly.EliminationType, savedAnomaly.EliminationReason),
                Is.EqualTo((EliminationReason.LinkedItemMissing, "Component excluded")));
            var link = savedAnomaly.LinkedItems.Single();
            Assert.That((link.TargetID, link.LinkType), Is.EqualTo(("LIB-1", ItemLinkType.Affects)));
            var savedContent = checkpoint.GetAllEliminatedDocContents().Single();
            Assert.That((savedContent.ItemID, savedContent.DocContent), Is.EqualTo(("DOC-1", "Résumé\nSecond line")));
        }

        [UnitTestAttribute(
            Identifier = "da7d7025-1cef-46cf-8177-cd39f1b22222",
            Purpose = "Save and reopen eliminated requirements, risks and software system tests",
            PostCondition = "The checkpoint preserves requirement type and state, distinct risk scores and ordered test steps")]
        [Test]
        public void CheckpointRoundTrip_PreservesEliminatedRequirementRiskAndTestDetails()
        {
            var requirement = new RequirementItem(RequirementType.SoftwareRequirement) { ItemID = "SWR-1", RequirementState = "Draft" };
            var risk = new RiskItem { ItemID = "RISK-1", RiskDetectabilityScore = 8, RiskModifiedDetScore = 3 };
            var test = new SoftwareSystemTestItem { ItemID = "TEST-1", TestCaseAutomated = true };
            test.AddTestCaseStep(new TestStep("1", "Open", "Ready"));
            test.AddTestCaseStep(new TestStep("2", "Close", "Done"));
            mockPlugin.GetEliminatedSoftwareRequirements().Returns(new[]
            {
                new EliminatedRequirementItem(requirement, "Draft", EliminationReason.FilteredOut)
            });
            mockPlugin.GetEliminatedRisks().Returns(new[]
            {
                new EliminatedRiskItem(risk, "Out of scope", EliminationReason.FilteredOut)
            });
            mockPlugin.GetEliminatedSoftwareSystemTests().Returns(new[]
            {
                new EliminatedSoftwareSystemTestItem(test, "Missing requirement", EliminationReason.LinkedItemMissing)
            });

            using var checkpoint = SaveAndReopenCheckpoint();

            var savedRequirement = checkpoint.GetAllEliminatedSoftwareRequirements().Single();
            var savedRisk = checkpoint.GetAllEliminatedRisks().Single();
            var savedTest = checkpoint.GetAllEliminatedSoftwareSystemTests().Single();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(savedRequirement.ItemType, Is.EqualTo("SoftwareRequirement"));
                Assert.That(savedRequirement.RequirementType, Is.EqualTo(RequirementType.SoftwareRequirement));
                Assert.That(savedRequirement.RequirementState, Is.EqualTo("Draft"));
                Assert.That((savedRisk.DetectabilityScore, savedRisk.ModifiedDetScore), Is.EqualTo((8, 3)));
                Assert.That(savedTest.TestCaseAutomated, Is.True);
                Assert.That(savedTest.TestCaseSteps.Select(step => (step.Step, step.Action, step.ExpectedResult)),
                    Is.EqualTo(new[] { ("1", "Open", "Ready"), ("2", "Close", "Done") }));
            }
        }

        [UnitTestAttribute(
        Identifier = "B85A9305-BF1A-4889-B828-51FF00D98AF3",
        Purpose = "Checkpoint datasources object is created with invalid file",
        PostCondition = "Exception is thrown")]
        [Test]
        public void CreateCheckpointDatasources2()
        {
            Assert.Throws<Exception>(()=>new CheckpointDataSources(mockConfiguration, mockPluginLoader, mockFileProviderPlugin, "does_not_exist.json"));
        }

        [UnitTestAttribute(
        Identifier = "1296EAD8-9829-4122-81C1-23BE7D9836FE",
        Purpose = "Checkpoint datasources object is created, every item type in the json file is updated, slms plugin indicates removal of items",
        PostCondition = "All items are removed")]
        [Test]
        public void CheckpointDatasourcesUpdate1()
        {
            var cpc = new CheckpointConfig();
            cpc.UpdatedSystemRequirementIDs.Add("11");
            cpc.UpdatedSoftwareRequirementIDs.Add("12");
            cpc.UpdatedDocumentationRequirementIDs.Add("44");
            cpc.UpdatedDocContentIDs.Add("45");
            cpc.UpdatedRiskIDs.Add("15");
            cpc.UpdatedSOUPIDs.Add("17");
            cpc.UpdatedSoftwareSystemTestIDs.Add("20");
            cpc.UpdatedUnitTestIDs.Add("TestDatasources.cs:49");
            cpc.UpdatedAnomalyIDs.Add("19");
            mockConfiguration.CheckpointConfig.Returns(cpc);

            mockPlugin.GetSystemRequirements().Returns(new List<RequirementItem>());
            mockPlugin.GetSoftwareRequirements().Returns(new List<RequirementItem>());
            mockPlugin.GetDocumentationRequirements().Returns(new List<RequirementItem>());
            mockPlugin.GetDocContents().Returns(new List<DocContentItem>());
            mockPlugin.GetAnomalies().Returns(new List<AnomalyItem>());
            mockPlugin.GetUnitTests().Returns(new List<UnitTestItem>());
            mockPlugin.GetSoftwareSystemTests().Returns(new List<SoftwareSystemTestItem>());
            mockPlugin.GetSOUP().Returns(new List<SOUPItem>());
            mockPlugin.GetRisks().Returns(new List<RiskItem>());
            mockPlugin.GetUnitTests().Returns(new List<UnitTestItem>());

            var cpds = new CheckpointDataSources(mockConfiguration, mockPluginLoader, mockFileProviderPlugin, "fake.json");
            
            Assert.That(cpds.GetAllSystemRequirements().Count,Is.EqualTo(0));
            Assert.That(cpds.GetAllSoftwareRequirements().Count, Is.EqualTo(0));
            Assert.That(cpds.GetAllDocumentationRequirements().Count, Is.EqualTo(0));
            Assert.That(cpds.GetAllDocContents().Count, Is.EqualTo(0));
            Assert.That(cpds.GetAllAnomalies().Count, Is.EqualTo(0));
            Assert.That(cpds.GetAllUnitTests().Count, Is.EqualTo(0));
            Assert.That(cpds.GetAllSoftwareSystemTests().Count, Is.EqualTo(0));
            Assert.That(cpds.GetAllSOUP().Count, Is.EqualTo(0));
            Assert.That(cpds.GetAllRisks().Count, Is.EqualTo(0));
        }

        [UnitTestAttribute(
        Identifier = "A41400CE-DEDC-4EFF-9CE5-C2AC5E5C177C",
        Purpose = "Checkpoint datasources object is created, every item type in the json file is updated",
        PostCondition = "Updated items are returned")]
        [Test]
        public void CheckpointDatasourcesUpdate2()
        {
            var cpc = new CheckpointConfig();
            cpc.UpdatedSystemRequirementIDs.Add("11");
            cpc.UpdatedSoftwareRequirementIDs.Add("12");
            cpc.UpdatedDocumentationRequirementIDs.Add("44");
            cpc.UpdatedDocContentIDs.Add("45");
            cpc.UpdatedRiskIDs.Add("15");
            cpc.UpdatedSOUPIDs.Add("17");
            cpc.UpdatedSoftwareSystemTestIDs.Add("20");
            cpc.UpdatedUnitTestIDs.Add("TestDatasources.cs:49");
            cpc.UpdatedAnomalyIDs.Add("19");
            mockConfiguration.CheckpointConfig.Returns(cpc);

            mockPlugin.GetSystemRequirements().Returns(new List<RequirementItem> 
            {
                new RequirementItem(RequirementType.SystemRequirement) { ItemID = "11", ItemCategory = "new"} 
            });
            mockPlugin.GetSoftwareRequirements().Returns(new List<RequirementItem>
            {
                new RequirementItem(RequirementType.SoftwareRequirement) { ItemID = "12", ItemCategory = "new"}
            });
            mockPlugin.GetDocumentationRequirements().Returns(new List<RequirementItem>
            {
                new RequirementItem(RequirementType.DocumentationRequirement) { ItemID = "44", ItemCategory = "new"}
            });
            mockPlugin.GetDocContents().Returns(new List<DocContentItem> 
            {
                new DocContentItem() { ItemID = "45", ItemCategory = "new"}
            });
            mockPlugin.GetAnomalies().Returns(new List<AnomalyItem> 
            {
                new AnomalyItem() {ItemID = "19", ItemCategory = "new"}
            });
            mockPlugin.GetUnitTests().Returns(new List<UnitTestItem>
            {
                new UnitTestItem() { ItemID = "TestDatasources.cs:49", ItemCategory = "new"}
            });
            mockPlugin.GetSoftwareSystemTests().Returns(new List<SoftwareSystemTestItem>
            {
                new SoftwareSystemTestItem() {ItemID = "20", ItemCategory = "new"}
            });
            mockPlugin.GetSOUP().Returns(new List<SOUPItem>
            {
                new SOUPItem() {ItemID = "17", ItemCategory = "new"}
            });
            mockPlugin.GetRisks().Returns(new List<RiskItem>
            {
                new RiskItem() {ItemID = "15", ItemCategory = "new"}
            });

            var cpds = new CheckpointDataSources(mockConfiguration, mockPluginLoader, mockFileProviderPlugin, "fake.json");

            Assert.That(cpds.GetAllSystemRequirements().Count, Is.EqualTo(1));
            Assert.That(cpds.GetAllSoftwareRequirements().Count, Is.EqualTo(1));
            Assert.That(cpds.GetAllDocumentationRequirements().Count, Is.EqualTo(1));
            Assert.That(cpds.GetAllDocContents().Count, Is.EqualTo(1));
            Assert.That(cpds.GetAllAnomalies().Count, Is.EqualTo(1));
            Assert.That(cpds.GetAllUnitTests().Count, Is.EqualTo(1));
            Assert.That(cpds.GetAllSoftwareSystemTests().Count, Is.EqualTo(1));
            Assert.That(cpds.GetAllSOUP().Count, Is.EqualTo(1));
            Assert.That(cpds.GetAllRisks().Count, Is.EqualTo(1));
            Assert.That(cpds.GetAllSystemRequirements()[0].ItemCategory, Is.EqualTo("new"));
            Assert.That(cpds.GetAllSoftwareRequirements()[0].ItemCategory, Is.EqualTo("new"));
            Assert.That(cpds.GetAllDocumentationRequirements()[0].ItemCategory, Is.EqualTo("new"));
            Assert.That(cpds.GetAllDocContents()[0].ItemCategory, Is.EqualTo("new"));
            Assert.That(cpds.GetAllAnomalies()[0].ItemCategory, Is.EqualTo("new"));
            Assert.That(cpds.GetAllUnitTests()[0].ItemCategory, Is.EqualTo("new"));
            Assert.That(cpds.GetAllSoftwareSystemTests()[0].ItemCategory, Is.EqualTo("new"));
            Assert.That(cpds.GetAllSOUP()[0].ItemCategory, Is.EqualTo("new"));
            Assert.That(cpds.GetAllRisks()[0].ItemCategory, Is.EqualTo("new"));
        }

        [UnitTestAttribute(
        Identifier = "329E681A-C084-40FC-828C-8DB00F3A6EBB",
        Purpose = "Checkpoint datasources object is created, external dependencies are requested",
        PostCondition = "External dependencies are retrieved directly from the external dependency plugin")]
        [Test]
        public void CheckpointDatasourcesUpdate3()
        {
            
            mockDepMgmtPlugin.GetDependencies().Returns(new List<ExternalDependency>()
            {
                new ExternalDependency("ext","ver",false)
            });

            var cpds = new CheckpointDataSources(mockConfiguration, mockPluginLoader, mockFileProviderPlugin, "fake.json");

            var extdep = cpds.GetAllExternalDependencies();
            
            Assert.That(extdep.Count, Is.EqualTo(1));
            Assert.That(extdep[0].Name, Is.EqualTo("ext"));
        }

    }
}
