using Microsoft.Graph;
using Microsoft.Kiota.Abstractions;
using NSubstitute;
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
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace RoboClerk.Tests;

[TestFixture]
public class TestVersionedFileProvider
{
    private sealed class GraphReadHandler : HttpMessageHandler
    {
        public List<Uri> Calls { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Metadata { get; set; } = """{"id":"item-a","eTag":"rev-1"}""";
        public byte[] Data { get; } = [0, 128, 255];
        public bool WaitForCancellation { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls.Add(request.RequestUri);
            Started.TrySetResult();
            if (WaitForCancellation)
                await Task.Delay(Timeout.Infinite, token);
            if (Status == HttpStatusCode.OK && request.RequestUri.AbsolutePath.EndsWith("/content", StringComparison.Ordinal))
                return new HttpResponseMessage(Status) { Content = new ByteArrayContent(Data) };

            string content = Status == HttpStatusCode.OK
                ? Metadata
                : """{"error":{"code":"failure","message":"Request rejected"}}""";
            return new HttpResponseMessage(Status) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
        }
    }

    private GraphReadHandler graph;
    private HttpClient http;
    private SharePointFileProviderPlugin remote;
    private SmartFileProviderPlugin router;

    [SetUp]
    public void SetUp()
    {
        graph = new GraphReadHandler();
        http = new HttpClient(graph);
        var local = new LocalFileSystemPlugin(new MockFileSystem());
        remote = new SharePointFileProviderPlugin(local, new GraphServiceClient(http));
        remote.SetDriveId("test-drive");
        router = new SmartFileProviderPlugin(local);
        router.RegisterProvider(remote);
    }

    [TearDown]
    public void TearDown()
    {
        remote.Dispose();
        http.Dispose();
    }

    [UnitTestAttribute(
        Identifier = "3e21ef92-8177-44f1-a267-37e186301398",
        Purpose = "Route metadata and content requests to the same normalized SharePoint drive item",
        PostCondition = "The version contains item identity and ETag, metadata excludes content and the file bytes are unchanged")]
    [Test]
    public async Task MetadataAndBytesUseTheSameGraphPath()
    {
        var version = await router.GetVersionAsync(@"SP:///Reports\.\Plan A.docx", CancellationToken.None);
        Assert.That(version, Is.EqualTo("item-a/rev-1"));
        var metadata = graph.Calls.Single();
        const string suffix = "/drives/test-drive/root:/Reports/Plan A.docx:";
        Assert.That(Uri.UnescapeDataString(metadata.AbsolutePath), Does.EndWith(suffix));
        Assert.That(HttpUtility.ParseQueryString(metadata.Query)["$select"].Split(','), Is.EquivalentTo(new[] { "id", "eTag" }));
        var bytes = await remote.ReadBytesAsync(@"Sp:///Reports\.\Plan A.docx", CancellationToken.None);
        Assert.That(bytes, Is.EqualTo(graph.Data));
        Assert.That(Uri.UnescapeDataString(graph.Calls[1].AbsolutePath), Does.EndWith(suffix + "/content"));
        Assert.That(await router.ReadBytesAsync("sp://Reports/Plan A.docx", CancellationToken.None), Is.EqualTo(bytes));
        Assert.That(graph.Calls[2], Is.EqualTo(graph.Calls[1]));
    }

    [UnitTestAttribute(
        Identifier = "c234b7c3-d3a5-42b0-b97a-32463bcd9568",
        Purpose = "Do not reuse a revision across renamed or replaced items sharing an ETag",
        PostCondition = "An item replacement changes the token and incomplete metadata forces byte verification")]
    [Test]
    public async Task IncompleteMetadataForcesByteVerification()
    {
        const string path = "sp://docs/spec.docx";
        var original = await router.GetVersionAsync(path, CancellationToken.None);
        graph.Metadata = """{"id":"replacement","eTag":"rev-1"}""";
        Assert.That(await router.GetVersionAsync(path, CancellationToken.None), Is.Not.EqualTo(original));
        foreach (var metadata in new[] { """{"id":"item-b"}""", """{"eTag":"rev-2"}""", "{}" })
        {
            graph.Metadata = metadata;
            Assert.That(await router.GetVersionAsync(path, CancellationToken.None), Is.Null);
        }
    }

    [UnitTestAttribute(
        Identifier = "c1b90024-5312-4e44-822f-14ae71dc31b1",
        Purpose = "Treat only a confirmed SharePoint 404 as a missing source file",
        PostCondition = "Metadata and downloads report missing files explicitly and preserve forbidden responses as Graph errors")]
    [Test]
    public async Task MissingAndForbiddenRemainDistinct()
    {
        const string path = "sp://docs/spec.docx";
        graph.Status = HttpStatusCode.NotFound;
        await Assert.ThrowsAsync<FileNotFoundException>(() => router.GetVersionAsync(path, CancellationToken.None));
        await Assert.ThrowsAsync<FileNotFoundException>(() => router.ReadBytesAsync(path, CancellationToken.None));
        Assert.Throws<FileNotFoundException>(() => router.ReadAllBytes(path));
        graph.Status = HttpStatusCode.Forbidden;
        var metadata = await Assert.CatchAsync<ApiException>(() => router.GetVersionAsync(path, CancellationToken.None));
        var content = await Assert.CatchAsync<ApiException>(() => router.ReadBytesAsync(path, CancellationToken.None));
        Assert.That(metadata.ResponseStatusCode, Is.EqualTo(403));
        Assert.That(content.ResponseStatusCode, Is.EqualTo(403));
    }

    [UnitTestAttribute(
        Identifier = "17a50e03-059f-4ca0-aab0-595c6689a472",
        Purpose = "Cancel routed requests before the provider starts and an active Graph download in flight",
        PostCondition = "Cancelled requests propagate cancellation and never masquerade as missing documents")]
    [Test]
    public async Task CancellationReachesTheGraphTransport()
    {
        const string path = "sp://reports/plan.docx";
        var cancelled = new CancellationToken(true);
        await Assert.CatchAsync<OperationCanceledException>(async () => await router.GetVersionAsync(path, cancelled));
        await Assert.CatchAsync<OperationCanceledException>(async () => await router.ReadBytesAsync(path, cancelled));
        await Assert.CatchAsync<OperationCanceledException>(() => remote.GetVersionAsync(path, cancelled));
        await Assert.CatchAsync<OperationCanceledException>(() => remote.ReadBytesAsync(path, cancelled));
        Assert.That(graph.Calls, Is.Empty);

        graph.WaitForCancellation = true;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var pending = router.ReadBytesAsync(path, cancellation.Token);
        await graph.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.CatchAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.That(graph.Calls, Has.Count.EqualTo(1));
    }

    [UnitTestAttribute(
        Identifier = "99d35c4e-08bf-4eca-a9e9-0b6daf3d9ce8",
        Purpose = "Route a versionless provider without downloading during the metadata lookup",
        PostCondition = "The caller receives a null token and subsequent bytes use the selected provider and normalized path")]
    [Test]
    public async Task LegacyProviderUsesByteFallback()
    {
        var legacy = Substitute.For<IFileProviderPlugin>();
        legacy.GetPathPrefix().Returns("plain://");
        legacy.ReadAllBytes("folder/legacy.docx").Returns(graph.Data);
        router.RegisterProvider(legacy);
        const string path = @"PLAIN://folder\legacy.docx";
        Assert.That(await router.GetVersionAsync(path, CancellationToken.None), Is.Null);
        legacy.DidNotReceive().ReadAllBytes(Arg.Any<string>());
        Assert.That(await router.ReadBytesAsync(path, CancellationToken.None), Is.EqualTo(graph.Data));
        legacy.Received(1).ReadAllBytes("folder/legacy.docx");
        Assert.That(graph.Calls, Is.Empty);
    }
}
