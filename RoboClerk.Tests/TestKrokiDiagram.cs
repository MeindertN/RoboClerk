using NSubstitute;
using NUnit.Framework;
using RoboClerk.ContentCreators;
using RoboClerk.Core;
using RoboClerk.Core.ASCIIDOCSupport;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.DocxSupport;
using RoboClerk.Core.FileProviders;
using DocumentFormat.OpenXml.Wordprocessing;
using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace RoboClerk.Tests
{
    [TestFixture]
    [Description("These tests test the Kroki Diagram Content Creator")]
    internal class TestKrokiDiagram
    {
        private IConfiguration config = null;
        private IDataSources dataSources = null;
        private ITraceabilityAnalysis traceAnalysis = null;
        private IFileProviderPlugin fs = null;
        private IWebResources webResources = null;

        [SetUp]
        public void TestSetup()
        {
            config = Substitute.For<IConfiguration>();
            dataSources = Substitute.For<IDataSources>();
            traceAnalysis = Substitute.For<ITraceabilityAnalysis>();
            fs = Substitute.For<IFileProviderPlugin>();
            webResources = Substitute.For<IWebResources>();
        }

        [UnitTestAttribute(
        Identifier = "c8879078-bc7c-44f3-929f-4a01742c6e78",
        Purpose = "Kroki content creator is created",
        PostCondition = "No exception is thrown")]
        [Test]
        public void TestKrokiDiagram1()
        {
            var test = new KrokiDiagram(dataSources, traceAnalysis, config, fs, webResources);
        }

        [UnitTestAttribute(
        Identifier = "9a059772-3256-44c1-863d-48321327f174",
        Purpose = "Kroki content creator generates HTML image tag",
        PostCondition = "The PNG data URI decodes to the downloaded bytes and the image and caption carry the requested title")]
        [Test]
        public void TestKrokiDiagram2()
        {
            config.OutputFormat.Returns("HTML");
            var obj = new KrokiDiagram(dataSources, traceAnalysis, config, fs, webResources);
            
            var tag = Substitute.For<IRoboClerkTag>();
            tag.GetParameterOrDefault("type", "plantuml").Returns("plantuml");
            tag.GetParameterOrDefault("format", "png").Returns("png");
            tag.GetParameterOrDefault("caption", string.Empty).Returns("Test Diagram");
            tag.GetParameterOrDefault("xDim", string.Empty).Returns("");
            tag.GetParameterOrDefault("yDim", string.Empty).Returns("");
            tag.GetParameterOrDefault("payload", string.Empty).Returns("");
            tag.Contents.Returns("@startuml\nA->B\n@enduml");

            var doc = new DocumentConfig("roboclerkID", "documentID", "documentTitle", "documentAbbreviation", "documentTemplate");
            
            byte[] imageBytes = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00, 0xff];
            webResources.DownloadImageAsync("https://kroki.io/plantuml/png", "@startuml\nA->B\n@enduml", Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(imageBytes.ToArray()));

            var result = obj.GetContent(tag, doc);
            
            var fragment = XElement.Parse($"<root>{result}</root>");
            var image = fragment.Elements("img").Single();
            var source = image.Attribute("src").Value;
            const string prefix = "data:image/png;base64,";
            Assert.That(source, Does.StartWith(prefix));
            Assert.That(Convert.FromBase64String(source[prefix.Length..]), Is.EqualTo(imageBytes));
            Assert.That(image.Attribute("alt").Value, Is.EqualTo("Test Diagram"));
            Assert.That(fragment.Elements("figcaption").Single().Value, Is.EqualTo("Test Diagram"));
        }

        [UnitTestAttribute(
        Identifier = "69505620-6efa-42af-b2eb-c644182fb319",
        Purpose = "Kroki content creator handles download failure gracefully",
        PostCondition = "Error message is returned")]
        [Test]
        public void TestKrokiDiagram3()
        {
            config.OutputFormat.Returns("HTML");
            var obj = new KrokiDiagram(dataSources, traceAnalysis, config, fs, webResources);
            
            var tag = Substitute.For<IRoboClerkTag>();
            tag.GetParameterOrDefault("type", "plantuml").Returns("plantuml");
            tag.GetParameterOrDefault("format", "png").Returns("png");
            tag.GetParameterOrDefault("caption", string.Empty).Returns("");
            tag.GetParameterOrDefault("xDim", string.Empty).Returns("");
            tag.GetParameterOrDefault("yDim", string.Empty).Returns("");
            tag.GetParameterOrDefault("payload", string.Empty).Returns("");
            tag.Contents.Returns("@startuml\nA->B\n@enduml");

            var doc = new DocumentConfig("roboclerkID", "documentID", "documentTitle", "documentAbbreviation", "documentTemplate");
            
            webResources.DownloadImageAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromException<byte[]>(new Exception("Network error")));

            var result = obj.GetContent(tag, doc);
            
            Assert.That(result, Does.Contain("Diagram Error:"));
            Assert.That(result, Does.Contain("Network error"));
        }

        [UnitTestAttribute(
        Identifier = "fdb149c3-805e-4c87-8370-4e3fcba43421",
        Purpose = "Kroki content creator saves file for AsciiDoc format",
        PostCondition = "The AsciiDoc reference points at the saved PNG and the file contains the exact downloaded bytes")]
        [Test]
        public void TestKrokiDiagram4()
        {
            config.OutputFormat.Returns("ASCIIDOC");
            config.MediaDir.Returns(TestingHelpers.ConvertFilePath(@"c:\source\media"));
            config.OutputDir.Returns(TestingHelpers.ConvertFilePath(@"c:\output"));
            var files = new MockFileSystem();
            string output = files.Path.Combine(config.OutputDir, "media");
            files.Directory.CreateDirectory(output);
            var obj = new KrokiDiagram(dataSources, traceAnalysis, config, new LocalFileSystemPlugin(files), webResources);
            
            var tag = Substitute.For<IRoboClerkTag>();
            tag.GetParameterOrDefault("type", "plantuml").Returns("plantuml");
            tag.GetParameterOrDefault("format", "png").Returns("png");
            tag.GetParameterOrDefault("caption", string.Empty).Returns("Test Diagram");
            tag.GetParameterOrDefault("xDim", string.Empty).Returns("");
            tag.GetParameterOrDefault("yDim", string.Empty).Returns("");
            tag.GetParameterOrDefault("payload", string.Empty).Returns("");
            tag.Contents.Returns("@startuml\nA->B\n@enduml");

            var doc = new DocumentConfig("roboclerkID", "documentID", "documentTitle", "documentAbbreviation", "documentTemplate");
            
            byte[] imageBytes = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00, 0xff];
            webResources.DownloadImageAsync("https://kroki.io/plantuml/png", "@startuml\nA->B\n@enduml", Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(imageBytes.ToArray()));

            var result = obj.GetContent(tag, doc);
            
            string saved = files.Directory.GetFiles(output).Single();
            Assert.That(files.Path.GetExtension(saved), Is.EqualTo(".png"));
            Assert.That(files.File.ReadAllBytes(saved), Is.EqualTo(imageBytes));
            Assert.That(result.ReplaceLineEndings("\n"),
                Is.EqualTo($".Test Diagram\nimage::media/{files.Path.GetFileName(saved)}[Test Diagram]"));
        }

        [UnitTestAttribute(
        Identifier = "e12c0467-25b9-46c8-a157-733815472a14",
        Purpose = "Kroki content creator metadata is correct",
        PostCondition = "Metadata properties match expected values")]
        [Test]
        public void TestKrokiDiagramMetadata()
        {
            var metadata = KrokiDiagram.StaticMetadata;
            Assert.That(metadata.Name, Is.EqualTo("Kroki Diagram"));
            Assert.That(metadata.Source, Is.EqualTo("Web"));
            Assert.That(metadata.Tags, Has.Count.EqualTo(1));
            Assert.That(metadata.Tags[0].TagID, Is.EqualTo("KrokiDiagram"));
            Assert.That(metadata.Tags[0].Parameters, Has.Count.EqualTo(6));
            Assert.That(metadata.Tags[0].Parameters[0].Name, Is.EqualTo("type"));
            Assert.That(metadata.Tags[0].Parameters[1].Name, Is.EqualTo("format"));
            Assert.That(metadata.Tags[0].Parameters[2].Name, Is.EqualTo("xDim"));
            Assert.That(metadata.Tags[0].Parameters[3].Name, Is.EqualTo("yDim"));
            Assert.That(metadata.Tags[0].Parameters[4].Name, Is.EqualTo("caption"));
            Assert.That(metadata.Tags[0].Parameters[5].Name, Is.EqualTo("payload"));
        }

        [UnitTestAttribute(
        Identifier = "aa213f4b-d196-4c25-9077-b290e71101da",
        Purpose = "Kroki content creator GetMetadata returns StaticMetadata",
        PostCondition = "Returned metadata is the same instance as StaticMetadata")]
        [Test]
        public void TestKrokiDiagramGetMetadata()
        {
            var obj = new KrokiDiagram(dataSources, traceAnalysis, config, fs, webResources);
            Assert.That(obj.GetMetadata(), Is.SameAs(KrokiDiagram.StaticMetadata));
        }

        [UnitTestAttribute(
            Identifier = "9999aaf5-afb4-4b0f-b503-1a997797b063",
            Purpose = "Refreshing a Word diagram uses its original source after the tag contains rendered HTML",
            PostCondition = "The same PlantUML text is submitted on both refreshes")]
        [Test]
        public void RefreshWordDiagramUsesOriginalSource()
        {
            const string source = "@startuml\nA->B\n@enduml";
            const string endpoint = "https://kroki.io/plantuml/png";
            var control = new SdtBlock(
                new SdtProperties(new Tag { Val = "Web:KrokiDiagram()" }),
                new SdtContentBlock(new Paragraph(new Run(new Text(source)))));
            var tag = new RoboClerkDocxTag(control);
            var creator = new KrokiDiagram(dataSources, traceAnalysis, config, fs, webResources);
            var doc = new DocumentConfig("id", "id", "Title", "Title", "template.docx");
            config.OutputFormat.Returns("DOCX");
            webResources.DownloadImageAsync(endpoint, source, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(Encoding.UTF8.GetBytes("fake image data")));

            tag.Contents = creator.GetContent(tag, doc);
            tag.UpdateTagDefinition("Web:KrokiDiagram(caption=Updated caption)");
            var refreshed = creator.GetContent(tag, doc);

            Assert.That(tag.Contents, Does.Contain("data:image/png;base64,"));
            Assert.That(refreshed, Does.Contain("<figcaption>Updated caption</figcaption>"));
            _ = webResources.Received(2).DownloadImageAsync(endpoint, source, Arg.Any<CancellationToken>());
        }

        [UnitTestAttribute(
            Identifier = "38f6140c-38f1-4526-bbfe-06c8858aec46",
            Purpose = "Word diagrams with a saved payload can refresh after the rendered image is saved",
            PostCondition = "The saved source is submitted and the image or caption is not submitted as diagram text")]
        [Test]
        public void RefreshSavedWordDiagramUsesPayload()
        {
            const string source = "@startuml\nA->B\n@enduml";
            const string endpoint = "https://kroki.io/plantuml/png";
            var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(source));
            var control = new SdtBlock(
                new SdtProperties(new Tag { Val = $"Web:KrokiDiagram(payload={payload})" }),
                new SdtContentBlock(new Paragraph(new Run(new Drawing(), new Text("Caption")))));
            var tag = new RoboClerkDocxTag(control);
            var creator = new KrokiDiagram(dataSources, traceAnalysis, config, fs, webResources);
            var doc = new DocumentConfig("id", "id", "Title", "Title", "template.docx");
            config.OutputFormat.Returns("DOCX");
            webResources.DownloadImageAsync(endpoint, source, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(Encoding.UTF8.GetBytes("fake image data")));

            Assert.That(creator.GetContent(tag, doc), Does.Contain("data:image/png;base64,"));
            tag.UpdateTagDefinition("Web:KrokiDiagram()");
            Assert.That(() => creator.GetContent(tag, doc), Throws.InvalidOperationException.With.Message.Contain("no saved diagram source"));
            _ = webResources.Received(1).DownloadImageAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [UnitTestAttribute(
            Identifier = "5ffdf72d-5fa5-4cd6-9647-e9caa4ad5e9f",
            Purpose = "Large diagrams are sent to Kroki as POST bodies",
            PostCondition = "The request has a short endpoint URL, a text/plain UTF-8 body, and returns the image bytes")]
        [Test]
        public async Task DownloadImageAsyncPostsSourceWithoutPuttingItInUrl()
        {
            const string endpoint = "https://kroki.io/plantuml/png";
            var source = "@startuml\n' " + new string('é', 10_000) + "\nA->B\n@enduml";
            byte[] image = [137, 80, 78, 71];
            using var client = new HttpClient(new DiagramRequestHandler(async request =>
            {
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(request.RequestUri?.AbsoluteUri, Is.EqualTo(endpoint));
                Assert.That(request.Content?.Headers.ContentType?.MediaType, Is.EqualTo("text/plain"));
                Assert.That(await request.Content!.ReadAsStringAsync(), Is.EqualTo(source));
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(image) };
            }));
            var resources = new WebResources(client);

            Assert.That(await resources.DownloadImageAsync(endpoint, source), Is.EqualTo(image));
        }

        private sealed class DiagramRequestHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => send(request);
        }
    }
}
