using NUnit.Framework;
using NSubstitute;
using RoboClerk.SourceProviders;
using RoboClerk.Core.FileProviders;
using System;
using System.IO.Abstractions.TestingHelpers;
using System.Threading.Tasks;

namespace RoboClerk.Tests
{
    [TestFixture]
    [Description("Tests for LocalSourceProvider")]
    public class TestLocalSourceProvider
    {
        private IFileProviderPlugin mockFileProvider;

        [SetUp]
        public void Setup()
        {
            mockFileProvider = Substitute.For<IFileProviderPlugin>();
        }

        [UnitTestAttribute(
            Identifier = "a1234567-89ab-cdef-0123-456789abcdef",
            Purpose = "Prepare an existing local directory whose path contains a current-directory segment",
            PostCondition = "Preparation and GetScanPath both return the normalized absolute directory path")]
        [Test]
        public async Task PrepareSourceAsync_DirectoryExists_ReturnsResolvedPath()
        {
            var fileSystem = new MockFileSystem();
            var directoryPath = TestingHelpers.ConvertFilePath(@"C:\project\.\src");
            var expectedPath = TestingHelpers.ConvertFilePath(@"C:\project\src");
            fileSystem.AddDirectory(expectedPath);
            using var provider = new LocalSourceProvider(directoryPath, string.Empty, new LocalFileSystemPlugin(fileSystem));

            var result = await provider.PrepareSourceAsync();

            Assert.That(result, Is.EqualTo(expectedPath));
            Assert.That(provider.IsPrepared, Is.True);
            Assert.That(provider.GetScanPath(), Is.EqualTo(expectedPath));
        }

        [UnitTestAttribute(
            Identifier = "b2345678-9abc-def0-1234-56789abcdef0",
            Purpose = "Prepare a missing local source and retry after creating the directory",
            PostCondition = "DirectoryNotFoundException leaves the source unavailable until a successful retry exposes the resolved path")]
        [Test]
        public async Task PrepareSourceAsync_DirectoryNotExists_ThrowsDirectoryNotFoundException()
        {
            var fileSystem = new MockFileSystem();
            var projectRoot = TestingHelpers.ConvertFilePath(@"C:\project\");
            var expectedPath = fileSystem.Path.Combine(projectRoot, "src");
            using var provider = new LocalSourceProvider("{PROJECTROOT}src", projectRoot, new LocalFileSystemPlugin(fileSystem));

            var error = await Assert.ThrowsAsync<System.IO.DirectoryNotFoundException>(() => provider.PrepareSourceAsync());
            Assert.That(error.Message, Does.Contain(expectedPath));
            Assert.That(provider.IsPrepared, Is.False);
            Assert.Throws<InvalidOperationException>(() => provider.GetScanPath());
            Assert.That(provider.SourceIdentifier, Is.EqualTo("local:{PROJECTROOT}src"));

            fileSystem.AddDirectory(expectedPath);
            var result = await provider.PrepareSourceAsync();

            Assert.That(result, Is.EqualTo(expectedPath));
            Assert.That(provider.IsPrepared, Is.True);
            Assert.That(provider.GetScanPath(), Is.EqualTo(expectedPath));
            Assert.That(provider.SourceIdentifier, Is.EqualTo($"local:{expectedPath}"));
        }

        [UnitTestAttribute(
            Identifier = "09498a8d-10c0-4f51-bb6d-716433463e07",
            Purpose = "Prepare a local source again after its directory has been removed",
            PostCondition = "The failed preparation clears readiness and prevents access to the previous scan path")]
        [Test]
        public async Task PrepareSourceAsync_DirectoryRemovedAfterSuccess_InvalidatesScanPath()
        {
            var fileSystem = new MockFileSystem();
            var path = TestingHelpers.ConvertFilePath(@"C:\project\src");
            fileSystem.AddDirectory(path);
            using var provider = new LocalSourceProvider(path, string.Empty, new LocalFileSystemPlugin(fileSystem));
            await provider.PrepareSourceAsync();
            Assert.That(provider.GetScanPath(), Is.EqualTo(path));

            fileSystem.Directory.Delete(path);

            await Assert.ThrowsAsync<System.IO.DirectoryNotFoundException>(() => provider.PrepareSourceAsync());
            Assert.That(provider.IsPrepared, Is.False);
            Assert.Throws<InvalidOperationException>(() => provider.GetScanPath());
        }

        [UnitTestAttribute(
            Identifier = "c3456789-abcd-ef01-2345-6789abcdef01",
            Purpose = "Verify LocalSourceProvider resolves PROJECTROOT placeholder",
            PostCondition = "Path with placeholder is resolved correctly")]
        [Test]
        public async Task PrepareSourceAsync_WithProjectRootPlaceholder_ResolvesCorrectly()
        {
            // Arrange
            var directoryPath = "{PROJECTROOT}src";
            var projectRoot = TestingHelpers.ConvertFilePath(@"C:\project\");
            var expectedPath = System.IO.Path.Combine(projectRoot, "src");
            mockFileProvider.GetFullPath(expectedPath).Returns(expectedPath);
            mockFileProvider.DirectoryExists(expectedPath).Returns(true);

            var provider = new LocalSourceProvider(directoryPath, projectRoot, mockFileProvider);

            // Act
            var result = await provider.PrepareSourceAsync();

            // Assert
            Assert.That(result, Is.EqualTo(expectedPath));
        }

        [UnitTestAttribute(
            Identifier = "d4567890-bcde-f012-3456-789abcdef012",
            Purpose = "Verify LocalSourceProvider.RequiresCleanup returns false",
            PostCondition = "RequiresCleanup is false since local directories should not be cleaned up")]
        [Test]
        public void RequiresCleanup_LocalSource_ReturnsFalse()
        {
            // Arrange
            var provider = new LocalSourceProvider("/path", "/root", mockFileProvider);

            // Act & Assert
            Assert.That(provider.RequiresCleanup, Is.False);
        }

        [UnitTestAttribute(
            Identifier = "e5678901-cdef-0123-4567-89abcdef0123",
            Purpose = "Verify LocalSourceProvider.IsPrepared is false before PrepareSourceAsync",
            PostCondition = "IsPrepared is false initially")]
        [Test]
        public void IsPrepared_BeforePrepare_ReturnsFalse()
        {
            // Arrange
            var provider = new LocalSourceProvider("/path", "/root", mockFileProvider);

            // Act & Assert
            Assert.That(provider.IsPrepared, Is.False);
        }

        [UnitTestAttribute(
            Identifier = "f6789012-def0-1234-5678-9abcdef01234",
            Purpose = "Verify GetScanPath throws when called before PrepareSourceAsync",
            PostCondition = "InvalidOperationException is thrown")]
        [Test]
        public void GetScanPath_BeforePrepare_ThrowsInvalidOperationException()
        {
            // Arrange
            var provider = new LocalSourceProvider("/path", "/root", mockFileProvider);

            // Act & Assert
            Assert.Throws<InvalidOperationException>(() => provider.GetScanPath());
        }

        [UnitTestAttribute(
            Identifier = "a7890123-ef01-2345-6789-abcdef012345",
            Purpose = "Prepare a local source identified by a project-relative path",
            PostCondition = "SourceIdentifier replaces the project root placeholder with the full normalized path after preparation")]
        [Test]
        public async Task SourceIdentifier_AfterPrepare_ContainsLocalPrefix()
        {
            var fileSystem = new MockFileSystem();
            var projectRoot = TestingHelpers.ConvertFilePath(@"C:\project\");
            var expectedPath = fileSystem.Path.Combine(projectRoot, "src", "tests");
            fileSystem.AddDirectory(expectedPath);
            using var provider = new LocalSourceProvider("{PROJECTROOT}src/tests", projectRoot, new LocalFileSystemPlugin(fileSystem));
            Assert.That(provider.SourceIdentifier, Is.EqualTo("local:{PROJECTROOT}src/tests"));

            await provider.PrepareSourceAsync();

            Assert.That(provider.SourceIdentifier, Is.EqualTo($"local:{expectedPath}"));
        }

        [UnitTestAttribute(
            Identifier = "b8901234-f012-3456-789a-bcdef0123456",
            Purpose = "Verify LocalSourceProvider can be disposed multiple times safely",
            PostCondition = "No exception is thrown on multiple dispose calls")]
        [Test]
        public void Dispose_MultipleTimes_NoException()
        {
            // Arrange
            var provider = new LocalSourceProvider("/path", "/root", mockFileProvider);

            // Act & Assert
            Assert.DoesNotThrow(() =>
            {
                provider.Dispose();
                provider.Dispose();
            });
        }

        [UnitTestAttribute(
            Identifier = "c9012345-0123-4567-89ab-cdef01234567",
            Purpose = "Verify PrepareSourceAsync throws ObjectDisposedException after dispose",
            PostCondition = "ObjectDisposedException is thrown")]
        [Test]
        public void PrepareSourceAsync_AfterDispose_ThrowsObjectDisposedException()
        {
            // Arrange
            var provider = new LocalSourceProvider("/path", "/root", mockFileProvider);
            provider.Dispose();

            // Act & Assert
            Assert.ThrowsAsync<ObjectDisposedException>(async () => 
                await provider.PrepareSourceAsync());
        }
    }
}
