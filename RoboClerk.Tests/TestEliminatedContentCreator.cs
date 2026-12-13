using System;
using System.Linq;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using NSubstitute;
using RoboClerk.Core.Configuration;
using RoboClerk.ContentCreators;
using RoboClerk.Core;
using RoboClerk.Core.ASCIIDOCSupport;

namespace RoboClerk.Tests
{
    [TestFixture]
    [Description("These tests test the Eliminated content creator")]
    internal class TestEliminatedContentCreator
    {
        private IConfiguration config = null;
        private IDataSources dataSources = null;
        private ITraceabilityAnalysis traceAnalysis = null;
        private DocumentConfig documentConfig = null;
        private Eliminated eliminatedContentCreator = null;
        private IRoboClerkTag tag = null;
        private TraceEntity eliminatedTE = null;

        [SetUp]
        public void TestSetup()
        {
            config = Substitute.For<IConfiguration>();
            config.OutputFormat.Returns("ASCIIDOC");
            config.ProjectID.Returns(nameof(TestEliminatedContentCreator));

            dataSources = Substitute.For<IDataSources>();
            traceAnalysis = Substitute.For<ITraceabilityAnalysis>();
            documentConfig = new DocumentConfig("EliminatedItems", "docID", "Eliminated Items Document", "EID", @"c:\in\template.adoc");

            eliminatedTE = new TraceEntity("Eliminated", "Eliminated Item", "EI", TraceEntityType.Eliminated);
            traceAnalysis.GetTraceEntityForAnyProperty("Eliminated").Returns(eliminatedTE);
            traceAnalysis.GetTraceEntityForID("Eliminated").Returns(eliminatedTE);
            traceAnalysis.GetTraceEntityForTitle("Eliminated Items Document").Returns(
                new TraceEntity("docID", "Eliminated Items Document", "EID", TraceEntityType.Document));

            eliminatedContentCreator = new Eliminated(dataSources, traceAnalysis, config);

            tag = new RoboClerkTextTag(0, 29, "@@SLMS:Eliminated(TYPE=ALL)@@", true);
            dataSources.GetTemplateFile(@"./ItemTemplates/ASCIIDOC/Eliminated.adoc").Returns(
                "[csx:\n" +
                "using RoboClerk;\n" +
                "TraceEntity te = SourceTraceEntity;\n" +
                "string CreateRows()\n" +
                "{\n" +
                "   System.Text.StringBuilder sb = new System.Text.StringBuilder();\n" +
                "   foreach( var item in Items)\n" +
                "   {\n" +
                "       EliminatedLinkedItem eli = (EliminatedLinkedItem)item;\n" +
                "       sb.Append($\"| {GetItemLinkString(item)} | {eli.ItemType} | {eli.ItemTitle} | {eli.EliminationReason} \\n\\n\");\n" +
                "   }\n" +
                "   return sb.ToString();\n" +
                "}]|====\n" +
                "| Item ID | Item Type | Item Title | Elimination Reason\n" +
                "\n" +
                "[csx:CreateRows()]|===="
            );
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "A01BBB01-1234-5678-9012-ABCDEFABCDEF",
            Purpose = "Test that Eliminated content creator is created",
            PostCondition = "No exception is thrown")]
        public void TestEliminatedContentCreator_Constructor()
        {
            // Act & Assert - just verifying constructor doesn't throw
            var contentCreator = new Eliminated(dataSources, traceAnalysis, config);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "A59A6384-FCC0-469A-B621-28910B78641B",
            Purpose = "Test that GetContent returns appropriate message when no eliminated items found",
            PostCondition = "A message indicating no eliminated items is returned")]
        public void TestEliminatedContentCreator_NoItems()
        {
            // Arrange
            SetupEliminatedItems();

            // Act
            string content = eliminatedContentCreator.GetContent(tag, documentConfig);

            // Assert
            ClassicAssert.IsTrue(content.Contains("Unable to find specified Eliminated Item"));
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "316D387C-256C-4264-AA57-15103F9823BA",
            Purpose = "Test that GetContent handles ALL type parameter",
            PostCondition = "Content is generated based on all eliminated item types")]
        public void TestEliminatedContentCreator_AllTypes()
        {
            AssertFilteredRows("ALL", AllRows);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "5FD746AD-1A9B-4ACD-A417-0917D3A6747B",
            Purpose = "Test that GetContent handles SYSTEM type parameter",
            PostCondition = "Content is generated based only on eliminated system requirements")]
        public void TestEliminatedContentCreator_SystemType()
        {
            AssertFilteredRows("SYSTEM", SystemRow);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "5491AEB0-02D9-475B-B524-9ECEE1668DD8",
            Purpose = "Test that GetContent handles SOFTWARE type parameter",
            PostCondition = "Content is generated based only on eliminated software requirements")]
        public void TestEliminatedContentCreator_SoftwareType()
        {
            AssertFilteredRows("SOFTWARE", SoftwareRow);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "BC75704C-5C37-48FB-9B45-5A10C6F1C16B",
            Purpose = "Test that GetContent handles DOCUMENTATION type parameter",
            PostCondition = "Content is generated based only on eliminated documentation requirements")]
        public void TestEliminatedContentCreator_DocumentationType()
        {
            AssertFilteredRows("DOCUMENTATION", DocumentationRow);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "992CED18-2258-4520-977E-5AAC6903A526",
            Purpose = "Test that GetContent handles TESTCASE type parameter",
            PostCondition = "Content is generated based only on eliminated software system tests")]
        public void TestEliminatedContentCreator_TestcaseType()
        {
            AssertFilteredRows("TESTCASE", TestCaseRow);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "91fac4a3-eefc-4de5-a75e-57a842337e78",
            Purpose = "Test that GetContent handles UNITTEST type parameter",
            PostCondition = "Content is generated based only on eliminated unit tests")]
        public void TestEliminatedContentCreator_UnitTestType()
        {
            AssertFilteredRows("UNITTEST", UnitTestRow);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "583e5aac-aa09-4f56-ad4a-8a977502dd0b",
            Purpose = "Test that GetContent handles TESTRESULT type parameter",
            PostCondition = "Content is generated based only on eliminated test results")]
        public void TestEliminatedContentCreator_TestResultType()
        {
            AssertFilteredRows("TESTRESULT", TestResultRow);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "733A2FE8-82C5-4C1B-9F20-4F17CC8CEB12",
            Purpose = "Test that GetContent handles RISK type parameter",
            PostCondition = "Content is generated based only on eliminated risks")]
        public void TestEliminatedContentCreator_RiskType()
        {
            AssertFilteredRows("RISK", RiskRow);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "DCEC2C4C-F20B-417E-B313-5EA98ED82BFD",
            Purpose = "Test that GetContent handles DOCCONTENT type parameter",
            PostCondition = "Content is generated based only on eliminated doc contents")]
        public void TestEliminatedContentCreator_DocContentType()
        {
            AssertFilteredRows("DOCCONTENT", DocContentRow);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "F66FC34B-363F-4BC2-842B-5273D123D7F8",
            Purpose = "Test that GetContent handles ANOMALY type parameter",
            PostCondition = "Content is generated based only on eliminated anomalies")]
        public void TestEliminatedContentCreator_AnomalyType()
        {
            AssertFilteredRows("ANOMALY", AnomalyRow);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "44920311-6EEA-4150-B267-7D97553AC24E",
            Purpose = "Test that GetContent handles SOUP type parameter",
            PostCondition = "Content is generated based only on eliminated SOUPs")]
        public void TestEliminatedContentCreator_SoupType()
        {
            AssertFilteredRows("SOUP", SoupRow);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "09532504-08BB-4347-86F1-A47C72472B95",
            Purpose = "Test that GetContent handles unknown type parameter",
            PostCondition = "Content is generated based on all eliminated items when type is unknown")]
        public void TestEliminatedContentCreator_UnknownType()
        {
            AssertFilteredRows("UNKNOWN", AllRows);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "437EF602-2FBF-48FE-ADCE-769AE674C995",
            Purpose = "Test that GetContent handles mixed elimination reasons for unit tests",
            PostCondition = "Unit tests with different elimination reasons are properly displayed")]
        public void TestEliminatedContentCreator_UnitTestMixedReasons()
        {
            // Arrange
            var unitTest1 = new UnitTestItem
            {
                ItemID = "UT-FILTERED",
                ItemTitle = "Filtered Unit Test",
                UnitTestPurpose = "Test purpose",
                UnitTestFileName = "TestFile.cs",
                UnitTestFunctionName = "TestMethod"
            };

            var unitTest2 = new UnitTestItem
            {
                ItemID = "UT-MISSING-LINK",
                ItemTitle = "Unit Test with Missing Link",
                UnitTestPurpose = "Another test purpose",
                UnitTestFileName = "AnotherTest.cs",
                UnitTestFunctionName = "AnotherMethod"
            };

            var eliminatedUT1 = new EliminatedUnitTestItem(
                unitTest1,
                "Filtered by test category",
                EliminationReason.FilteredOut
            );

            var eliminatedUT2 = new EliminatedUnitTestItem(
                unitTest2,
                "Parent requirement was eliminated",
                EliminationReason.LinkedItemMissing
            );

            SetupEliminatedItems(eliminatedUT1, eliminatedUT2);
            tag = new RoboClerkTextTag(0, 33, "@@SLMS:Eliminated(TYPE=UNITTEST)@@", true);

            // Act
            string content = eliminatedContentCreator.GetContent(tag, documentConfig);

            // Assert
            ClassicAssert.IsTrue(content.Contains("| UT-FILTERED | UnitTest | Filtered Unit Test | Filtered by test category"));
            ClassicAssert.IsTrue(content.Contains("| UT-MISSING-LINK | UnitTest | Unit Test with Missing Link | Parent requirement was eliminated"));
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "d6682fe8-bdc8-49ed-9605-6e004cdefe87",
            Purpose = "Test that GetContent handles mixed elimination reasons for test results",
            PostCondition = "Test results with different elimination reasons are properly displayed")]
        public void TestEliminatedContentCreator_TestResultMixedReasons()
        {
            // Arrange
            var testResult1 = new TestResult("TR-OUTDATED", TestType.UNIT, TestResultStatus.PASS, "Outdated Test", "All good", DateTime.Now);
            testResult1.ItemTitle = "Outdated Test Result";

            var testResult2 = new TestResult("TR-IGNORED", TestType.SYSTEM, TestResultStatus.FAIL, "Ignored Test", "Failed", DateTime.Now);
            testResult2.ItemTitle = "Ignored Test Result";

            var eliminatedTR1 = new EliminatedTestResult(
                testResult1,
                "Test result from previous version",
                EliminationReason.FilteredOut
            );

            var eliminatedTR2 = new EliminatedTestResult(
                testResult2,
                "Test case was eliminated",
                EliminationReason.IgnoredLinkTarget
            );

            SetupEliminatedItems(eliminatedTR1, eliminatedTR2);
            tag = new RoboClerkTextTag(0, 36, "@@SLMS:Eliminated(TYPE=TESTRESULT)@@", true);

            // Act
            string content = eliminatedContentCreator.GetContent(tag, documentConfig);

            // Assert
            ClassicAssert.IsTrue(content.Contains("| TestResult | Outdated Test Result | Test result from previous version"));
            ClassicAssert.IsTrue(content.Contains("| TestResult | Ignored Test Result | Test case was eliminated"));
        }

        private const string SystemRow = "| SYS-001 | SystemRequirement | Eliminated System Requirement | System requirement elimination reason";
        private const string SoftwareRow = "| SWR-001 | SoftwareRequirement | Eliminated Software Requirement | Software requirement elimination reason";
        private const string DocumentationRow = "| DOC-001 | DocumentationRequirement | Eliminated Documentation Requirement | Documentation requirement elimination reason";
        private const string TestCaseRow = "| TEST-001 | SoftwareSystemTest | Eliminated Test Case | Test case elimination reason";
        private const string UnitTestRow = "| UT-001 | UnitTest | Eliminated Unit Test | Unit test elimination reason";
        private const string TestResultRow = "| TR-001 | TestResult | Eliminated Test Result | Test result elimination reason";
        private const string RiskRow = "| RISK-001 | Risk | Eliminated Risk | Risk elimination reason";
        private const string DocContentRow = "| DCNT-001 | DocContent | Eliminated Doc Content | Doc content elimination reason";
        private const string AnomalyRow = "| ANOM-001 | Anomaly | Eliminated Anomaly | Anomaly elimination reason";
        private const string SoupRow = "| SOUP-001 | SOUP | Eliminated SOUP | SOUP elimination reason";

        private static readonly string[] AllRows =
        [
            SystemRow, SoftwareRow, DocumentationRow, TestCaseRow, UnitTestRow,
            TestResultRow, RiskRow, DocContentRow, AnomalyRow, SoupRow
        ];

        private void AssertFilteredRows(string type, params string[] expectedRows)
        {
            SetupEliminatedItems(CreateItemsOfEveryType());
            string text = $"@@SLMS:Eliminated(TYPE={type})@@";
            var filter = new RoboClerkTextTag(0, text.Length, text, true);

            string content = eliminatedContentCreator.GetContent(filter, documentConfig);

            // Compare all data rows, including multiplicity, without relying on their display order.
            var rows = content.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line != "|====")
                .Where(line => line != "| Item ID | Item Type | Item Title | Elimination Reason")
                .ToArray();
            Assert.That(rows, Is.EquivalentTo(expectedRows));
        }

        private static EliminatedLinkedItem[] CreateItemsOfEveryType()
        {
            return
            [
                new EliminatedRequirementItem(
                    new RequirementItem(RequirementType.SystemRequirement) { ItemID = "SYS-001", ItemTitle = "Eliminated System Requirement" },
                    "System requirement elimination reason", EliminationReason.FilteredOut),
                new EliminatedRequirementItem(
                    new RequirementItem(RequirementType.SoftwareRequirement) { ItemID = "SWR-001", ItemTitle = "Eliminated Software Requirement" },
                    "Software requirement elimination reason", EliminationReason.FilteredOut),
                new EliminatedRequirementItem(
                    new RequirementItem(RequirementType.DocumentationRequirement) { ItemID = "DOC-001", ItemTitle = "Eliminated Documentation Requirement" },
                    "Documentation requirement elimination reason", EliminationReason.FilteredOut),
                new EliminatedSoftwareSystemTestItem(
                    new SoftwareSystemTestItem { ItemID = "TEST-001", ItemTitle = "Eliminated Test Case" },
                    "Test case elimination reason", EliminationReason.FilteredOut),
                new EliminatedUnitTestItem(
                    new UnitTestItem { ItemID = "UT-001", ItemTitle = "Eliminated Unit Test" },
                    "Unit test elimination reason", EliminationReason.FilteredOut),
                new EliminatedTestResult(
                    new TestResult("UT-001", TestType.UNIT, TestResultStatus.PASS) { ItemID = "TR-001", ItemTitle = "Eliminated Test Result" },
                    "Test result elimination reason", EliminationReason.FilteredOut),
                new EliminatedRiskItem(
                    new RiskItem { ItemID = "RISK-001", ItemTitle = "Eliminated Risk" },
                    "Risk elimination reason", EliminationReason.FilteredOut),
                new EliminatedDocContentItem(
                    new DocContentItem { ItemID = "DCNT-001", ItemTitle = "Eliminated Doc Content" },
                    "Doc content elimination reason", EliminationReason.FilteredOut),
                new EliminatedAnomalyItem(
                    new AnomalyItem { ItemID = "ANOM-001", ItemTitle = "Eliminated Anomaly" },
                    "Anomaly elimination reason", EliminationReason.FilteredOut),
                new EliminatedSOUPItem(
                    new SOUPItem { ItemID = "SOUP-001", ItemTitle = "Eliminated SOUP" },
                    "SOUP elimination reason", EliminationReason.FilteredOut)
            ];
        }

        private void SetupEliminatedItems(params EliminatedLinkedItem[] items)
        {
            var requirements = items.OfType<EliminatedRequirementItem>();
            dataSources.GetAllEliminatedSystemRequirements().Returns(
                requirements.Where(item => item.RequirementType == RequirementType.SystemRequirement).ToList());
            dataSources.GetAllEliminatedSoftwareRequirements().Returns(
                requirements.Where(item => item.RequirementType == RequirementType.SoftwareRequirement).ToList());
            dataSources.GetAllEliminatedDocumentationRequirements().Returns(
                requirements.Where(item => item.RequirementType == RequirementType.DocumentationRequirement).ToList());
            dataSources.GetAllEliminatedSoftwareSystemTests().Returns(items.OfType<EliminatedSoftwareSystemTestItem>().ToList());
            dataSources.GetAllEliminatedUnitTests().Returns(items.OfType<EliminatedUnitTestItem>().ToList());
            dataSources.GetAllEliminatedTestResults().Returns(items.OfType<EliminatedTestResult>().ToList());
            dataSources.GetAllEliminatedRisks().Returns(items.OfType<EliminatedRiskItem>().ToList());
            dataSources.GetAllEliminatedDocContents().Returns(items.OfType<EliminatedDocContentItem>().ToList());
            dataSources.GetAllEliminatedAnomalies().Returns(items.OfType<EliminatedAnomalyItem>().ToList());
            dataSources.GetAllEliminatedSOUP().Returns(items.OfType<EliminatedSOUPItem>().ToList());
            dataSources.GetItems(eliminatedTE).Returns(items.Cast<LinkedItem>().ToList());
        }
    }
}