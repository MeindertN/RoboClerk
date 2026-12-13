using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.AISystem;
using RoboClerk.ContentCreators;
using RoboClerk.Core;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.FileProviders;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using static RoboClerk.Tests.Server.WordDocumentTestData;

namespace RoboClerk.Tests
{
    [TestFixture]
    internal class TestCliTagRendering
    {
        private readonly string input = TestingHelpers.ConvertFilePath(@"C:\templates");
        private readonly string output = TestingHelpers.ConvertFilePath(@"C:\output");
        private MockFileSystem files;
        private IContentCreatorFactory creators;

        [SetUp]
        public void Setup()
        {
            files = new MockFileSystem();
            creators = Substitute.For<IContentCreatorFactory>();
        }

        private RoboClerkTextCore CreateCore(string name, MockFileData template, IAISystemPlugin aiPlugin = null)
        {
            files.AddFile(files.Path.Combine(input, name), template);
            var config = Substitute.For<IConfiguration>();
            config.MediaDir.Returns(string.Empty);
            config.TemplateDir.Returns(input);
            config.OutputDir.Returns(output);
            config.Documents.Returns(new List<DocumentConfig> { new("report", "R1", "Report", "R", name) });
            return new RoboClerkTextCore(config, Substitute.For<IDataSources>(), Substitute.For<ITraceabilityAnalysis>(),
                new LocalFileSystemPlugin(files), Substitute.For<IPluginLoader>(), creators, aiPlugin);
        }

        private void SetConfigValue(string key, string value)
        {
            var creator = Substitute.For<IContentCreator>();
            creator.GetContent(Arg.Any<IRoboClerkTag>(), Arg.Any<DocumentConfig>()).Returns(value);
            creators.CreateContentCreator(DataSource.Config, key).Returns(creator);
        }

        [UnitTestAttribute(
            Identifier = "99fcd2ef-eaf5-4b5c-8f66-60c26526056e",
            Purpose = "Render nested configuration values in a text prompt and an HTML report during the same CLI run",
            PostCondition = "The plugin receives the expanded prompt and only the report is saved as a document")]
        [Test]
        public void GenerateDocs_PromptAndReport_RendersBothAndKeepsPromptPrivate()
        {
            var plugin = Substitute.For<IAISystemPlugin>();
            var prompt = new DocumentConfig("prompt", "P1", "Prompt", "P", "prompt.txt");
            plugin.GetAIPromptTemplates().Returns(new[] { prompt });
            files.AddFile(files.Path.Combine(input, "prompt.txt"), new MockFileData("Check @@Config:Release()@@"));
            var core = CreateCore("report.html", new MockFileData("<p>@@Config:Release()@@</p>"), plugin);
            SetConfigValue("Release", "Version @@Config:Version()@@");
            SetConfigValue("Version", "2.0");

            core.GenerateDocs();
            core.SaveDocumentsToDisk();

            plugin.Received(1).SetPrompts(Arg.Is<List<TextDocument>>(docs =>
                docs.Count == 1 && docs[0].ToText() == "Check Version 2.0"));
            Assert.That(files.File.Exists(files.Path.Combine(output, "prompt.txt")), Is.False);
            Assert.That(files.File.ReadAllText(files.Path.Combine(output, "report.html")), Is.EqualTo("<p>Version 2.0</p>"));
        }

        [UnitTestAttribute(
            Identifier = "8d95ba51-1012-4c5c-a098-f0bb3fe70bc7",
            Purpose = "Generate an AsciiDoc report containing nested configuration values with Windows line endings",
            PostCondition = "All generated values appear in order and reparsing normalizes line endings in the saved text")]
        [Test]
        public void GenerateDocs_NestedText_ReparsesGeneratedContent()
        {
            var core = CreateCore("report.adoc", new MockFileData("Before @@Config:Report()@@ after"));
            SetConfigValue("Report", "@@Config:Product()@@\r\n@@Config:Release()@@");
            SetConfigValue("Product", "RoboClerk");
            SetConfigValue("Release", "Version @@Config:Version()@@");
            SetConfigValue("Version", "2.0");

            core.GenerateDocs();
            core.SaveDocumentsToDisk();

            Assert.That(files.File.ReadAllText(files.Path.Combine(output, "report.adoc")),
                Is.EqualTo("Before RoboClerk\nVersion 2.0 after"));
        }

        private SdtBlock GenerateWordControl(string original)
        {
            var template = CreateValidDocx(CreateControl("Config:Report()", original));
            var core = CreateCore("report.docx", new MockFileData(template));
            core.GenerateDocs();
            core.SaveDocumentsToDisk();

            using var stream = new MemoryStream(files.File.ReadAllBytes(files.Path.Combine(output, "report.docx")));
            using var document = WordprocessingDocument.Open(stream, false);
            return (SdtBlock)document.MainDocumentPart.Document.Descendants<SdtBlock>().Single().CloneNode(true);
        }

        [UnitTestAttribute(
            Identifier = "cb5e2d6e-ca86-4312-9c81-f85e9a5b4e3d",
            Purpose = "Generate a Word report with nested text tags in a changed content control",
            PostCondition = "The saved control contains expanded text and retains its original tag and identifier")]
        [Test]
        public void GenerateDocs_ChangedWordControl_ExpandsNestedTagsAndRetainsMetadata()
        {
            SetConfigValue("Report", "Release @@Config:Version()@@");
            SetConfigValue("Version", "2.0");

            var control = GenerateWordControl("Draft");

            Assert.That(control.InnerText, Is.EqualTo("Release 2.0"));
            Assert.That(control.SdtProperties.GetFirstChild<Tag>().Val.Value, Is.EqualTo("Config:Report()"));
            Assert.That(control.SdtProperties.GetFirstChild<SdtId>().Val.Value, Is.EqualTo(12345));
        }

        [UnitTestAttribute(
            Identifier = "30bd1ebb-6576-4f52-b379-a9b2e4a62a30",
            Purpose = "Generate a Word report when the outer creator returns the control's original nested expression",
            PostCondition = "The CLI preserves the expression and skips the nested creator")]
        [Test]
        public void GenerateDocs_UnchangedWordControl_SkipsNestedExpansion()
        {
            const string expression = "@@Config:Version()@@";
            SetConfigValue("Report", expression);

            var control = GenerateWordControl(expression);

            Assert.That(control.InnerText, Is.EqualTo(expression));
            creators.DidNotReceive().CreateContentCreator(DataSource.Config, "Version");
        }

        [UnitTestAttribute(
            Identifier = "08e6167d-6e1c-4fa0-b137-8a2ee0de12c3",
            Purpose = "Render a nested trace whose creator rejects the trace relationship",
            PostCondition = "Document generation stops and propagates the original trace failure")]
        [Test]
        public void GenerateDocs_NestedTraceFails_PropagatesError()
        {
            var core = CreateCore("report.adoc", new MockFileData("@@Config:Report()@@"));
            SetConfigValue("Report", "@@Trace:SWR(id=42)@@");
            var failure = new InvalidOperationException("Invalid trace");
            var trace = Substitute.For<IContentCreator>();
            trace.GetContent(Arg.Any<IRoboClerkTag>(), Arg.Any<DocumentConfig>()).Returns(_ => throw failure);
            creators.CreateContentCreator(DataSource.Trace, null).Returns(trace);

            Assert.That(Assert.Throws<InvalidOperationException>(() => core.GenerateDocs()), Is.SameAs(failure));
        }
    }
}
