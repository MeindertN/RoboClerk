using NSubstitute;
using NUnit.Framework;
using RoboClerk.Core.Configuration;
using RoboClerk.ContentCreators;
using RoboClerk.Core;
using RoboClerk.Core.ASCIIDOCSupport;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.RegularExpressions;

namespace RoboClerk.Tests
{
    [TestFixture]
    [Description("These tests test the RoboClerk Software System Test content creator")]
    internal class TestSoftwareSystemTestContentCreator
    {
        private IConfiguration config = null;
        private IDataSources dataSources = null;
        private ITraceabilityAnalysis traceAnalysis = null;
        private IFileSystem fs = null;
        private DocumentConfig documentConfig = null;
        private List<LinkedItem> testcaseItems = new List<LinkedItem>();
        private List<TestResult> results = new List<TestResult>();

        [SetUp]
        public void TestSetup()
        {
            config = Substitute.For<IConfiguration>();
            config.OutputFormat.Returns("ASCIIDOC");
            dataSources = Substitute.For<IDataSources>();
            traceAnalysis = Substitute.For<ITraceabilityAnalysis>();
            var te = new TraceEntity("TestCase", "Test Case", "TC", TraceEntityType.Truth);
            var teDoc = new TraceEntity("docID", "docTitle", "docAbbr", TraceEntityType.Document);
            traceAnalysis.GetTraceEntityForID("TestCase").Returns(te);
            traceAnalysis.GetTraceEntityForID("docID").Returns(teDoc);
            traceAnalysis.GetTraceEntityForAnyProperty("TC").Returns(te);
            traceAnalysis.GetTraceEntityForTitle("docTitle").Returns(teDoc);
            
            fs = Substitute.For<IFileSystem>();
            documentConfig = new DocumentConfig("SystemLevelTestPlan", "docID", "docTitle", "docAbbr", @"c:\in\template.adoc");

            results.Clear();
            results.Add(new TestResult("tcid1", TestType.SYSTEM, TestResultStatus.PASS, "the first test", "all good", DateTime.Now));
            results.Add(new TestResult("unit1", TestType.UNIT, TestResultStatus.FAIL, "the first unit test", "all bad", DateTime.Now));
            
            testcaseItems.Clear();
            var testcaseItem = new SoftwareSystemTestItem();
            testcaseItem.ItemID = "tcid1";
            testcaseItem.ItemRevision = "tcrev1";
            testcaseItem.ItemLastUpdated = new DateTime(1999,10,10);
            testcaseItem.ItemTargetVersion = "1";
            testcaseItem.AddLinkedItem(new ItemLink("target1", ItemLinkType.Tests));
            testcaseItem.TestCaseState = "state1";
            testcaseItem.TestCaseToUnitTest = false;
            testcaseItem.ItemTitle = "title1";
            testcaseItem.TestCaseAutomated = false;
            testcaseItem.TestCaseAutomated = true;
            testcaseItem.TestCaseDescription = "description1";
            testcaseItem.AddTestCaseStep(new TestStep("1", "input11", "expected result11" ));
            testcaseItem.AddTestCaseStep(new TestStep("2", "input12", "expected result12" ));
            testcaseItems.Add(testcaseItem);
            testcaseItem = new SoftwareSystemTestItem();
            testcaseItem.ItemID = "tcid2";
            testcaseItem.ItemRevision = "tcrev2";
            testcaseItem.ItemLastUpdated = new DateTime(1999, 12, 12);
            testcaseItem.ItemTargetVersion = "2";
            testcaseItem.AddLinkedItem(new ItemLink("target2", ItemLinkType.Tests));
            testcaseItem.TestCaseState = "state2";
            testcaseItem.TestCaseToUnitTest = false;
            testcaseItem.ItemTitle = "title2";
            testcaseItem.TestCaseAutomated = false;
            testcaseItem.TestCaseAutomated = false;
            testcaseItem.TestCaseDescription = "description2";
            testcaseItem.AddTestCaseStep(new TestStep("1", "input21", "expected result21" ));
            testcaseItem.AddTestCaseStep(new TestStep("2", "input22", "expected result22" ));
            testcaseItem.Link = new Uri("http://localhost/");
            testcaseItems.Add(testcaseItem);

            dataSources.GetAllTestResults().Returns(results);
            dataSources.GetItems(te).Returns(testcaseItems);
            dataSources.GetTemplateFile("./ItemTemplates/ASCIIDOC/SoftwareSystemTest_automated.adoc").Returns(File.ReadAllText("../../../../RoboClerk.Core/ItemTemplates/ASCIIDOC/SoftwareSystemTest_automated.adoc"));
            dataSources.GetTemplateFile("./ItemTemplates/ASCIIDOC/SoftwareSystemTest_manual.adoc").Returns(File.ReadAllText("../../../../RoboClerk.Core/ItemTemplates/ASCIIDOC/SoftwareSystemTest_manual.adoc"));
            dataSources.GetTemplateFile("./ItemTemplates/ASCIIDOC/SoftwareSystemTest_brief.adoc").Returns(File.ReadAllText("../../../../RoboClerk.Core/ItemTemplates/ASCIIDOC/SoftwareSystemTest_brief.adoc"));
            dataSources.GetItem("target1").Returns(testcaseItem);
            dataSources.GetItem("target2").Returns(testcaseItem);

            // Clear any template cache before running this test
            ItemTemplateFactory.ClearCache();
        }

        [UnitTestAttribute(
        Identifier = "0f3aefbc-b332-4e2a-a8ba-d534599295a6",
        Purpose = "Software System Test content creator is provided with a tag that has BRIEF parameter set to TRUE",
        PostCondition = "Brief template is used and appropriate result string is produced")]
        [Test]
        public void SoftwareSystemRenderTestBrief()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            var tag = new RoboClerkTextTag(0, 23, "@@SLMS:TC(BRIEF=TRUE)@@", true);
            string content = sst.GetContent(tag, documentConfig);
            
            // The brief template should produce a table with test case information
            // We verify that the brief template was called by checking that the content
            // contains expected brief format elements
            Assert.That(content, Does.Contain("|===="), "Brief template should generate a table");
            Assert.That(content, Does.Not.Contain("| *Step* | *Action* | *Expected Result*"), "Brief template should not contain detailed step information");
            
            // Verify that the brief template file was requested
            dataSources.Received(1).GetTemplateFile("./ItemTemplates/ASCIIDOC/SoftwareSystemTest_brief.adoc");
        }

        [UnitTestAttribute(
        Identifier = "d10b4150-0222-4e2d-9107-0a5018ea24a3",
        Purpose = "Software System Test content creator is provided with a tag that has BRIEF parameter set to FALSE",
        PostCondition = "Detailed templates are used instead of brief template")]
        [Test]
        public void SoftwareSystemRenderTestBriefFalse()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            var tag = new RoboClerkTextTag(0, 24, "@@SLMS:TC(BRIEF=FALSE)@@", true);
            string content = sst.GetContent(tag, documentConfig);
            
            // When BRIEF is false or not set to TRUE, should use detailed templates
            Assert.That(content, Does.Contain("| *Step* | *Action* | *Expected Result*"), "Should contain detailed step information when not using brief format");
            
            // Verify that the brief template file was NOT requested
            dataSources.DidNotReceive().GetTemplateFile("./ItemTemplates/ASCIIDOC/SoftwareSystemTest_brief.adoc");
            
            // Verify that the detailed templates were requested
            dataSources.Received().GetTemplateFile("./ItemTemplates/ASCIIDOC/SoftwareSystemTest_automated.adoc");
            dataSources.Received().GetTemplateFile("./ItemTemplates/ASCIIDOC/SoftwareSystemTest_manual.adoc");
        }

        [UnitTestAttribute(
        Identifier = "4A8B13AE-3A62-4722-A89B-E5AD93B85E26",
        Purpose = "Software System Test content creator is created",
        PostCondition = "No exception is thrown")]
        [Test]
        public void CreateSoftwareSystemTestCC()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
        }

        [UnitTestAttribute(
        Identifier = "428AB262-E85B-419C-A5C9-D7F9860F5F29",
        Purpose = "Software System Test content creator is provided with a tag that calls in all test cases",
        PostCondition = "Appropriate result string is produced and trace is set")]
        [Test]
        public void SoftwareSystemRenderTest1()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            var tag = new RoboClerkTextTag(0, 13, "@@SLMS:TC()@@", true);
            string content = sst.GetContent(tag, documentConfig);
            string expectedContent = "\n|====\n| *Test Case ID:* | tcid1\n\n| *Test Case Revision:* | tcrev1\n\n| *Parent ID:* | http://localhost/[tcid2]: \"title2\"\n\n| *Title:* | title1\n|====\n\n@@Post:REMOVEPARAGRAPH()@@\n\n|====\n\n| *Step* | *Action* | *Expected Result* \n\n| 1 | input11 | expected result11 \n\n| 2 | input12 | expected result12 \n\n|====\n\n|====\n| *Test Case ID:* | http://localhost/[tcid2]\n\n| *Test Case Revision:* | tcrev2\n\n| *Parent ID:* | http://localhost/[tcid2]: \"title2\"\n\n| *Title:* | title2\n|====\n\n@@Post:REMOVEPARAGRAPH()@@\n\n|====\n| *Step* | *Action* | *Expected Result* | *Actual Result* | *Test Status*\n\n| 1 | input21 | expected result21  |  | Pass / Fail\n\n| 2 | input22 | expected result22  |  | Pass / Fail\n\n|====\n\n@@Post:REMOVEPARAGRAPH()@@\n\n|====\n| Initial: | Date: | Asset ID: \n|====";

            Assert.That(Regex.Replace(content, @"\r\n", "\n"), Is.EqualTo(expectedContent)); //ensure that we're always comparing the correct string, regardless of newline character for a platform
            Assert.DoesNotThrow(() => traceAnalysis.Received().AddTrace(Arg.Any<TraceEntity>(), "tcid1", Arg.Any<TraceEntity>(), "tcid1"));
            Assert.DoesNotThrow(() => traceAnalysis.Received().AddTrace(Arg.Any<TraceEntity>(), "tcid2", Arg.Any<TraceEntity>(), "tcid2"));
        }

        [UnitTestAttribute(
        Identifier = "96F4F08D-6E45-48CB-A98D-0EBD03B35055",
        Purpose = "Software System Test content creator is provided with a tag that calls in a test case with a test step without expected result",
        PostCondition = "Appropriate result string is produced and trace is set")]
        [Test]
        public void SoftwareSystemRenderTest2()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            var tag = new RoboClerkTextTag(0, 25, "@@SLMS:TC(itemid=tcid2)@@", true);
            ((SoftwareSystemTestItem)testcaseItems[1]).ClearTestCaseSteps();
            ((SoftwareSystemTestItem)testcaseItems[1]).AddTestCaseStep(new TestStep("1", "input21", "expected result21" ));
            ((SoftwareSystemTestItem)testcaseItems[1]).AddTestCaseStep(new TestStep("2", "input22", "" ));
            string content = sst.GetContent(tag, documentConfig);
            string expectedContent = "\n|====\n| *Test Case ID:* | http://localhost/[tcid2]\n\n| *Test Case Revision:* | tcrev2\n\n| *Parent ID:* | http://localhost/[tcid2]: \"title2\"\n\n| *Title:* | title2\n|====\n\n@@Post:REMOVEPARAGRAPH()@@\n\n|====\n| *Step* | *Action* | *Expected Result* | *Actual Result* | *Test Status*\n\n| 1 | input21 | expected result21  |  | Pass / Fail\n\n| 2 | input22 |  |  | \n\n|====\n\n@@Post:REMOVEPARAGRAPH()@@\n\n|====\n| Initial: | Date: | Asset ID: \n|====";

            Assert.That(Regex.Replace(content, @"\r\n", "\n"), Is.EqualTo(expectedContent)); //ensure that we're always comparing the correct string, regardless of newline character for a platform
            Assert.DoesNotThrow(() => traceAnalysis.Received().AddTrace(Arg.Any<TraceEntity>(), "tcid2", Arg.Any<TraceEntity>(), "tcid2"));
        }

        [UnitTestAttribute(
        Identifier = "35C1AE15-8A2D-4BF8-8068-19C48742CC54",
        Purpose = "Software System Test content creator is provided with a tag that calls in a test case that does not exist.",
        PostCondition = "Appropriate response is produced")]
        [Test]
        public void SoftwareSystemRenderTest4()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            var tag = new RoboClerkTextTag(0, 25, "@@SLMS:TC(itemid=tcid5)@@", true);
            string content = sst.GetContent(tag, documentConfig);
            string expectedContent = "Unable to find specified Test Case(s). Check if Test Cases are provided or if a valid Test Case identifier is specified.";

            Assert.That(Regex.Replace(content, @"\r\n", "\n"), Is.EqualTo(expectedContent));
        }

        [UnitTestAttribute(
        Identifier = "AA8E3271-8778-4504-8753-04EB6B51EC3C",
        Purpose = "Software System Test content creator is provided with a tag that does a comparison between known results and test cases.",
        PostCondition = "Appropriate response is produced")]
        [Test]
        public void SoftwareSystemRenderTest5()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            var tag = new RoboClerkTextTag(0, 28, "@@SLMS:TC(CheckResults=true)@@", true);

            results.Add(new TestResult("tcid3", TestType.SYSTEM, TestResultStatus.PASS, "the second test", "all good", DateTime.Now));
            SoftwareSystemTestItem testcaseItem = new SoftwareSystemTestItem();
            testcaseItem.ItemID = "tcid3";
            testcaseItem.ItemRevision = "tcrev3";
            testcaseItem.ItemLastUpdated = new DateTime(1993, 10, 13);
            testcaseItem.ItemTargetVersion = "3";
            testcaseItem.AddLinkedItem(new ItemLink("target3", ItemLinkType.Parent));
            testcaseItem.TestCaseState = "state3";
            testcaseItem.TestCaseToUnitTest = false;
            testcaseItem.ItemTitle = "title3";
            testcaseItem.TestCaseAutomated = true;
            testcaseItem.TestCaseDescription = "description3";
            testcaseItem.AddTestCaseStep(new TestStep("1", "input31", "expected result31"));
            testcaseItem.AddTestCaseStep(new TestStep("2", "input32", "expected result32"));
            testcaseItem.Link = new Uri("http://localhost/");
            testcaseItems.Add(testcaseItem);

            string content = sst.GetContent(tag, documentConfig);
            string expectedContent = "All automated tests from the test plan were successfully executed and passed.\n";

            Assert.That(Regex.Replace(content, @"\r\n", "\n"), Is.EqualTo(expectedContent));
        }

        [UnitTestAttribute(
        Identifier = "67555D6B-72D0-45E6-8B15-A13056BCD380",
        Purpose = "Software System Test content creator is provided with a tag that does a comparison between known results and test cases. There is a result for a missing test case.",
        PostCondition = "Appropriate response is produced")]
        [Test]
        public void SoftwareSystemRenderTest6()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            var tag = new RoboClerkTextTag(0, 28, "@@SLMS:TC(CheckResults=true)@@", true);

            results.Add(new TestResult("tcid3", TestType.SYSTEM, TestResultStatus.PASS, "the second test", "all good", DateTime.Now));

            string content = sst.GetContent(tag, documentConfig);
            string expectedContent = "RoboClerk detected problems with the automated testing:\n\n* Result for test with ID \"tcid3\" found, but test plan does not contain such an automated test.\n\n";

            Assert.That(Regex.Replace(content, @"\r\n", "\n"), Is.EqualTo(expectedContent));
        }

        [UnitTestAttribute(
        Identifier = "4C3B948D-CD26-470C-9A80-4282ECACC6DA",
        Purpose = "Software System Test content creator is provided with a tag that does a comparison between known results and test cases. There is a test case with a missing result.",
        PostCondition = "Appropriate response is produced")]
        [Test]
        public void SoftwareSystemRenderTest7()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            var tag = new RoboClerkTextTag(0, 28, "@@SLMS:TC(CheckResults=true)@@", true);

            SoftwareSystemTestItem testcaseItem = new SoftwareSystemTestItem();
            testcaseItem.ItemID = "tcid3";
            testcaseItem.ItemRevision = "tcrev3";
            testcaseItem.ItemLastUpdated = new DateTime(1993, 10, 13);
            testcaseItem.ItemTargetVersion = "3";
            testcaseItem.AddLinkedItem(new ItemLink("target3", ItemLinkType.Parent));
            testcaseItem.TestCaseState = "state3";
            testcaseItem.TestCaseToUnitTest = false;
            testcaseItem.ItemTitle = "title3";
            testcaseItem.TestCaseAutomated = true;
            testcaseItem.TestCaseDescription = "description3";
            testcaseItem.AddTestCaseStep(new TestStep("1", "input31", "expected result31"));
            testcaseItem.AddTestCaseStep(new TestStep("2", "input32", "expected result32"));
            testcaseItem.Link = new Uri("http://localhost/");
            testcaseItems.Add(testcaseItem);

            string content = sst.GetContent(tag, documentConfig);
            string expectedContent = "RoboClerk detected problems with the automated testing:\n\n* Result for test with ID \"tcid3\" not found in results.\n\n";

            Assert.That(Regex.Replace(content, @"\r\n", "\n"), Is.EqualTo(expectedContent));
        }

        [UnitTestAttribute(
        Identifier = "3DE923FB-0C8A-4F5D-95EC-053037E9D792",
        Purpose = "Software System Test content creator is provided with a tag that does a comparison between known results and test cases. There is a test case with a missing result and a failed test case.",
        PostCondition = "Appropriate response is produced")]
        [Test]
        public void SoftwareSystemRenderTest8()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            var tag = new RoboClerkTextTag(0, 28, "@@SLMS:TC(CheckResults=true)@@", true);

            // Replace the first result with a failed test result instead of trying to modify the read-only property
            results[0] = new TestResult("tcid1", TestType.SYSTEM, TestResultStatus.FAIL, "the first test", "all bad", DateTime.Now);
            SoftwareSystemTestItem testcaseItem = new SoftwareSystemTestItem();
            testcaseItem.ItemID = "tcid3";
            testcaseItem.ItemRevision = "tcrev3";
            testcaseItem.ItemLastUpdated = new DateTime(1993, 10, 13);
            testcaseItem.ItemTargetVersion = "3";
            testcaseItem.AddLinkedItem(new ItemLink("target3", ItemLinkType.Parent));
            testcaseItem.TestCaseState = "state3";
            testcaseItem.TestCaseToUnitTest = false;
            testcaseItem.ItemTitle = "title3";
            testcaseItem.TestCaseAutomated = true;
            testcaseItem.TestCaseDescription = "description3";
            testcaseItem.AddTestCaseStep(new TestStep("1", "input31", "expected result31"));
            testcaseItem.AddTestCaseStep(new TestStep("2", "input32", "expected result32"));
            testcaseItem.Link = new Uri("http://localhost/");
            testcaseItems.Add(testcaseItem);

            string content = sst.GetContent(tag, documentConfig);
            string expectedContent = "RoboClerk detected problems with the automated testing:\n\n* Test with ID \"tcid1\" has failed.\n* Result for test with ID \"tcid3\" not found in results.\n\n";

            Assert.That(Regex.Replace(content, @"\r\n", "\n"), Is.EqualTo(expectedContent));
        }

        [UnitTestAttribute(
        Identifier = "d131f096-d338-482f-8597-7edbe7fbda3c",
        Purpose = "Software System Test content creator throws InvalidOperationException when manual test case has TestCaseToUnitTest set to true",
        PostCondition = "InvalidOperationException is thrown with appropriate error message")]
        [Test]
        public void SoftwareSystemRenderTestManualTestWithUnitTestKick()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            var tag = new RoboClerkTextTag(0, 25, "@@SLMS:TC(itemid=tcid3)@@", true);
            
            // Create a manual test case (TestCaseAutomated = false) with TestCaseToUnitTest = true
            SoftwareSystemTestItem manualTestCaseItem = new SoftwareSystemTestItem();
            manualTestCaseItem.ItemID = "tcid3";
            manualTestCaseItem.ItemRevision = "tcrev3";
            manualTestCaseItem.ItemLastUpdated = new DateTime(1993, 10, 13);
            manualTestCaseItem.ItemTargetVersion = "3";
            manualTestCaseItem.AddLinkedItem(new ItemLink("target3", ItemLinkType.Parent));
            manualTestCaseItem.TestCaseState = "state3";
            manualTestCaseItem.TestCaseToUnitTest = true;  // This should cause the error
            manualTestCaseItem.ItemTitle = "title3";
            manualTestCaseItem.TestCaseAutomated = false;  // Manual test case
            manualTestCaseItem.TestCaseDescription = "description3";
            manualTestCaseItem.AddTestCaseStep(new TestStep("1", "input31", "expected result31"));
            manualTestCaseItem.Link = new Uri("http://localhost/");
            testcaseItems.Add(manualTestCaseItem);

            // The operation should throw an InvalidOperationException
            var ex = Assert.Throws<InvalidOperationException>(() => sst.GetContent(tag, documentConfig));
            
            // Verify the exception message contains the expected information
            Assert.That(ex.Message, Does.Contain("Cannot kick manual test case tcid3 to unit test"));
            Assert.That(ex.Message, Does.Contain("Change test type to automated"));
        }

        [UnitTestAttribute(
        Identifier = "0e165bed-f978-479b-9277-05a9dc95590a",
        Purpose = "GetMetadata returns correct metadata",
        PostCondition = "Metadata contains expected tags and parameters")]
        [Test]
        public void SoftwareSystemTestMetadata()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            var metadata = sst.GetMetadata();
            Assert.That(metadata.Name, Is.EqualTo("Software System Test"));
            Assert.That(metadata.Tags, Has.Count.EqualTo(2));
            
            var detailTag = metadata.Tags.FirstOrDefault(t => t.TagID == "SoftwareSystemTest Detail");
            Assert.That(detailTag, Is.Not.Null);
            Assert.That(detailTag.Parameters.Any(p => p.Name == "TestCaseState"), Is.True);
            Assert.That(detailTag.Parameters.Any(p => p.Name == "TestCaseAutomated"), Is.True);

            var summaryTag = metadata.Tags.FirstOrDefault(t => t.TagID == "SoftwareSystemTest Summary");
            Assert.That(summaryTag, Is.Not.Null);
            Assert.That(summaryTag.Parameters.Any(p => p.Name == "checkResults"), Is.True);
        }

        [UnitTestAttribute(
        Identifier = "e0b54f30-f849-4b8f-baab-782eba3f3acc",
        Purpose = "Check a system test linked to UT1 when an unrelated unit test has the opposite result",
        PostCondition = "Only the result of UT1 determines whether the summary reports a failure or a pass")]
        [Test]
        public void SoftwareSystemRenderTestUnitTestLink()
        {
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            const string text = "@@SLMS:TC(CheckResults=true)@@";
            var tag = new RoboClerkTextTag(0, text.Length, text, true);
            var item = new SoftwareSystemTestItem { ItemID = "TC1", TestCaseAutomated = true, TestCaseToUnitTest = true };
            item.AddLinkedItem(new ItemLink("UT1", ItemLinkType.UnitTest));
            testcaseItems.Clear();
            testcaseItems.Add(item);

            results.Clear();
            results.Add(new TestResult("UT2", TestType.UNIT, TestResultStatus.PASS));
            results.Add(new TestResult("UT1", TestType.UNIT, TestResultStatus.FAIL));

            var failure = sst.GetContent(tag, documentConfig);
            Assert.That(failure.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                Is.EqualTo(new[] { "RoboClerk detected problems with the automated testing:", "* Test with ID \"UT1\" has failed." }));

            results.Clear();
            results.Add(new TestResult("UT1", TestType.UNIT, TestResultStatus.PASS));
            results.Add(new TestResult("UT2", TestType.UNIT, TestResultStatus.FAIL));

            var success = sst.GetContent(tag, documentConfig);
            Assert.That(success.Trim(), Is.EqualTo("All automated tests from the test plan were successfully executed and passed."));
        }

        [UnitTestAttribute(
        Identifier = "04c6309b-d675-4cbd-8fce-b18089aa3192",
        Purpose = "Software System Test content creator is provided with a tag that does a comparison between known results and test cases, producing HTML output.",
        PostCondition = "Appropriate HTML response is produced")]
        [Test]
        public void SoftwareSystemRenderTestCheckResultsHTML()
        {
            // Update config to return HTML
            config.OutputFormat.Returns("HTML");
            var sst = new SoftwareSystemTest(dataSources, traceAnalysis, config);
            var tag = new RoboClerkTextTag(0, 28, "@@SLMS:TC(CheckResults=true)@@", true);

            // Case 1: Success
            // Ensure we have a matching passing result
            results.Clear();
            testcaseItems.Clear();

            var item = new SoftwareSystemTestItem { ItemID = "TC1", TestCaseAutomated = true };
            testcaseItems.Add(item);
            results.Add(new TestResult("TC1", TestType.SYSTEM, TestResultStatus.PASS));

            // dataSources.GetItems(te) already returns testcaseItems list reference from Setup, 
            // but let's make sure getAllTestResults returns our results list
            dataSources.GetAllTestResults().Returns(results);

            string content = sst.GetContent(tag, documentConfig);

            // HTML Success check
            Assert.That(content, Does.Contain("<div>"));
            Assert.That(content, Does.Contain("<p>All automated tests from the test plan were successfully executed and passed.</p>"));
            Assert.That(content, Does.Contain("</div>"));

            // Case 2: Failure
            // Add a failure
            results[0] = new TestResult("TC1", TestType.SYSTEM, TestResultStatus.FAIL, "failed", "bad", DateTime.Now);

            content = sst.GetContent(tag, documentConfig);

            // HTML Failure check
            Assert.That(content, Does.Contain("<div>"));
            Assert.That(content, Does.Contain("<h3>RoboClerk detected problems with the automated testing:</h3>"));
            Assert.That(content, Does.Contain("<ul>"));
            Assert.That(content, Does.Contain("<li>Test with ID \"TC1\" has failed.</li>"));
            Assert.That(content, Does.Contain("</ul>"));
            Assert.That(content, Does.Contain("</div>"));
        }
    }
}
