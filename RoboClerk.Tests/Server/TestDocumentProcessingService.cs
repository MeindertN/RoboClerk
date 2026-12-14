using NSubstitute;
using NUnit.Framework;
using RoboClerk.ContentCreators;
using RoboClerk.Core;
using RoboClerk.Core.Configuration;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Documents;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static RoboClerk.Tests.Server.WordDocumentTestData;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    public class TestDocumentProcessingService
    {
        private const string Directory = "sp://project/Templates";
        private const string OverviewPath = Directory + "/overview.docx";
        private const string AppendixPath = Directory + "/appendix.docx";
        private readonly DocumentConfig overview = new("Doc1", "D1", "Overview", "OV", "overview.docx");
        private readonly DocumentConfig appendix = new("Doc2", "D2", "Appendix", "AP", "appendix.docx");
        private IFileProviderPlugin files;
        private IContentCreator creator;
        private Lazy<TagRenderingService> renderer;
        private DocumentProcessingService service;
        private byte[] template;

        [SetUp]
        public void Setup()
        {
            var config = Substitute.For<IConfiguration>();
            config.TemplateDir.Returns(Directory);
            config.Documents.Returns(new List<DocumentConfig> { overview, appendix });
            files = Substitute.For<IFileProviderPlugin>();
            files.Combine(Arg.Any<string[]>()).Returns(call => string.Join("/", call.Arg<string[]>()));
            template = CreateValidDocx(CreateControl("Config:ConfigurationValue(key=CompanyName)", "Original"));
            files.ReadAllBytes(OverviewPath).Returns(template);
            files.ReadAllBytes(AppendixPath).Returns(template);

            creator = Substitute.For<IContentCreator>();
            creator.GetContent(Arg.Any<IRoboClerkTag>(), Arg.Any<DocumentConfig>())
                .Returns(call => "Rendered " + call.Arg<DocumentConfig>().DocumentTitle);
            var creators = Substitute.For<IContentCreatorFactory>();
            creators.CreateContentCreator(DataSource.Config, Arg.Any<string>()).Returns(creator);
            renderer = new Lazy<TagRenderingService>(() => new TagRenderingService(creators));
            service = new DocumentProcessingService(config, new TemplateService(config, files),
                new DocumentContentControlManager(), (document, settings) => renderer.Value.RenderDocument(document, settings));
        }

        [TearDown]
        public void TearDown() => service.Clear();

        [UnitTestAttribute(
            Identifier = "e7f8752b-f2df-47fe-a300-bffca24f3b2f",
            Purpose = "Refresh DOCX templates without generating tag content",
            PostCondition = "Parsed controls keep their original text and the renderer remains uninitialized")]
        [Test]
        public void LoadForRefresh_WithoutProcessing_ParsesAndCachesOriginalControls()
        {
            service.LoadForRefresh(processTags: false);

            files.Received(1).ReadAllBytes(OverviewPath);
            var document = service.GetOrLoad(overview);
            Assert.That(document.RoboClerkTags.Single().Contents, Is.EqualTo("Original"));
            Assert.That(service.GetOrLoad(overview), Is.SameAs(document));
            Assert.That(renderer.IsValueCreated, Is.False);
            files.Received(1).ReadAllBytes(OverviewPath);
        }

        [UnitTestAttribute(
            Identifier = "7c4f8256-496c-4280-87d2-4a7b32366bb3",
            Purpose = "Render tagged templates during a full refresh",
            PostCondition = "Each cached document contains the value generated for its own document configuration")]
        [Test]
        public void LoadForRefresh_WithProcessing_RendersEachConfiguredDocument()
        {
            service.LoadForRefresh(processTags: true);

            Assert.That(renderer.IsValueCreated, Is.True);
            Assert.That(service.GetOrLoad(overview).RoboClerkTags.Single().Contents, Is.EqualTo("Rendered Overview"));
            Assert.That(service.GetOrLoad(appendix).RoboClerkTags.Single().Contents, Is.EqualTo("Rendered Appendix"));
        }

        [UnitTestAttribute(
            Identifier = "7d0c07ad-1c7d-4dfc-9b4b-965a6ce74e13",
            Purpose = "Retry a project load after rendering the second template fails",
            PostCondition = "The failure propagates, the first document is evicted and a retry can render the second document")]
        [Test]
        public void LoadInitial_RenderFailure_ClearsPartialCacheAndAllowsRetry()
        {
            creator.GetContent(Arg.Any<IRoboClerkTag>(), Arg.Is<DocumentConfig>(doc => doc.RoboClerkID == appendix.RoboClerkID))
                .Returns(_ => throw new IOException("Rendering failed"), _ => "Recovered");

            Assert.Throws<IOException>(() => service.LoadInitial([overview, appendix]));

            service.LoadInitial([appendix]);
            Assert.That(service.GetOrLoad(appendix).RoboClerkTags.Single().Contents, Is.EqualTo("Recovered"));
            Assert.That(service.GetOrLoad(overview).RoboClerkTags.Single().Contents, Is.EqualTo("Original"));
            files.Received(2).ReadAllBytes(OverviewPath);
        }

        [UnitTestAttribute(
            Identifier = "0e3fac79-174a-40b6-81ce-1c2b560f8f98",
            Purpose = "Refresh a single cached template by its RoboClerk document ID",
            PostCondition = "The requested document is replaced and rendered while the other cached document is retained")]
        [Test]
        public void RefreshDocument_ReplacesOnlyRequestedDocument()
        {
            var original = service.GetOrLoad(overview);
            var other = service.GetOrLoad(appendix);
            Assert.That(renderer.IsValueCreated, Is.False);

            Assert.That(service.RefreshDocument(overview.RoboClerkID), Is.True);

            var replacement = service.GetOrLoad(overview);
            Assert.That(replacement, Is.Not.SameAs(original));
            Assert.That(replacement.RoboClerkTags.Single().Contents, Is.EqualTo("Rendered Overview"));
            Assert.That(service.GetOrLoad(appendix), Is.SameAs(other));
            files.Received(2).ReadAllBytes(OverviewPath);
            files.Received(1).ReadAllBytes(AppendixPath);
        }

        [UnitTestAttribute(
            Identifier = "13694773-0c4e-4da0-a3c2-730ed4c1d28d",
            Purpose = "Finish an on-demand template read after a refresh has populated the same cache entry",
            PostCondition = "The caller receives the refreshed document and the late unprocessed copy does not replace it")]
        [Test]
        public void GetOrLoad_RefreshDuringRead_KeepsRenderedDocument()
        {
            // Complete the refresh inside the first read to exercise this ordering without timing assumptions.
            files.ReadAllBytes(OverviewPath).Returns(_ =>
            {
                service.RefreshDocument(overview.RoboClerkID);
                return template;
            }, _ => template);

            var document = service.GetOrLoad(overview);

            Assert.That(document.RoboClerkTags.Single().Contents, Is.EqualTo("Rendered Overview"));
            Assert.That(service.GetOrLoad(overview), Is.SameAs(document));
            files.Received(2).ReadAllBytes(OverviewPath);
        }

        [UnitTestAttribute(
            Identifier = "47e10965-d76a-4abd-8e4d-f898b9260174",
            Purpose = "Refresh a document while its replacement template is unavailable",
            PostCondition = "The read error propagates and the previously loaded document remains available")]
        [Test]
        public void RefreshDocument_ReadFails_KeepsPreviousDocument()
        {
            var original = service.GetOrLoad(overview);
            files.ReadAllBytes(OverviewPath).Returns(_ => throw new IOException("Template unavailable"));

            Assert.Throws<IOException>(() => service.RefreshDocument(overview.RoboClerkID));

            Assert.That(service.GetOrLoad(overview), Is.SameAs(original));
        }

        [UnitTestAttribute(
            Identifier = "68267a02-7555-43be-a233-cf7d91062204",
            Purpose = "Refresh all documents when the first template is temporarily unavailable",
            PostCondition = "The second template renders and a Word request retries only the missing template without rendering it")]
        [Test]
        public void LoadForRefresh_ReadFails_ContinuesAndAllowsOnDemandRetry()
        {
            files.ReadAllBytes(OverviewPath).Returns(_ => throw new IOException("Template unavailable"), _ => template);

            service.LoadForRefresh(processTags: true);

            Assert.That(service.GetOrLoad(appendix).RoboClerkTags.Single().Contents, Is.EqualTo("Rendered Appendix"));
            var recovered = service.GetOrLoad(overview);
            Assert.That(recovered.RoboClerkTags.Single().Contents, Is.EqualTo("Original"));
            Assert.That(service.GetOrLoad(overview), Is.SameAs(recovered));
            files.Received(2).ReadAllBytes(OverviewPath);
            files.Received(1).ReadAllBytes(AppendixPath);
        }
    }
}
