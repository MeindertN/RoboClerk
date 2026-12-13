using NUnit.Framework;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using RoboClerk.Core.FileProviders;
using System.Linq;

namespace RoboClerk.Tests
{
    [TestFixture]
    [Description("Tests for the SmartFileProviderPlugin that routes file operations based on path prefixes")]
    public class TestSmartFileProviderPlugin
    {
        private IFileSystem mockFileSystem;
        private IFileProviderPlugin localProvider;
        private IFileProviderPlugin mockSharePointProvider;
        private SmartFileProviderPlugin smartProvider;

        [SetUp]
        public void Setup()
        {
            // Create mock file system with test files
            mockFileSystem = new MockFileSystem(new Dictionary<string, MockFileData>
            {
                { TestingHelpers.ConvertFilePath(@"C:\local\test.txt"), new MockFileData("local file content") },
                { TestingHelpers.ConvertFilePath(@"C:\local\subdir\file.txt"), new MockFileData("local subdir content") },
                { TestingHelpers.ConvertFilePath(@"C:\source\code.cs"), new MockFileData("source code content") }
            });

            // Create local file provider
            localProvider = new LocalFileSystemPlugin(mockFileSystem);

            // Create mock SharePoint provider
            mockSharePointProvider = Substitute.For<IFileProviderPlugin>();
            mockSharePointProvider.GetPathPrefix().Returns("sp://");
            mockSharePointProvider.Name.Returns("SharePointFileProviderPlugin");

            // Create smart provider with local as default
            smartProvider = new SmartFileProviderPlugin(localProvider);
        }

        [UnitTestAttribute(
            Identifier = "16F14EFD-5384-449D-8B3C-AD2E83C6CB33",
            Purpose = "Smart provider is created with local provider as default",
            PostCondition = "No exception is thrown and provider is initialized")]
        [Test]
        public void CreateSmartProvider_WithLocalProvider_Success()
        {
            // Arrange & Act
            var provider = new SmartFileProviderPlugin(localProvider);

            // Assert
            Assert.That(provider, Is.Not.Null);
            Assert.That(provider.Name, Is.EqualTo("SmartFileProviderPlugin"));
            Assert.That(provider.GetPathPrefix(), Is.Null);
        }

        [UnitTestAttribute(
            Identifier = "011A50CC-C550-4B46-BAC6-6F6418B79B99",
            Purpose = "Smart provider throws exception when created with null local provider",
            PostCondition = "ArgumentNullException is thrown")]
        [Test]
        public void CreateSmartProvider_WithNullProvider_ThrowsException()
        {
            // Arrange, Act & Assert
            Assert.Throws<ArgumentNullException>(() => new SmartFileProviderPlugin(null));
        }

        [UnitTestAttribute(
            Identifier = "F257A054-CF2B-48E5-AD1F-5153AA7C05AC",
            Purpose = "Register SharePoint provider with sp:// prefix",
            PostCondition = "Provider is registered successfully")]
        [Test]
        public void RegisterProvider_SharePointProvider_Success()
        {
            // Arrange
            var provider = new SmartFileProviderPlugin(localProvider);

            // Act
            provider.RegisterProvider(mockSharePointProvider);

            // Assert - verify by trying to use a SharePoint path
            mockSharePointProvider.FileExists("test.txt").Returns(true);
            var exists = provider.FileExists("sp://test.txt");
            
            mockSharePointProvider.Received(1).FileExists("test.txt");
        }

        [UnitTestAttribute(
            Identifier = "9C800752-8037-4E33-B677-1CD5FD086433",
            Purpose = "Register provider with null prefix throws exception",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public void RegisterProvider_WithNullPrefix_ThrowsException()
        {
            // Arrange
            var provider = new SmartFileProviderPlugin(localProvider);
            var providerWithoutPrefix = Substitute.For<IFileProviderPlugin>();
            providerWithoutPrefix.GetPathPrefix().Returns((string)null);
            providerWithoutPrefix.Name.Returns("TestProvider");

            // Act & Assert
            var ex = Assert.Throws<ArgumentException>(() => provider.RegisterProvider(providerWithoutPrefix));
            Assert.That(ex.Message, Does.Contain("must have a non-empty prefix"));
        }

        [UnitTestAttribute(
            Identifier = "EB237A5C-6B7E-4004-AE4A-44DBE1F3BBD9",
            Purpose = "Register duplicate prefix throws exception",
            PostCondition = "ArgumentException is thrown")]
        [Test]
        public void RegisterProvider_DuplicatePrefix_ThrowsException()
        {
            // Arrange
            var provider = new SmartFileProviderPlugin(localProvider);
            provider.RegisterProvider(mockSharePointProvider);

            var anotherSharePointProvider = Substitute.For<IFileProviderPlugin>();
            anotherSharePointProvider.GetPathPrefix().Returns("sp://");
            anotherSharePointProvider.Name.Returns("AnotherSharePointProvider");

            // Act & Assert
            var ex = Assert.Throws<ArgumentException>(() => provider.RegisterProvider(anotherSharePointProvider));
            Assert.That(ex.Message, Does.Contain("already registered"));
        }

        [UnitTestAttribute(
            Identifier = "1929FC58-3168-451B-96A5-6271672B98F8",
            Purpose = "Local path without prefix routes to local provider",
            PostCondition = "File is read from local file system")]
        [Test]
        public void ReadAllText_LocalPath_RoutesToLocalProvider()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);

            // Act
            var content = smartProvider.ReadAllText(TestingHelpers.ConvertFilePath(@"C:\local\test.txt"));

            // Assert
            Assert.That(content, Is.EqualTo("local file content"));
            mockSharePointProvider.DidNotReceive().ReadAllText(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "050E7ABD-87B2-4784-B09D-24CB341AE6A1",
            Purpose = "SharePoint path with sp:// prefix routes to SharePoint provider",
            PostCondition = "File is read from SharePoint provider")]
        [Test]
        public void ReadAllText_SharePointPath_RoutesToSharePointProvider()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);
            mockSharePointProvider.ReadAllText("RoboClerk/test.txt").Returns("sharepoint content");

            // Act
            var content = smartProvider.ReadAllText("sp://RoboClerk/test.txt");

            // Assert
            Assert.That(content, Is.EqualTo("sharepoint content"));
            mockSharePointProvider.Received(1).ReadAllText("RoboClerk/test.txt");
        }

        [UnitTestAttribute(
            Identifier = "2DBDFAF6-4ABD-4A01-B81F-4116D6AAC349",
            Purpose = "Path prefix matching is case-insensitive",
            PostCondition = "SP:// routes to SharePoint provider")]
        [Test]
        public void ReadAllText_UppercasePrefix_RoutesToSharePointProvider()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);
            mockSharePointProvider.ReadAllText("test.txt").Returns("sharepoint content");

            // Act
            var content = smartProvider.ReadAllText("SP://test.txt");

            // Assert
            Assert.That(content, Is.EqualTo("sharepoint content"));
            mockSharePointProvider.Received(1).ReadAllText("test.txt");
        }

        [UnitTestAttribute(
            Identifier = "0DAEFDAA-3397-473B-9879-720CEB72B26F",
            Purpose = "GetFiles returns paths with prefix preserved for SharePoint",
            PostCondition = "Returned paths include sp:// prefix")]
        [Test]
        public void GetFiles_SharePointPath_PreservesPrefix()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);
            mockSharePointProvider.GetFiles("RoboClerk", "*", SearchOption.TopDirectoryOnly)
                .Returns(new[] { "RoboClerk/file1.txt", "RoboClerk/file2.txt" });

            // Act
            var files = smartProvider.GetFiles("sp://RoboClerk", "*", SearchOption.TopDirectoryOnly);

            // Assert
            Assert.That(files.Length, Is.EqualTo(2));
            Assert.That(files[0], Is.EqualTo("sp://RoboClerk/file1.txt"));
            Assert.That(files[1], Is.EqualTo("sp://RoboClerk/file2.txt"));
        }

        [UnitTestAttribute(
            Identifier = "13942A26-94C2-4EAD-B2A2-A60E643F1A8A",
            Purpose = "GetFiles returns paths without prefix for local files",
            PostCondition = "Returned paths have no prefix")]
        [Test]
        public void GetFiles_LocalPath_NoPrefix()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);

            // Act
            var files = smartProvider.GetFiles(TestingHelpers.ConvertFilePath(@"C:\local"), "*", SearchOption.AllDirectories);

            // Assert
            Assert.That(files.Length, Is.EqualTo(2));
            Assert.That(files.All(f => !f.StartsWith("sp://")), Is.True);
        }

        [UnitTestAttribute(
            Identifier = "0E9D5A76-912C-4A1A-9DED-0DB2B2364C81",
            Purpose = "Check whether an existing local file is found when SharePoint is registered",
            PostCondition = "FileExists returns true without querying SharePoint")]
        [Test]
        public void FileExists_LocalPath_RoutesToLocalProvider()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);

            // Act
            var exists = smartProvider.FileExists(TestingHelpers.ConvertFilePath(@"C:\local\test.txt"));

            // Assert
            Assert.That(exists, Is.True);
            mockSharePointProvider.DidNotReceive().FileExists(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "609FD4F8-4264-4B44-99B3-CA6088AD86EE",
            Purpose = "Check whether FileExists routes an sp:// path to SharePoint",
            PostCondition = "SharePoint receives one FileExists call for RoboClerk/test.txt and the result is true")]
        [Test]
        public void FileExists_SharePointPath_RoutesToSharePointProvider()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);
            mockSharePointProvider.FileExists("RoboClerk/test.txt").Returns(true);

            // Act
            var exists = smartProvider.FileExists("sp://RoboClerk/test.txt");

            // Assert
            Assert.That(exists, Is.True);
            mockSharePointProvider.Received(1).FileExists("RoboClerk/test.txt");
        }

        [UnitTestAttribute(
            Identifier = "C849D55C-4337-4E38-857D-AF7EBA4A6FCB",
            Purpose = "Write text to a file with an sp:// prefix",
            PostCondition = "SharePoint receives one WriteAllText call with the path RoboClerk/output.txt and the original content")]
        [Test]
        public void WriteAllText_WithPrefix_RoutesCorrectly()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);

            // Act - SharePoint
            smartProvider.WriteAllText("sp://RoboClerk/output.txt", "content");

            // Assert
            mockSharePointProvider.Received(1).WriteAllText("RoboClerk/output.txt", "content");
        }

        [UnitTestAttribute(
            Identifier = "CC271438-D29A-49E2-934E-1F79713DC9BE",
            Purpose = "Combine a SharePoint base path with a subdirectory and file name",
            PostCondition = "Combine returns sp://RoboClerk/subdir/file.txt")]
        [Test]
        public void Combine_SharePointPath_PreservesPrefix()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);
            mockSharePointProvider.Combine("RoboClerk", "subdir", "file.txt")
                .Returns("RoboClerk/subdir/file.txt");

            // Act
            var combined = smartProvider.Combine("sp://RoboClerk", "subdir", "file.txt");

            // Assert
            Assert.That(combined, Is.EqualTo("sp://RoboClerk/subdir/file.txt"));
        }

        [UnitTestAttribute(
            Identifier = "08AA0272-472E-45D4-9C20-BFFDD4261CD7",
            Purpose = "Combine a local base path with a subdirectory and file name",
            PostCondition = "The result includes the full local path, subdirectory and filename without calling SharePoint")]
        [Test]
        public void Combine_LocalPath_UsesLocalProvider()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);

            // Act
            var combined = smartProvider.Combine(TestingHelpers.ConvertFilePath(@"C:\local"), "subdir", "file.txt");

            // Assert
            Assert.That(combined, Is.EqualTo(TestingHelpers.ConvertFilePath(@"C:\local\subdir\file.txt")));
            mockSharePointProvider.DidNotReceive().Combine(Arg.Any<string[]>());
        }

        [UnitTestAttribute(
            Identifier = "408005B0-BA3F-4A1D-9B94-51088EEC65C8",
            Purpose = "Resolve a SharePoint path when the provider returns a leading slash",
            PostCondition = "GetFullPath preserves the prefix and leading slash in sp:///RoboClerk/test.txt")]
        [Test]
        public void GetFullPath_SharePointPath_PreservesPrefix()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);
            mockSharePointProvider.GetFullPath("RoboClerk/test.txt").Returns("/RoboClerk/test.txt");

            // Act
            var fullPath = smartProvider.GetFullPath("sp://RoboClerk/test.txt");

            // Assert
            Assert.That(fullPath, Is.EqualTo("sp:///RoboClerk/test.txt"));
        }

        [UnitTestAttribute(
            Identifier = "8A8926F4-2348-45F8-8C5B-BA889B94B91E",
            Purpose = "Get the parent directory of a SharePoint file",
            PostCondition = "GetDirectoryName returns sp://RoboClerk/subdir with the SharePoint prefix intact")]
        [Test]
        public void GetDirectoryName_SharePointPath_PreservesPrefix()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);
            mockSharePointProvider.GetDirectoryName("RoboClerk/subdir/file.txt").Returns("RoboClerk/subdir");

            // Act
            var dirName = smartProvider.GetDirectoryName("sp://RoboClerk/subdir/file.txt");

            // Assert
            Assert.That(dirName, Is.EqualTo("sp://RoboClerk/subdir"));
        }

        [UnitTestAttribute(
            Identifier = "FE7DCC14-7C57-4EF3-B015-9FA40ADDE706",
            Purpose = "Extract the file name from a SharePoint path",
            PostCondition = "GetFileName returns only test.txt")]
        [Test]
        public void GetFileName_SharePointPath_ReturnsFilename()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);
            mockSharePointProvider.GetFileName("RoboClerk/test.txt").Returns("test.txt");

            // Act
            var fileName = smartProvider.GetFileName("sp://RoboClerk/test.txt");

            // Assert
            Assert.That(fileName, Is.EqualTo("test.txt"));
        }

        [UnitTestAttribute(
            Identifier = "0AB249C8-EE22-480B-AA97-167E3449B2B1",
            Purpose = "Copy a file between two SharePoint paths with overwriting disabled",
            PostCondition = "SharePoint receives one CopyFile call from source.txt to dest.txt with overwrite set to false")]
        [Test]
        public void CopyFile_SameProvider_UsesNativeCopy()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);

            // Act
            smartProvider.CopyFile("sp://source.txt", "sp://dest.txt", false);

            // Assert
            mockSharePointProvider.Received(1).CopyFile("source.txt", "dest.txt", false);
        }

        [UnitTestAttribute(
            Identifier = "E7EA3DD5-BEE7-4F5A-A57A-540646A6DF27",
            Purpose = "Copy a file from SharePoint to the local file system",
            PostCondition = "The local file contains the exact bytes read once from SharePoint and the source is retained")]
        [Test]
        public void CopyFile_DifferentProviders_ReadsAndWrites()
        {
            smartProvider.RegisterProvider(mockSharePointProvider);
            var destination = TestingHelpers.ConvertFilePath(@"C:\local\dest.bin");
            byte[] expected = [0x00, 0xff, 0x41, 0x80];
            mockSharePointProvider.ReadAllBytes("source.bin").Returns(_ => expected.ToArray());

            smartProvider.CopyFile("sp://source.bin", destination, false);

            mockSharePointProvider.Received(1).ReadAllBytes("source.bin");
            mockSharePointProvider.DidNotReceive().DeleteFile(Arg.Any<string>());
            Assert.That(mockFileSystem.File.ReadAllBytes(destination), Is.EqualTo(expected));
        }

        [UnitTestAttribute(
            Identifier = "02DF62AE-7D41-48A1-8870-A6395BB4844A",
            Purpose = "Move a file between two SharePoint paths with overwriting disabled",
            PostCondition = "SharePoint receives one MoveFile call from source.txt to dest.txt with overwrite set to false")]
        [Test]
        public void MoveFile_SameProvider_UsesNativeMove()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);

            // Act
            smartProvider.MoveFile("sp://source.txt", "sp://dest.txt", false);

            // Assert
            mockSharePointProvider.Received(1).MoveFile("source.txt", "dest.txt", false);
        }

        [UnitTestAttribute(
            Identifier = "6BA7B8EA-5AAA-4301-8A70-A0991B4BD83F",
            Purpose = "Move a file from SharePoint to the local file system",
            PostCondition = "The local file contains the exact bytes read once from SharePoint and the source is deleted once")]
        [Test]
        public void MoveFile_DifferentProviders_CopiesAndDeletes()
        {
            smartProvider.RegisterProvider(mockSharePointProvider);
            var destination = TestingHelpers.ConvertFilePath(@"C:\local\dest.bin");
            byte[] expected = [0x00, 0xff, 0x41, 0x80];
            mockSharePointProvider.ReadAllBytes("source.bin").Returns(_ => expected.ToArray());

            smartProvider.MoveFile("sp://source.bin", destination, false);

            mockSharePointProvider.Received(1).ReadAllBytes("source.bin");
            mockSharePointProvider.Received(1).DeleteFile("source.bin");
            Assert.That(mockFileSystem.File.ReadAllBytes(destination), Is.EqualTo(expected));
        }

        private const string RemoteSource = "sp://source.bin";
        private static readonly byte[] SourceBytes = [0x00, 0xff, 0x41, 0x80];
        private static readonly byte[] DestinationBytes = [0x7f, 0x00, 0x81, 0x02, 0x03];

        private string PrepareExistingDestination()
        {
            smartProvider.RegisterProvider(mockSharePointProvider);
            mockSharePointProvider.ReadAllBytes("source.bin").Returns(_ => SourceBytes.ToArray());
            var destination = TestingHelpers.ConvertFilePath(@"C:\local\dest.bin");
            mockFileSystem.File.WriteAllBytes(destination, DestinationBytes.ToArray());
            return destination;
        }

        [UnitTestAttribute(
            Identifier = "a0b69bea-fd87-4fab-b1ed-ffb228670c06",
            Purpose = "Copy across providers to an existing local file with the default overwrite setting",
            PostCondition = "An IOException identifies the destination and both files are preserved")]
        [Test]
        public void CopyFile_ExistingLocalDestination_RejectsOverwriteByDefault()
        {
            var destination = PrepareExistingDestination();

            var error = Assert.Throws<IOException>(() => smartProvider.CopyFile(RemoteSource, destination));

            Assert.That(error.Message, Does.Contain(destination));
            Assert.That(mockFileSystem.File.ReadAllBytes(destination), Is.EqualTo(DestinationBytes));
            mockSharePointProvider.DidNotReceive().ReadAllBytes(Arg.Any<string>());
            mockSharePointProvider.DidNotReceive().DeleteFile(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "330b0757-ae42-444c-9dca-b36510c68a5e",
            Purpose = "Move across providers to an existing local file with overwrite disabled",
            PostCondition = "An IOException leaves the destination intact and the remote source is never deleted")]
        [Test]
        public void MoveFile_ExistingLocalDestination_RejectsOverwriteAndPreservesSource()
        {
            var destination = PrepareExistingDestination();

            Assert.Throws<IOException>(() => smartProvider.MoveFile(RemoteSource, destination, overwrite: false));

            Assert.That(mockFileSystem.File.ReadAllBytes(destination), Is.EqualTo(DestinationBytes));
            mockSharePointProvider.DidNotReceive().DeleteFile(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "ed54bac4-d6de-45d9-8fc7-29c6ddd2cb6c",
            Purpose = "Copy across providers to an existing local file with overwrite enabled",
            PostCondition = "The destination contains exactly the source bytes and the source is retained")]
        [Test]
        public void CopyFile_OverwriteEnabled_ReplacesOnlyDestination()
        {
            var destination = PrepareExistingDestination();

            smartProvider.CopyFile(RemoteSource, destination, overwrite: true);

            Assert.That(mockFileSystem.File.ReadAllBytes(destination), Is.EqualTo(SourceBytes));
            mockSharePointProvider.DidNotReceive().DeleteFile(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "2af5b061-b20f-40a6-b499-0eadab21aad3",
            Purpose = "Move across providers to an existing local file with overwrite enabled",
            PostCondition = "The destination contains exactly the source bytes and the source is deleted once")]
        [Test]
        public void MoveFile_OverwriteEnabled_ReplacesDestinationAndDeletesSource()
        {
            var destination = PrepareExistingDestination();

            smartProvider.MoveFile(RemoteSource, destination, overwrite: true);

            Assert.That(mockFileSystem.File.ReadAllBytes(destination), Is.EqualTo(SourceBytes));
            mockSharePointProvider.Received(1).DeleteFile("source.bin");
        }

        [UnitTestAttribute(
            Identifier = "31c3bb3d-0c4b-4715-bba5-42db89f5e7bb",
            Purpose = "Move a local file to an existing remote destination without enabling overwrite",
            PostCondition = "The provider checks the path without its prefix, writes nothing and leaves the local file intact")]
        [Test]
        public void MoveFile_ExistingRemoteDestination_PreservesBothFiles()
        {
            smartProvider.RegisterProvider(mockSharePointProvider);
            var source = TestingHelpers.ConvertFilePath(@"C:\local\source.bin");
            mockFileSystem.File.WriteAllBytes(source, SourceBytes.ToArray());
            mockSharePointProvider.FileExists("folder/dest.bin").Returns(true);

            var error = Assert.Throws<IOException>(() => smartProvider.MoveFile(source, "sp://folder/dest.bin"));

            Assert.That(error.Message, Does.Contain("sp://folder/dest.bin"));
            mockSharePointProvider.DidNotReceive().WriteAllBytes(Arg.Any<string>(), Arg.Any<byte[]>());
            mockSharePointProvider.DidNotReceive().OpenWrite(Arg.Any<string>(), Arg.Any<FileMode>());
            Assert.That(mockFileSystem.File.ReadAllBytes(source), Is.EqualTo(SourceBytes));
        }

        [UnitTestAttribute(
            Identifier = "b3cd5231-a64a-496a-9fa1-23044b331ffa",
            Purpose = "Create the destination while a cross-provider move is reading its source",
            PostCondition = "Exclusive creation rejects the move, preserving the newly created file and the source")]
        [Test]
        public void MoveFile_DestinationAppearsDuringRead_PreservesBothFiles()
        {
            smartProvider.RegisterProvider(mockSharePointProvider);
            var destination = TestingHelpers.ConvertFilePath(@"C:\local\dest.bin");
            mockSharePointProvider.ReadAllBytes("source.bin").Returns(_ =>
            {
                mockFileSystem.File.WriteAllBytes(destination, DestinationBytes.ToArray());
                return SourceBytes.ToArray();
            });

            Assert.Throws<IOException>(() => smartProvider.MoveFile(RemoteSource, destination));

            Assert.That(mockFileSystem.File.ReadAllBytes(destination), Is.EqualTo(DestinationBytes));
            mockSharePointProvider.DidNotReceive().DeleteFile(Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "b26b0c7a-76bf-46e4-8ccc-818bb983653f",
            Purpose = "Move a local file to SharePoint when an explicitly allowed replacement fails",
            PostCondition = "The write error reaches the caller and the source file retains all original bytes")]
        [Test]
        public void MoveFile_DestinationWriteFails_PreservesSource()
        {
            smartProvider.RegisterProvider(mockSharePointProvider);
            var source = TestingHelpers.ConvertFilePath(@"C:\local\source.bin");
            byte[] expected = [0x10, 0x00, 0xff, 0x80];
            mockFileSystem.File.WriteAllBytes(source, expected.ToArray());
            var writeError = new IOException("Destination write failed");
            mockSharePointProvider
                .When(provider => provider.WriteAllBytes("dest.bin", Arg.Any<byte[]>()))
                .Do(_ => throw writeError);

            var error = Assert.Throws<IOException>(() => smartProvider.MoveFile(source, "sp://dest.bin", overwrite: true));

            Assert.That(error, Is.SameAs(writeError));
            mockSharePointProvider.Received(1).WriteAllBytes("dest.bin", Arg.Is<byte[]>(bytes => Enumerable.SequenceEqual(bytes, expected)));
            Assert.That(mockFileSystem.File.ReadAllBytes(source), Is.EqualTo(expected));
        }

        [UnitTestAttribute(
            Identifier = "F7EB5BBC-9447-4373-A699-30F77D3EE3AA",
            Purpose = "Request a relative path from a SharePoint directory to a local file",
            PostCondition = "GetRelativePath throws an ArgumentException indicating that the paths use different file providers")]
        [Test]
        public void GetRelativePath_DifferentProviders_ThrowsException()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);

            // Act & Assert
            var ex = Assert.Throws<ArgumentException>(() => 
                smartProvider.GetRelativePath("sp://base", TestingHelpers.ConvertFilePath(@"C:\local\file.txt")));
            Assert.That(ex.Message, Does.Contain("different file providers"));
        }

        [UnitTestAttribute(
            Identifier = "8479AE57-87AD-4648-889A-198CF6B5A765",
            Purpose = "Calculate a relative path between two SharePoint paths",
            PostCondition = "GetRelativePath returns subdir/file.txt without the SharePoint prefix")]
        [Test]
        public void GetRelativePath_SameProvider_ReturnsRelativePath()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);
            mockSharePointProvider.GetRelativePath("RoboClerk", "RoboClerk/subdir/file.txt")
                .Returns("subdir/file.txt");

            // Act
            var relativePath = smartProvider.GetRelativePath("sp://RoboClerk", "sp://RoboClerk/subdir/file.txt");

            // Assert
            Assert.That(relativePath, Is.EqualTo("subdir/file.txt"));
        }

        [UnitTestAttribute(
            Identifier = "A3863D2E-A084-4098-95F9-489863D8FBA2",
            Purpose = "Read a SharePoint file whose path contains a backslash",
            PostCondition = "SharePoint receives one ReadAllText call for RoboClerk/test.txt and the caller receives the file content")]
        [Test]
        public void ReadAllText_BackslashInSharePointPath_Normalized()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);
            mockSharePointProvider.ReadAllText("RoboClerk/test.txt").Returns("content");

            // Act
            var content = smartProvider.ReadAllText(@"sp://RoboClerk\test.txt");

            // Assert
            Assert.That(content, Is.EqualTo("content"));
            mockSharePointProvider.Received(1).ReadAllText("RoboClerk/test.txt");
        }

        [UnitTestAttribute(
            Identifier = "8C717EFC-90EC-4B19-B59B-05C2D59378AD",
            Purpose = "Call ReadAllText with an empty path",
            PostCondition = "ReadAllText throws an ArgumentException")]
        [Test]
        public void ReadAllText_EmptyPath_ThrowsException()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);

            // Act & Assert
            Assert.Throws<ArgumentException>(() => smartProvider.ReadAllText(""));
        }

        [UnitTestAttribute(
            Identifier = "C1E01062-F335-40D7-9688-A3CD1A284622",
            Purpose = "Call ReadAllText with a null path",
            PostCondition = "ReadAllText throws an ArgumentException")]
        [Test]
        public void ReadAllText_NullPath_ThrowsException()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);

            // Act & Assert
            Assert.Throws<ArgumentException>(() => smartProvider.ReadAllText(null));
        }

        [UnitTestAttribute(
            Identifier = "B97310AF-B2A8-4770-AA1B-E7FAB3EE27AC",
            Purpose = "List the immediate subdirectories of a SharePoint directory",
            PostCondition = "GetDirectories returns sp://RoboClerk/dir1 and sp://RoboClerk/dir2 in that order")]
        [Test]
        public void GetDirectories_SharePointPath_PreservesPrefix()
        {
            // Arrange
            smartProvider.RegisterProvider(mockSharePointProvider);
            mockSharePointProvider.GetDirectories("RoboClerk", "*", SearchOption.TopDirectoryOnly)
                .Returns(new[] { "RoboClerk/dir1", "RoboClerk/dir2" });

            // Act
            var dirs = smartProvider.GetDirectories("sp://RoboClerk", "*", SearchOption.TopDirectoryOnly);

            // Assert
            Assert.That(dirs.Length, Is.EqualTo(2));
            Assert.That(dirs[0], Is.EqualTo("sp://RoboClerk/dir1"));
            Assert.That(dirs[1], Is.EqualTo("sp://RoboClerk/dir2"));
        }

        [UnitTestAttribute(
            Identifier = "EB166F86-FC05-49DF-A887-275B2BED8AC0",
            Purpose = "Register SharePoint, Azure and S3 providers and read a file through each prefix",
            PostCondition = "ReadAllText returns the corresponding provider's content for each of the three paths")]
        [Test]
        public void RegisterProvider_MultipleProviders_Success()
        {
            // Arrange
            var azureProvider = Substitute.For<IFileProviderPlugin>();
            azureProvider.GetPathPrefix().Returns("azure://");
            azureProvider.Name.Returns("AzureBlobProvider");
            azureProvider.ReadAllText("container/file.txt").Returns("azure content");

            var s3Provider = Substitute.For<IFileProviderPlugin>();
            s3Provider.GetPathPrefix().Returns("s3://");
            s3Provider.Name.Returns("S3Provider");
            s3Provider.ReadAllText("bucket/file.txt").Returns("s3 content");

            // Act
            smartProvider.RegisterProvider(mockSharePointProvider);
            smartProvider.RegisterProvider(azureProvider);
            smartProvider.RegisterProvider(s3Provider);

            mockSharePointProvider.ReadAllText("sp-file.txt").Returns("sp content");

            // Assert
            Assert.That(smartProvider.ReadAllText("sp://sp-file.txt"), Is.EqualTo("sp content"));
            Assert.That(smartProvider.ReadAllText("azure://container/file.txt"), Is.EqualTo("azure content"));
            Assert.That(smartProvider.ReadAllText("s3://bucket/file.txt"), Is.EqualTo("s3 content"));
        }
    }
}
