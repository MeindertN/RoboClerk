using NSubstitute;
using NUnit.Framework;
using RoboClerk.AISystem;
using RoboClerk.Core.Configuration;
using RoboClerk.ContentCreators;
using RoboClerk.Core;
using System;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text.Json;

namespace RoboClerk.Tests
{
    [TestFixture]
    [Description("These tests test the AI Content Creator")]
    internal class TestAIContentCreator
    {
        private IConfiguration config = null;
        private IDataSources dataSources = null;
        private ITraceabilityAnalysis traceAnalysis = null;
        private MockFileSystem fs = null;
        private IAISystemPlugin aiSystemPlugin = null;

        [SetUp]
        public void TestSetup()
        {
            config = Substitute.For<IConfiguration>();
            dataSources = Substitute.For<IDataSources>();
            traceAnalysis = Substitute.For<ITraceabilityAnalysis>();
            fs = new MockFileSystem();
            config.OutputDir.Returns(TestingHelpers.ConvertFilePath(@"c:\out"));
            fs.Directory.CreateDirectory(config.OutputDir);
            aiSystemPlugin = Substitute.For<IAISystemPlugin>();
        }


        [UnitTestAttribute(
        Identifier = "44CC375C-2B1B-4600-BF22-C102FEE59BD1",
        Purpose = "AI content creator is created",
        PostCondition = "No exception is thrown")]
        [Test]
        public void TestAIContentCreator1()
        {
            var test = new AIContentCreator(dataSources,traceAnalysis,config,aiSystemPlugin,fs);
        }

        [UnitTestAttribute(
        Identifier = "F6BFD1BC-21E8-4F27-8043-66B25D02F1CB",
        Purpose = "AI content creator is created with a null AI plugin",
        PostCondition = "Appropriate exception is thrown")]
        [Test]
        public void TestAIContentCreator2()
        {
            var ex = Assert.Throws<ArgumentNullException>(() => new AIContentCreator(dataSources, traceAnalysis, config, null, fs));
            Assert.That(ex.Message.Contains("AI System Plugin is null while AI system feedback was requested."));
        }

        [UnitTestAttribute(
        Identifier = "9A3B3520-3197-423B-BCCD-08159C2DB65E",
        Purpose = "Request AI feedback without an entity or item identifier",
        PostCondition = "The missing parameters are reported before feedback is requested or a comment is written")]
        [Test]
        public void TestAIContentCreator3()
        {
            var obj = new AIContentCreator(dataSources, traceAnalysis, config, aiSystemPlugin, fs);
            var tag = RoboClerkTextParser.ExtractRoboClerkTags("@@AI:AIFeedback()@@").Single();
            var doc = new DocumentConfig("roboclerkID", "documentID", "documentTitle", "documentAbbreviation", "documentTemplate");

            var ex = Assert.Throws<Exception>(() => obj.GetContent(tag, doc));

            Assert.That(ex.Message, Does.Contain("One or both of the required AI parameters are not present in the AI tag."));
            aiSystemPlugin.DidNotReceive().GetFeedback(Arg.Any<TraceEntity>(), Arg.Any<Item>());
            Assert.That(fs.AllFiles, Is.Empty);
        }

        [UnitTestAttribute(
        Identifier = "3D4FE8DE-8327-4D6D-BD28-EBB7D0396536",
        Purpose = "Request feedback for a specific software requirement using an AI feedback tag",
        PostCondition = "The original document text is preserved and the JSON comment pairs the requirement ID with its feedback")]
        [Test]
        public void TestAIContentCreator4()
        {
            const string feedback = "Clarify the expected response time.";
            var entity = new TraceEntity("SoftwareRequirement", "Software Requirement", "SWR", TraceEntityType.Truth);
            var item = new RequirementItem(RequirementType.SoftwareRequirement) { ItemID = "SWR-101" };
            traceAnalysis.GetTraceEntityForID("SoftwareRequirement").Returns(entity);
            dataSources.GetItem("SWR-101").Returns(item);
            aiSystemPlugin.GetFeedback(entity, item).Returns(feedback);

            var obj = new AIContentCreator(dataSources, traceAnalysis, config, aiSystemPlugin, fs);
            const string text = "@@@AI:AIFeedback(entity=SoftwareRequirement,itemID=SWR-101)\nReview this requirement.\n@@@";
            var tag = RoboClerkTextParser.ExtractRoboClerkTags(text).Single();
            var doc = new DocumentConfig("roboclerkID", "documentID", "documentTitle", "documentAbbreviation", "requirements.adoc");

            var result = obj.GetContent(tag, doc);

            Assert.That(result, Is.EqualTo("Review this requirement.\n"));
            aiSystemPlugin.Received(1).GetFeedback(entity, item);
            var path = fs.Path.Combine(config.OutputDir, "requirements_AIComments.json");
            using var comment = JsonDocument.Parse(fs.File.ReadAllText(path));
            Assert.That(comment.RootElement.GetProperty("ID").GetString(), Is.EqualTo("SWR-101"));
            Assert.That(comment.RootElement.GetProperty("CommentContent").GetString(), Is.EqualTo(feedback));
        }

    }
}
