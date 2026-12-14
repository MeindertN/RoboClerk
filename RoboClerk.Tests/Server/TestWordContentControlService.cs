using NSubstitute;
using NUnit.Framework;
using RoboClerk.ContentCreators;
using RoboClerk.Core;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.DocxSupport;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Documents;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using static RoboClerk.Tests.Server.WordDocumentTestData;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    public class TestWordContentControlService
    {
        private const string Directory = "sp://project/templates";
        private const string Path = Directory + "/overview.docx";
        private const string Image = "<img src=\"data:image/png;base64,AA==\" />";
        private IFileProviderPlugin files;
        private IContentCreatorFactory creators;
        private DocumentContentControlManager controls;
        private DocumentProcessingService documents;
        private WordContentControlService word;

        [SetUp]
        public void Setup()
        {
            var config = Substitute.For<IConfiguration>();
            config.TemplateDir.Returns(Directory);
            config.Documents.Returns(new List<DocumentConfig> { new("Doc1", "D1", "Overview", "OV", "overview.docx") });
            files = Substitute.For<IFileProviderPlugin>();
            files.Combine(Directory, "overview.docx").Returns(Path);
            files.GetDirectoryName(Path).Returns(Directory);
            files.GetFileName(Path).Returns("overview.docx");
            files.GetFileName("overview.docx").Returns("overview.docx");

            creators = Substitute.For<IContentCreatorFactory>();
            var web = Substitute.For<IContentCreator>();
            web.GetContent(Arg.Any<IRoboClerkTag>(), Arg.Any<DocumentConfig>()).Returns(Image);
            creators.CreateContentCreator(DataSource.Web, Arg.Any<string>()).Returns(web);
            var renderer = new Lazy<TagRenderingService>(() => new TagRenderingService(creators));
            var templates = new TemplateService(config, files);
            controls = new DocumentContentControlManager();
            documents = new DocumentProcessingService(config, templates, controls, renderer.Value.RenderDocument);
            word = new WordContentControlService(config, templates, documents, controls, (request, id, source) =>
            {
                var tag = new VirtualDocxTag(request.ContentControlId, request.RoboClerkTag, config, source);
                renderer.Value.RenderControl(tag, config.Documents.Find(document => document.RoboClerkID == id));
                return System.Threading.Tasks.Task.FromResult(tag.Contents);
            });
        }

        [TearDown]
        public void TearDown() => documents.Clear();

        private TagContentResult Render(string definition) => word.RenderAsync(new RoboClerkContentControlTagRequest
        {
            DocumentId = Path,
            ContentControlId = "12345",
            RoboClerkTag = definition
        }).GetAwaiter().GetResult();

        [UnitTestAttribute(
            Identifier = "a25756b1-b72e-4cb5-8231-f8c590ec0d0f",
            Purpose = "Refresh a Word diagram twice with the original Kroki source stored in the returned tag",
            PostCondition = "The updated tag retains the parameters and UTF-8 source and a second refresh adds no duplicate payload")]
        [Test]
        public void Render_KrokiDiagram_PreservesSourceOnce()
        {
            const string definition = "WEB:krokidiagram(type=plantuml, format=png, caption=Example diagram)";
            const string source = "@startuml\nA->B: café\n@enduml";
            files.ReadAllBytes(Path).Returns(CreateValidDocx(CreateControl(definition, source)));

            var result = Render(definition);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.Content, Is.EqualTo(Image));
            Assert.That(result.UpdatedTag, Is.Not.Null);
            var tag = new RoboClerkDocxTag(CreateControl(result.UpdatedTag, ""));
            Assert.That(tag.Source, Is.EqualTo(DataSource.Web));
            Assert.That(tag.ContentCreatorID, Is.EqualTo("krokidiagram").IgnoreCase);
            Assert.That(tag.GetParameterOrDefault("type"), Is.EqualTo("plantuml"));
            Assert.That(tag.GetParameterOrDefault("format"), Is.EqualTo("png"));
            Assert.That(tag.GetParameterOrDefault("caption"), Is.EqualTo("Example diagram"));
            var payload = Convert.FromBase64String(tag.GetParameterOrDefault("payload"));
            Assert.That(Encoding.UTF8.GetString(payload), Is.EqualTo(source));

            var next = Render(result.UpdatedTag);
            Assert.That(next.Success, Is.True, next.Error);
            Assert.That(next.UpdatedTag, Is.Null);
            Assert.That(controls.GetVirtualTagStatistics(), Is.Empty);
            files.Received(1).ReadAllBytes(Path);
        }

        [UnitTestAttribute(
            Identifier = "9196a829-17ad-4e02-8b63-956d1e753945",
            Purpose = "Render a diagram with no existing Kroki parameters",
            PostCondition = "The payload is inserted as the first parameter and the tag can be parsed again")]
        [Test]
        public void Render_KrokiWithoutParameters_AddsPayloadWithoutComma()
        {
            const string definition = "Web:KrokiDiagram()";
            files.ReadAllBytes(Path).Returns(CreateValidDocx(CreateControl(definition, "A -> B")));

            var result = Render(definition);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.UpdatedTag, Does.StartWith("Web:KrokiDiagram(payload="));
            var tag = new RoboClerkDocxTag(CreateControl(result.UpdatedTag, ""));
            Assert.That(tag.GetParameterOrDefault("payload"), Is.EqualTo(Convert.ToBase64String(Encoding.UTF8.GetBytes("A -> B"))));
        }

        [UnitTestAttribute(
            Identifier = "a2e41634-e0a7-417f-8787-8fdf5ff7b115",
            Purpose = "Render a virtual diagram without original text and then change its creator in Word",
            PostCondition = "Neither request rewrites the definition and both use the same virtual control")]
        [Test]
        public void Render_VirtualWebControl_DoesNotInventKrokiSource()
        {
            files.ReadAllBytes(Path).Returns(CreateValidDocx());

            var diagram = Render("Web:KrokiDiagram()");
            var other = Render("Web:Other()");

            Assert.That(diagram.Success, Is.True, diagram.Error);
            Assert.That(diagram.UpdatedTag, Is.Null);
            Assert.That(other.Success, Is.True, other.Error);
            Assert.That(other.UpdatedTag, Is.Null);
            creators.Received(1).CreateContentCreator(DataSource.Web, "Other");
            Assert.That(controls.GetVirtualTagStatistics()["Doc1"], Is.EqualTo(1));
        }

        [UnitTestAttribute(
            Identifier = "373329b9-6c4c-461f-b28e-3f57a8dd6086",
            Purpose = "Request a Word control when its template cannot be read and retry after recovery",
            PostCondition = "The first request reports the load error without caching a virtual control and the second renders normally")]
        [Test]
        public void Render_UnavailableTemplate_CanRetry()
        {
            files.ReadAllBytes(Path).Returns(_ => throw new IOException("Offline"), _ => CreateValidDocx());

            var failed = Render("Web:Other()");

            Assert.That(failed.Success, Is.False);
            Assert.That(failed.Error, Is.EqualTo("Failed to load document: Offline"));
            Assert.That(controls.GetVirtualTagStatistics(), Is.Empty);
            var retry = Render("Web:Other()");
            Assert.That(retry.Success, Is.True, retry.Error);
            Assert.That(retry.Content, Is.EqualTo(Image));
            files.Received(2).ReadAllBytes(Path);
        }

        [UnitTestAttribute(
            Identifier = "89c1bdc2-1598-449a-bd54-6c38bcbbc43a",
            Purpose = "Refresh a Word control for which the content creator is unavailable",
            PostCondition = "The response reports a generation error and contains no document placeholder text")]
        [Test]
        public void Render_MissingCreator_ReturnsGenerationFailure()
        {
            files.ReadAllBytes(Path).Returns(CreateValidDocx());
            creators.CreateContentCreator(DataSource.Source, "Missing")
                .Returns(_ => throw new InvalidOperationException("Creator unavailable"));

            var result = Render("Source:Missing()");

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo("Failed to generate content: Creator unavailable"));
            Assert.That(result.Content, Is.Null);
        }
    }
}
