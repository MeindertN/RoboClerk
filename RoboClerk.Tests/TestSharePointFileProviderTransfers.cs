using Microsoft.Graph;
using NUnit.Framework;
using RoboClerk.Core.FileProviders;
using RoboClerk.SharePointFileProvider;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace RoboClerk.Tests
{
    [TestFixture]
    internal class TestSharePointFileProviderTransfers
    {
        private static readonly string Source = TestingHelpers.ConvertFilePath(@"C:\local\source.bin");
        private const string Destination = "sp://reports/target.bin";

        [UnitTestAttribute(
            Identifier = "a28a4e58-b7e4-49c4-a621-ce92a4b4b4db",
            Purpose = "Move a local file to a new SharePoint path with the default overwrite setting",
            PostCondition = "One create-only upload sends the original bytes to the requested path and the local file is removed")]
        [Test]
        public void MoveFile_NewSharePointDestination_UploadsOnceAndDeletesSource()
        {
            byte[] expected = [0x00, 0x80, 0xff];
            var files = new MockFileSystem();
            files.AddFile(Source, new MockFileData(expected.ToArray()));
            var handler = new GraphHandler { UploadStatus = HttpStatusCode.Created };

            MoveToSharePoint(files, handler);

            var upload = handler.Uploads.Single();
            Assert.That(upload.Method, Is.EqualTo(HttpMethod.Put));
            Assert.That(Uri.UnescapeDataString(upload.Uri.AbsolutePath), Does.EndWith("/drives/test-drive/root:/reports/target.bin:/content"));
            Assert.That(HttpUtility.ParseQueryString(upload.Uri.Query)["@microsoft.graph.conflictBehavior"], Is.EqualTo("fail"));
            Assert.That(upload.Body, Is.EqualTo(expected));
            Assert.That(files.FileExists(Source), Is.False);
        }

        [UnitTestAttribute(
            Identifier = "59fd2b09-c810-4803-bfa6-2e344f5b2bac",
            Purpose = "Move a file when SharePoint returns no confirmation of the uploaded item",
            PostCondition = "The move reports an I/O error and preserves the original local file")]
        [Test]
        public void MoveFile_SharePointUploadUnconfirmed_PreservesSource()
        {
            byte[] expected = [0x00, 0x80, 0xff];
            var files = new MockFileSystem();
            files.AddFile(Source, new MockFileData(expected.ToArray()));
            var handler = new GraphHandler { UploadStatus = HttpStatusCode.NoContent };

            var error = Assert.Throws<IOException>(() => MoveToSharePoint(files, handler));

            Assert.That(error.Message, Does.Contain("did not confirm the upload"));
            Assert.That(handler.Uploads.Single().Body, Is.EqualTo(expected));
            Assert.That(files.File.ReadAllBytes(Source), Is.EqualTo(expected));
        }

        [UnitTestAttribute(
            Identifier = "2122c382-9549-413f-a6f1-4520226385e0",
            Purpose = "Move a small file to SharePoint when another writer creates the destination after the existence check",
            PostCondition = "The upload requests conflict rejection, the caller receives an I/O error and the original file is intact")]
        [Test]
        public void MoveFile_SharePointPutConflict_PreservesSource()
        {
            byte[] expected = [0x00, 0x80, 0xff];
            var files = new MockFileSystem();
            files.AddFile(Source, new MockFileData(expected.ToArray()));
            var handler = new GraphHandler();

            Assert.Throws<IOException>(() => MoveToSharePoint(files, handler));

            var upload = handler.Uploads.Single();
            Assert.That(upload.Method, Is.EqualTo(HttpMethod.Put));
            Assert.That(HttpUtility.ParseQueryString(upload.Uri.Query)["@microsoft.graph.conflictBehavior"], Is.EqualTo("fail"));
            Assert.That(upload.Body, Is.EqualTo(expected));
            Assert.That(files.File.ReadAllBytes(Source), Is.EqualTo(expected));
        }

        [UnitTestAttribute(
            Identifier = "8030a2a7-1f88-4aca-9c29-f48c15f09d89",
            Purpose = "Move a large file to SharePoint when upload session creation detects an existing destination",
            PostCondition = "The session requests conflict rejection, the caller receives an I/O error and the source remains intact")]
        [Test]
        public void MoveFile_SharePointUploadSessionConflict_PreservesSource()
        {
            var files = new MockFileSystem();
            var expected = new byte[4 * 1024 * 1024];
            expected[^1] = 0xff;
            files.AddFile(Source, new MockFileData(expected.ToArray()));
            var handler = new GraphHandler();

            Assert.Throws<IOException>(() => MoveToSharePoint(files, handler));

            var upload = handler.Uploads.Single();
            Assert.That(upload.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(upload.Uri.AbsolutePath, Does.EndWith("/createUploadSession"));
            using var body = JsonDocument.Parse(upload.Body);
            var item = body.RootElement.GetProperty("item");
            Assert.That(item.GetProperty("@microsoft.graph.conflictBehavior").GetString(), Is.EqualTo("fail"));
            Assert.That(files.File.ReadAllBytes(Source), Is.EqualTo(expected));
        }

        [UnitTestAttribute(
            Identifier = "a0ff4c4b-928d-4849-b4ab-c8506be4b372",
            Purpose = "Move a file over an existing SharePoint item with overwrite explicitly enabled",
            PostCondition = "SharePoint receives the source bytes and the local file is removed after upload succeeds")]
        [Test]
        public void MoveFile_SharePointOverwriteEnabled_ReplacesDestination()
        {
            byte[] expected = [0x00, 0x80, 0xff];
            var files = new MockFileSystem();
            files.AddFile(Source, new MockFileData(expected.ToArray()));
            var handler = new GraphHandler { DestinationExists = true, UploadStatus = HttpStatusCode.OK };

            MoveToSharePoint(files, handler, overwrite: true);

            var upload = handler.Uploads.Single();
            Assert.That(upload.Method, Is.EqualTo(HttpMethod.Put));
            Assert.That(HttpUtility.ParseQueryString(upload.Uri.Query)["@microsoft.graph.conflictBehavior"], Is.Null.Or.EqualTo("replace"));
            Assert.That(upload.Body, Is.EqualTo(expected));
            Assert.That(files.FileExists(Source), Is.False);
        }

        private static void MoveToSharePoint(MockFileSystem files, GraphHandler handler, bool overwrite = false)
        {
            using var http = new HttpClient(handler);
            var local = new LocalFileSystemPlugin(files);
            using var sharePoint = new SharePointFileProviderPlugin(local, new GraphServiceClient(http));
            sharePoint.SetDriveId("test-drive");
            var router = new SmartFileProviderPlugin(local);
            router.RegisterProvider(sharePoint);
            router.MoveFile(Source, Destination, overwrite);
        }

        private sealed class GraphHandler : HttpMessageHandler
        {
            public bool DestinationExists { get; init; }
            public HttpStatusCode UploadStatus { get; init; } = HttpStatusCode.Conflict;
            public List<(HttpMethod Method, Uri Uri, byte[] Body)> Uploads { get; } = [];

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (request.Method == HttpMethod.Get)
                    return DestinationExists
                        ? Json(HttpStatusCode.OK, """{"id":"existing"}""")
                        : Json(HttpStatusCode.NotFound, """{"error":{"code":"itemNotFound"}}""");

                Uploads.Add((request.Method, request.RequestUri, await request.Content.ReadAsByteArrayAsync(cancellationToken)));
                return UploadStatus switch
                {
                    HttpStatusCode.Conflict => Json(UploadStatus, """{"error":{"code":"nameAlreadyExists","message":"Destination already exists"}}"""),
                    HttpStatusCode.NoContent => new HttpResponseMessage(UploadStatus),
                    _ => Json(UploadStatus, """{"id":"uploaded"}""")
                };
            }

            private static HttpResponseMessage Json(HttpStatusCode status, string content) =>
                new(status) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
        }
    }
}
