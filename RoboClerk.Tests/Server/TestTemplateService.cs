using NSubstitute;
using NUnit.Framework;
using RoboClerk.Core.Configuration;
using RoboClerk.Server.Services.Documents;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    public class TestTemplateService
    {
        private const string TemplateDir = "sp://project/Templates";
        private IFileProviderPlugin files;

        [SetUp]
        public void Setup()
        {
            files = Substitute.For<IFileProviderPlugin>();
            files.DirectoryExists(TemplateDir).Returns(true);
            files.Combine(Arg.Any<string[]>()).Returns(call => string.Join("/", call.Arg<string[]>()));
            files.GetFileName(Arg.Any<string>()).Returns(call => call.Arg<string>().Split('/', '\\').Last());
        }

        private TemplateService CreateService(params DocumentConfig[] documents)
        {
            var config = Substitute.For<IConfiguration>();
            config.TemplateDir.Returns(TemplateDir);
            config.Documents.Returns(documents.ToList());
            return new TemplateService(config, files);
        }

        [UnitTestAttribute(
            Identifier = "bc3d097d-bb1e-4842-981c-d8ef61e262fe",
            Purpose = "List templates when the project configuration cannot supply the document list",
            PostCondition = "The service reports a failed listing with the original reason and skips remote file enumeration")]
        [Test]
        public void GetAvailableTemplateFiles_ConfigurationFails_ReportsError()
        {
            var config = Substitute.For<IConfiguration>();
            config.Documents.Returns(_ => throw new InvalidOperationException("Documents unavailable"));

            var result = new TemplateService(config, files).GetAvailableTemplateFiles();

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo("Failed to get available template files: Documents unavailable"));
            files.DidNotReceive().DirectoryExists(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "7c7f8e53-f9a4-489d-ac0f-61668fad4d90",
            Purpose = "List configured and unconfigured templates with case-insensitive document matching",
            PostCondition = "Including configured templates changes only the list and counts each template once")]
        [Test]
        public void GetAvailableTemplateFiles_IncludeConfigured_KeepsCountsStable()
        {
            var service = CreateService(new DocumentConfig("Doc1", "D1", "Overview", "OV", "overview.docx"));
            files.GetFiles(TemplateDir, "*.docx", SearchOption.AllDirectories)
                .Returns(new[] { $"{TemplateDir}/Overview.DOCX", $"{TemplateDir}/Appendix.docx" });

            var available = service.GetAvailableTemplateFiles();
            var all = service.GetAvailableTemplateFiles(includeConfiguredTemplates: true);

            Assert.That(available.AvailableTemplateFiles.Single().FileName, Is.EqualTo("Appendix.docx"));
            Assert.That(all.AvailableTemplateFiles.Select(file => file.FileName),
                Is.EqualTo(new[] { "Appendix.docx", "Overview.DOCX" }));
            foreach (var result in new[] { available, all })
            {
                Assert.That(result.Success, Is.True, result.Error);
                Assert.That(result.TotalTemplateFiles, Is.EqualTo(2));
                Assert.That(result.ConfiguredDocuments, Is.EqualTo(1));
                Assert.That(result.UnconfiguredTemplateFiles, Is.EqualTo(1));
            }
        }

        [UnitTestAttribute(
            Identifier = "c6a2a280-eaa5-435c-982d-25f57cfaf3af",
            Purpose = "Read metadata for SharePoint paths with extra slashes when one file is unavailable",
            PostCondition = "Only the readable file is returned with its original path, normalized relative path and size")]
        [Test]
        public void GetAvailableTemplateFiles_MetadataFailure_KeepsOtherFiles()
        {
            const string missing = "sp:///project/Templates/missing.docx";
            const string valid = "sp:///project/Templates//Extras/Section.docx";
            files.GetFiles(TemplateDir, "*.docx", SearchOption.AllDirectories).Returns(new[] { missing, valid });
            files.GetFileSize(missing).Returns(_ => throw new IOException("File unavailable"));
            files.GetFileSize(valid).Returns(512L);
            files.GetRelativePath(TemplateDir, $"{TemplateDir}/Extras/Section.docx").Returns("Extras/Section.docx");

            var result = CreateService().GetAvailableTemplateFiles();

            Assert.That(result.Success, Is.True, result.Error);
            var file = result.AvailableTemplateFiles.Single();
            Assert.That(file.FullPath, Is.EqualTo(valid));
            Assert.That(file.RelativePath, Is.EqualTo("Extras/Section.docx"));
            Assert.That(file.FileSizeBytes, Is.EqualTo(512));
            Assert.That(result.TotalTemplateFiles, Is.EqualTo(1));
        }

        [UnitTestAttribute(
            Identifier = "de854282-44bb-4cce-bc38-e52fcd95b164",
            Purpose = "List templates when the configured directory is missing",
            PostCondition = "Discovery returns an empty list without enumerating the missing directory")]
        [Test]
        public void GetAvailableTemplateFiles_MissingDirectory_SkipsEnumeration()
        {
            files.DirectoryExists(TemplateDir).Returns(false);

            var result = CreateService().GetAvailableTemplateFiles();

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.AvailableTemplateFiles, Is.Empty);
            files.DidNotReceiveWithAnyArgs().GetFiles(default);
        }

        [UnitTestAttribute(
            Identifier = "2248f305-058e-4b01-9668-0703767d5db8",
            Purpose = "Handle a provider failure while enumerating the template directory",
            PostCondition = "Discovery returns an empty list without propagating the provider exception")]
        [Test]
        public void GetAvailableTemplateFiles_EnumerationFails_ReturnsEmptyList()
        {
            files.GetFiles(TemplateDir, "*.docx", SearchOption.AllDirectories)
                .Returns(_ => throw new IOException("Directory unavailable"));

            var result = CreateService().GetAvailableTemplateFiles();

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.AvailableTemplateFiles, Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "7e17c3c9-b44d-46e9-8f33-9bb641322a9a",
            Purpose = "Reject a Word tag request whose document path has no filename",
            PostCondition = "The service reports the missing filename before attempting a directory lookup")]
        [Test]
        public void ResolveDocument_MissingFileName_ReturnsError()
        {
            var result = CreateService().ResolveDocument("sp:///");

            Assert.That(result.Document, Is.Null);
            Assert.That(result.Error, Does.Contain("filename"));
            files.DidNotReceive().GetDirectoryName(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "7674a36f-290f-4a8a-92be-82c06814f2ca",
            Purpose = "Resolve a Word template by filename in the configured directory despite path and case variations",
            PostCondition = "The matching document is returned for the root directory and rejected in a subdirectory")]
        [Test]
        public void ResolveDocument_MixedSeparators_RequiresExactTemplateDirectory()
        {
            var document = new DocumentConfig("Doc1", "D1", "Overview", "OV", "Overview.docx");
            var service = CreateService(document);
            const string root = "sp:///PROJECT/templates/overview.DOCX";
            const string nested = "sp:///PROJECT/templates/sub/overview.DOCX";
            files.GetDirectoryName(root).Returns(@"sp:///PROJECT\templates/");
            files.GetDirectoryName(nested).Returns("sp:///PROJECT/templates/sub");

            var match = service.ResolveDocument(root);
            var rejected = service.ResolveDocument(nested);

            Assert.That(match.Document, Is.SameAs(document));
            Assert.That(match.Error, Is.Null);
            Assert.That(rejected.Document, Is.Null);
            Assert.That(rejected.Error, Does.Contain("template directory"));
        }

        [UnitTestAttribute(
            Identifier = "936427a1-b72e-4dc1-b12e-e3a47abe937f",
            Purpose = "Reject download requests containing a directory before contacting the provider",
            PostCondition = "A nested DOCX filename raises an argument error without any provider calls")]
        [Test]
        public async Task GetTemplateFileContentAsync_NestedFile_RejectsBeforeFileAccess()
        {
            var service = CreateService();
            files.ClearReceivedCalls();

            await Assert.ThrowsAsync<ArgumentException>(() => service.GetTemplateFileContentAsync("sub/overview.docx"));

            Assert.That(files.ReceivedCalls(), Is.Empty);
        }
    }
}
