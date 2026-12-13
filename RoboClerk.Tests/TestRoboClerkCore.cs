using NUnit.Framework;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.FileProviders;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using NUnit.Framework.Legacy;
using RoboClerk.ContentCreators;
using Microsoft.Extensions.DependencyInjection;
using RoboClerk.Core;

namespace RoboClerk.Tests
{
    [TestFixture]
    [Description("These tests test the RoboClerk Core")]
    internal class TestRoboClerkCore
    {
        private IConfiguration config;
        private IPluginLoader pluginLoader;
        private IDataSources dataSources;
        private ITraceabilityAnalysis traceAnalysis;
        private MockFileSystem fileSystem;
        private IFileProviderPlugin fileProvider;
        private IWebResources webResources;
        private IContentCreatorFactory contentCreatorFactory;
        private ServiceProvider serviceProvider;

        [SetUp]
        public void TestSetup()
        {
            config = Substitute.For<IConfiguration>();
            config.OutputFormat.Returns("ASCIIDOC");
            config.MediaDir.Returns(TestingHelpers.ConvertFilePath(@"c:\temp\media"));
            config.OutputDir.Returns(TestingHelpers.ConvertFilePath(@"c:\out\"));
            dataSources = Substitute.For<IDataSources>();
            traceAnalysis = Substitute.For<ITraceabilityAnalysis>();
            pluginLoader = Substitute.For<IPluginLoader>();
            fileSystem = new MockFileSystem();
            fileProvider = new LocalFileSystemPlugin(fileSystem);
            webResources = Substitute.For<IWebResources>();

            var services = new ServiceCollection();
            services.AddSingleton(fileProvider);
            services.AddSingleton<IFileSystem>(fileSystem);
            services.AddSingleton(config);
            services.AddSingleton(traceAnalysis);
            services.AddSingleton(dataSources);
            services.AddSingleton(webResources);
            services.AddContentCreators();
            serviceProvider = services.BuildServiceProvider();
            contentCreatorFactory = serviceProvider.GetRequiredService<IContentCreatorFactory>();
            ItemTemplateFactory.ClearCache();
        }

        [TearDown]
        public void TearDown() => serviceProvider.Dispose();

        private DocumentConfig ConfigureTemplate(string text)
        {
            var path = TestingHelpers.ConvertFilePath(@"c:\in\template.adoc");
            fileSystem.AddFile(path, new MockFileData(text));
            fileSystem.AddDirectory(config.OutputDir);
            var document = new DocumentConfig("roboclerkID", "documentID", "documentTitle", "ABR", path);
            config.Documents.Returns(new List<DocumentConfig> { document });
            return document;
        }

        private RoboClerkTextCore CreateCore()
        {
            return new RoboClerkTextCore(config, dataSources, traceAnalysis, fileProvider, pluginLoader, contentCreatorFactory);
        }

        private string GenerateDocument()
        {
            var core = CreateCore();
            core.GenerateDocs();
            core.SaveDocumentsToDisk();

            var output = TestingHelpers.ConvertFilePath(@"c:\out\template.adoc");
            Assert.That(fileSystem.File.Exists(output), Is.True);
            return fileSystem.File.ReadAllText(output);
        }

        [UnitTestAttribute(
        Identifier = "9B6BDA21-1C7D-4EE8-8EC6-11838377294A",
        Purpose = "RoboClerk Core is created",
        PostCondition = "No exception is thrown")]
        [Test]
        public void CreateRoboClerkCore()
        {
            var core = new RoboClerkTextCore(config, dataSources, traceAnalysis, fileProvider, pluginLoader, null);
        }

        [UnitTestAttribute(
            Identifier = "9A3258CF-F9EE-4A1A-95E6-B49EF25FB200",
            Purpose = "RoboClerk Processes the media directory including subdirs, output media directory exists including subdirs",
            PostCondition = "Media directory is deleted, recreated and files are copied (except .gitignore)")]
        [Test]
        public void CheckMediaDirectory()
        {
            fileSystem.AddFile(TestingHelpers.ConvertFilePath(@"c:\temp\media\illustration.jpeg"), new MockFileData(new byte[] { 0x12, 0x34, 0x56, 0xd2 }));
            fileSystem.AddFile(TestingHelpers.ConvertFilePath(@"c:\temp\media\subdir\image.gif"), new MockFileData(new byte[] { 0x12, 0x34, 0x56, 0xd2 }));
            fileSystem.AddFile(TestingHelpers.ConvertFilePath(@"c:\temp\media\.gitignore"), new MockFileData("This is a gitignore file"));
            fileSystem.AddFile(TestingHelpers.ConvertFilePath(@"c:\out\media\junk.jpeg"), new MockFileData(new byte[] { 0x11, 0x33, 0x55, 0xd1 }));
            config.Documents.Returns(new List<DocumentConfig>());

            var core = new RoboClerkTextCore(config, dataSources, traceAnalysis, fileProvider, pluginLoader, null);
            core.GenerateDocs();
            ClassicAssert.IsFalse(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\out\media\junk.jpeg")));
            ClassicAssert.IsTrue(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\temp\media\illustration.jpeg")));
            ClassicAssert.IsTrue(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\temp\media\subdir\image.gif")));
            ClassicAssert.IsTrue(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\temp\media\.gitignore")));
            ClassicAssert.IsTrue(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\out\media\illustration.jpeg")));
            ClassicAssert.IsTrue(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\out\media\subdir\image.gif")));
            ClassicAssert.IsFalse(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\out\media\.gitignore")));
        }

        [UnitTestAttribute(
            Identifier = "4FFA9AF7-7C4E-4B79-A3B5-67F49664A31B",
            Purpose = "RoboClerk Processes the media directory, output directory does not exist",
            PostCondition = "Media directory is created, files are copied (except .gitignore)")]
        [Test]
        public void CheckMediaDirectory2()
        {
            fileSystem.AddFile(TestingHelpers.ConvertFilePath(@"c:\temp\media\illustration.jpeg"), new MockFileData(new byte[] { 0x12, 0x34, 0x56, 0xd2 }));
            fileSystem.AddFile(TestingHelpers.ConvertFilePath(@"c:\temp\media\image.gif"), new MockFileData(new byte[] { 0x12, 0x34, 0x56, 0xd2 }));
            fileSystem.AddFile(TestingHelpers.ConvertFilePath(@"c:\temp\media\.gitignore"), new MockFileData("This is a gitignore file"));
            fileSystem.AddFile(TestingHelpers.ConvertFilePath(@"c:\out\placeholder.bin"), new MockFileData(new byte[] { 0x11, 0x33, 0x55, 0xd1 }));
            config.Documents.Returns(new List<DocumentConfig>());

            var core = new RoboClerkTextCore(config, dataSources, traceAnalysis, fileProvider, pluginLoader, null);
            core.GenerateDocs();
            ClassicAssert.IsTrue(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\temp\media\illustration.jpeg")));
            ClassicAssert.IsTrue(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\temp\media\image.gif")));
            ClassicAssert.IsTrue(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\temp\media\.gitignore")));
            ClassicAssert.IsTrue(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\out\media\illustration.jpeg")));
            ClassicAssert.IsTrue(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\out\media\image.gif")));
            ClassicAssert.IsTrue(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\out\placeholder.bin")));
            ClassicAssert.IsFalse(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\out\media\.gitignore")));
        }

        [UnitTestAttribute(
            Identifier = "E566D07E-7A44-4D8E-8999-31F31A3EF833",
            Purpose = "RoboClerk Processes the media directory, media directory does not exist",
            PostCondition = "No changes are made to the filesystem")]
        [Test]
        public void CheckMediaDirectory3()
        {
            fileSystem.AddFile(TestingHelpers.ConvertFilePath(@"c:\out\placeholder.bin"), new MockFileData(new byte[] { 0x11, 0x33, 0x55, 0xd1 }));
            config.Documents.Returns(new List<DocumentConfig>());

            var core = new RoboClerkTextCore(config, dataSources, traceAnalysis, fileProvider, pluginLoader, null);
            core.GenerateDocs();
            ClassicAssert.IsTrue(fileSystem.FileExists(TestingHelpers.ConvertFilePath(@"c:\out\placeholder.bin")));
            ClassicAssert.IsFalse(fileSystem.Directory.Exists(TestingHelpers.ConvertFilePath(@"c:\out\media")));
        }

        [UnitTestAttribute(
            Identifier = "039C8A94-6DA6-4C62-B96E-77040153EB1C",
            Purpose = "RoboClerk processes a document without a template",
            PostCondition = "Only the data source checkpoint is added and the existing file is unchanged")]
        [Test]
        public void ProcessDocumentWithoutTemplate1()
        {
            fileSystem.AddFile(TestingHelpers.ConvertFilePath(@"c:\in\template.adoc"), new MockFileData("@@Config:SoftwareName()@@"));
            fileSystem.AddFile(TestingHelpers.ConvertFilePath(@"c:\out\placeholder.bin"), new MockFileData(new byte[] { 0x11, 0x33, 0x55, 0xd1 }));
            DocumentConfig document = new DocumentConfig(
                "roboclerkID", "documentID", "documentTitle", "ABR", string.Empty);
            config.Documents.Returns(new List<DocumentConfig>() { document });

            const string checkpoint = "{\"items\":[]}";
            dataSources.ToJSON().Returns(checkpoint);
            string[] OutputEntries() => fileSystem.Directory.GetFileSystemEntries(config.OutputDir, "*", System.IO.SearchOption.AllDirectories);
            var before = OutputEntries();
            var existingFile = before.Single();
            var existingBytes = fileSystem.File.ReadAllBytes(existingFile);
            var checkpointPath = fileSystem.Path.Combine(config.OutputDir, "DataSourceData.json");

            var core = new RoboClerkTextCore(config, dataSources, traceAnalysis, fileProvider, pluginLoader, null);
            core.GenerateDocs();
            core.SaveDocumentsToDisk();

            Assert.That(OutputEntries(), Is.EquivalentTo(before.Append(checkpointPath)));
            Assert.That(fileSystem.File.ReadAllBytes(existingFile), Is.EqualTo(existingBytes));
            Assert.That(fileSystem.File.ReadAllText(checkpointPath), Is.EqualTo(checkpoint));
        }

        [UnitTestAttribute(
            Identifier = "8B35B5E8-0799-46AD-AD60-512AE625C093",
            Purpose = "RoboClerk processes a document with config value tag",
            PostCondition = "Resulting processed document is as expected")]
        [Test]
        public void ProcessConfigValueDocument1()
        {
            ConfigureTemplate("@@Config:SoftwareName()@@");
            dataSources.GetConfigValue("SoftwareName").Returns("testvalue");

            var content = GenerateDocument();
            Assert.That(content, Is.EqualTo("testvalue"));
        }

        [UnitTestAttribute(
            Identifier = "22717813-58D3-4676-AFC8-E98608B88B1C",
            Purpose = "RoboClerk processes a document with trace tag",
            PostCondition = "Resulting processed document is as expected")]
        [Test]
        public void ProcessTraceTagDocument1()
        {
            ConfigureTemplate("@@Trace:SWR(id=89)@@ @@traCe:SWR(iD=19)@@");
            var item = new RequirementItem(RequirementType.SoftwareRequirement);
            item.Link = new Uri("http://localhost/");
            dataSources.GetItem("19").Returns(item);

            var content = GenerateDocument();
            Assert.That(content, Is.EqualTo("(89) (http://localhost/[19])"));

            fileSystem.File.WriteAllText(TestingHelpers.ConvertFilePath(@"c:\in\template.adoc"), "@@Trace:SWR()@@");
            var core = CreateCore();
            Assert.Throws<TagInvalidException>(() => core.GenerateDocs());
        }

        [UnitTestAttribute(
            Identifier = "E45202E9-39CC-47D8-A749-43B5EB2EA28F",
            Purpose = "RoboClerk processes a document with a comment tag",
            PostCondition = "Resulting processed document is as expected")]
        [Test]
        public void ProcessCommentTagDocument1()
        {
            ConfigureTemplate("remainder\n@@@Comment:general()\nthis is the comment\n@@@");

            var content = GenerateDocument();
            Assert.That(content, Is.EqualTo("remainder\n"));
        }

        [UnitTestAttribute(
            Identifier = "8E4E6058-7606-415C-9191-FCEE6F3A37F7",
            Purpose = "RoboClerk processes a document with a post tag",
            PostCondition = "Resulting processed document is as expected")]
        [Test]
        public void ProcessPostTagDocument1()
        {
            ConfigureTemplate("@@PosT:PageBreak()@@ @@POSt:RemoveParagraph()@@ @@post:Toc()@@ @@post:unknown()@@");

            var content = GenerateDocument();
            Assert.That(content, Is.EqualTo("~PAGEBREAK ~REMOVEPARAGRAPH ~TOC UNKNOWN POST PROCESSING TAG: unknown"));
        }

        [UnitTestAttribute(
            Identifier = "C8A8666F-6D6D-44BF-A22F-41077F6068E8",
            Purpose = "RoboClerk processes a document with a reference tag and a non-existent reference tag",
            PostCondition = "Resulting processed document is as expected")]
        [Test]
        public void ProcessReferenceTagDocument1()
        {
            var document = ConfigureTemplate("@@Ref:roboclerkID()@@ @@Ref:roboclerkID(id=true,title=true,abbr=true,template=true)@@");
            traceAnalysis.GetTraceEntityForID("roboclerkID").Returns(new TraceEntity("roboclerkID","documentTitle","ABR",TraceEntityType.Document));

            var content = GenerateDocument();
            Assert.That(content, Is.EqualTo($"{document.DocumentTitle} {document.DocumentID} {document.DocumentTitle} ({document.DocumentAbbreviation}) {document.DocumentTemplate}"));

            fileSystem.File.WriteAllText(TestingHelpers.ConvertFilePath(@"c:\in\template.adoc"), "@@Ref:nonexistentID()@@ @@Ref:nonexistentID(abbr=true)@@");
            var core = CreateCore();
            Assert.Throws<TagInvalidException>(() => core.GenerateDocs());
        }

        [UnitTestAttribute(
            Identifier = "05E1D254-E5D7-41DA-836B-E86C030F9F7C",
            Purpose = "RoboClerk processes a document with all reference tag parameters and one that has unknown parameters",
            PostCondition = "The tags are processed successfully and then an exception is thrown for the unknown parameter.")]
        [Test]
        public void ProcessReferenceTagDocument2()
        {
            var document = ConfigureTemplate("@@Ref:roboclerkID(title=true)@@ @@Ref:roboclerkID(id=true)@@ @@Ref:roboclerkID(title=true)@@ (@@Ref:roboclerkID(abbr=true)@@) @@Ref:roboclerkID(template=true)@@");
            traceAnalysis.GetTraceEntityForID("roboclerkID").Returns(new TraceEntity("roboclerkID", "documentTitle", "ABR", TraceEntityType.Document));

            var content = GenerateDocument();
            Assert.That(content, Is.EqualTo($"{document.DocumentTitle} {document.DocumentID} {document.DocumentTitle} ({document.DocumentAbbreviation}) {document.DocumentTemplate}"));

            fileSystem.File.WriteAllText(TestingHelpers.ConvertFilePath(@"c:\in\template.adoc"), "@@Ref:roboclerkID()@@ @@Ref:roboclerkID(doesnotexist=true)@@");
            var core = CreateCore();
            Assert.Throws<TagInvalidException>(() => core.GenerateDocs());
        }

        [UnitTestAttribute(
            Identifier = "49CD1DAA-CB59-4988-9BFE-1C9FA4B1BEF2",
            Purpose = "RoboClerk processes a document with a document tag",
            PostCondition = "Resulting processed document is as expected")]
        [Test]
        public void ProcessDocumentTagDocument1()
        {
            ConfigureTemplate("@@Document:Title()@@ @@DocuMent:abbreviAtion()@@ @@Document:identifier()@@ @@Document:template()@@ @@docUment:RoboClerkID()@@");

            var content = GenerateDocument();
            Assert.That(content, Is.EqualTo(@"documentTitle ABR documentID "+ TestingHelpers.ConvertFilePath(@"c:\in\template.adoc") +" roboclerkID"));

            fileSystem.File.WriteAllText(TestingHelpers.ConvertFilePath(@"c:\in\template.adoc"), "@@document:nonexistentID()@@");
            var core = CreateCore();
            Assert.Throws<Exception>(() => core.GenerateDocs());
        }

        [UnitTestAttribute(
            Identifier = "E32049B1-F1EA-4D5E-A6EF-CEB9F1532FE4",
            Purpose = "RoboClerk processes a document with a software requirement tag",
            PostCondition = "Resulting processed document is as expected")]
        [Test]
        public void ProcessSoftwareRequirementTagDocument1()
        {
            ConfigureTemplate("@@SLMS:SWR(ItemID=14)@@");
            config.PluginDirs.Returns(new List<string> { TestingHelpers.ConvertFilePath(@"c:\temp") });

            var testRequirement = new RequirementItem(RequirementType.SoftwareRequirement);
            testRequirement.ItemTitle = "title";
            testRequirement.RequirementDescription = "description";
            testRequirement.ItemRevision = "rev1";
            testRequirement.ItemID = "14";
            var te = new TraceEntity("SoftwareRequirement", "typename", "SWR", TraceEntityType.Truth);
            dataSources.GetItems(te).Returns(new List<LinkedItem> { testRequirement });
            dataSources.GetTemplateFile(@"./ItemTemplates/ASCIIDOC/Requirement.adoc").Returns(@"[csx:
// this first scripting block can be used to set up any prerequisites
// pre-calculate fields for later use etc.
using RoboClerk;

TraceEntity te = SourceTraceEntity;
RequirementItem item = (RequirementItem)Item;
string pl = GetLinkedField(item, ItemLinkType.Parent);
AddTrace(item.ItemID);
]
|====
| [csx:te.Name] ID: | [csx:GetItemLinkString(item)]
| [csx:te.Name] Revision: | [csx:item.ItemRevision]
| [csx:te.Name] Category: | [csx:item.ItemCategory]
| Parent ID: | [csx:pl]
| Title: | [csx:item.ItemTitle]
| Description: a| [csx:item.RequirementDescription]
|====");
            dataSources.GetItem("14").Returns(testRequirement);
            traceAnalysis.GetTraceEntityForAnyProperty("SWR").Returns(te);
            traceAnalysis.GetTraceEntityForID("SoftwareRequirement").Returns(te);

            var content = GenerateDocument();
            string expectedContent = "\n|====\n| typename ID: | 14\n| typename Revision: | rev1\n| typename Category: | \n| Parent ID: | N/A\n| Title: | title\n| Description: a| description\n|====\n";
            Assert.That(content, Is.EqualTo(expectedContent));

            fileSystem.File.WriteAllText(TestingHelpers.ConvertFilePath(@"c:\in\template.adoc"), "@@SLMS:unknown(ItemID=33)@@");
            content = GenerateDocument();
            Assert.That(content, Is.EqualTo("UNABLE TO CREATE CONTENT, ENSURE THAT THE CONTENT CREATOR CLASS 'SLMS:unknown' IS KNOWN TO ROBOCLERK.\n"));
        }

        [UnitTestAttribute(
            Identifier = "fdec72eb-d8f7-4b5b-a520-0e6a2863bc96",
            Purpose = "Generate an AsciiDoc document containing a diagram using the registered content creator",
            PostCondition = "The document references the image saved with the supplied bytes in its media directory")]
        [Test]
        public void GenerateDocs_DiagramAndDocumentShareOutputDirectory()
        {
            const string diagram = "@startuml\nA->B\n@enduml";
            ConfigureTemplate($"@@@Web:KrokiDiagram(type=plantuml,format=png)\n{diagram}\n@@@");
            byte[] expected = [0x89, 0x50, 0x4e, 0x47, 0xff];
            webResources.DownloadImageAsync("https://kroki.io/plantuml/png",
                Arg.Is<string>(source => source.Trim() == diagram), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(expected.ToArray()));

            var content = GenerateDocument();

            var mediaDir = fileSystem.Path.Combine(config.OutputDir, "media");
            var image = fileSystem.Directory.GetFiles(mediaDir).Single();
            Assert.That(fileSystem.File.ReadAllBytes(image), Is.EqualTo(expected));
            Assert.That(content.Trim(), Is.EqualTo($"image::media/{fileSystem.Path.GetFileName(image)}[]"));
        }
    }
}
