using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.DocxSupport;
using RoboClerk.Server.Configuration;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services;
using RoboClerk.Server.Services.Documents;
using RoboClerk.Server.Services.Projects;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static RoboClerk.Tests.Server.ProjectConfigurationTestData;
using static RoboClerk.Tests.Server.WordDocumentTestData;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    public class TestProjectSessions
    {
        private const string Id = "project-1";
        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);
        private readonly LoadProjectRequest request = new()
        {
            ProjectPath = "sp://testsite/project",
            ProjectIdentifier = Id,
            SPDriveId = "drive1"
        };

        private ServiceProvider host;
        private IProjectManager manager;
        private IProjectServiceProviderFactory factory;
        private IFileProviderPlugin files;
        private List<IServiceProvider> versions;

        [SetUp]
        public void Setup()
        {
            var fileSystem = new MockFileSystem();
            var configuration = CreateBaseConfiguration(fileSystem);
            var realFactory = new ProjectServiceProviderFactory(configuration, Substitute.For<IPluginLoader>(), fileSystem);
            versions = new List<IServiceProvider>();
            files = CreateFiles();
            factory = Substitute.For<IProjectServiceProviderFactory>();
            factory.CreateSharePointFileProvider(request).Returns(files);
            factory.Create(Arg.Any<IFileProviderPlugin>(), Arg.Any<IConfiguration>(), Arg.Any<string>())
                .Returns(call =>
                {
                    var provider = realFactory.Create(call.Arg<IFileProviderPlugin>(), call.Arg<IConfiguration>(), call.Arg<string>());
                    versions.Add(provider);
                    return provider;
                });

            host = new ServiceCollection()
                .AddRoboClerkServer(new ServerConfiguration(), configuration)
                .Replace(ServiceDescriptor.Singleton(factory))
                .BuildServiceProvider();
            manager = host.GetRequiredService<IProjectManager>();
        }

        [TearDown]
        public void TearDown() => host.Dispose();

        private static IFileProviderPlugin CreateFiles()
        {
            var provider = Substitute.For<IFileProviderPlugin, IDisposable>();
            provider.GetPathPrefix().Returns("sp://");
            provider.Combine(Arg.Any<string[]>()).Returns(call => string.Join("/", call.Arg<string[]>()));
            provider.FileExists(Arg.Any<string>()).Returns(true);
            provider.ReadAllText(Arg.Any<string>()).Returns(GetValidProjectConfig());
            provider.ReadAllBytes(Arg.Is<string>(path => path.EndsWith(".docx"))).Returns(CreateValidDocx());
            return provider;
        }

        private async Task LoadProject()
        {
            var loaded = await manager.LoadProjectAsync(request);
            Assert.That(loaded.Success, Is.True, loaded.Error);
        }

        private static void AssertDisposed(IServiceProvider provider) =>
            Assert.Throws<ObjectDisposedException>(() => provider.GetService(typeof(IConfiguration)));

        private static DocxDocument GetDocument(IServiceProvider provider)
        {
            var config = TemplateService.GetDocxDocuments(provider.GetRequiredService<IConfiguration>()).Single();
            return provider.GetRequiredService<DocumentProcessingService>().GetOrLoad(config);
        }

        [UnitTestAttribute(
            Identifier = "61d09989-9a8d-4c4d-972d-e0abacb8a2ff",
            Purpose = "Release an unfinished initial load twice with another load waiting for it",
            PostCondition = "Neither caller can access a partial project, the plugin closes once and a retry can acquire the ID")]
        [Test]
        public async Task UnpublishedLease_RepeatedRelease_RejectsWaitersAndAllowsRetry()
        {
            using var store = new ProjectSessionStore();
            var first = await store.AcquireForLoadAsync(Id, request.SPDriveId, request.ProjectPath, explicitId: true);
            first.OwnSharePointProvider(files);
            var waiting = store.AcquireForLoadAsync(Id, request.SPDriveId, request.ProjectPath, explicitId: true);
            Assert.Throws<ArgumentException>(() => _ = first.Project);

            first.Dispose();
            first.Dispose();

            await Assert.ThrowsAsync<ArgumentException>(() => waiting.WaitAsync(timeout));
            ((IDisposable)files).Received(1).Dispose();
            using var retry = await store.AcquireForLoadAsync(Id, request.SPDriveId, request.ProjectPath, explicitId: true).WaitAsync(timeout);
            Assert.That(retry.IsActive, Is.True);
            Assert.That(retry.IsLoaded, Is.False);
        }

        [UnitTestAttribute(
            Identifier = "29427a87-bebb-494c-9634-00c057c318a8",
            Purpose = "Request the same project twice while the first load is reading a template",
            PostCondition = "One provider is built and both callers receive the completed project with independent document lists")]
        [Test]
        public async Task LoadProjectAsync_OverlappingRequests_SharesInitialization()
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var resume = new ManualResetEventSlim();
            var template = CreateValidDocx();
            files.ReadAllBytes(Arg.Is<string>(path => path.EndsWith(".docx"))).Returns(_ =>
            {
                started.TrySetResult();
                if (!resume.Wait(timeout))
                    throw new TimeoutException();
                return template;
            });

            var first = Task.Run(() => manager.LoadProjectAsync(request));
            Task<ProjectLoadResult> second;
            try
            {
                await started.Task.WaitAsync(timeout);
                Assert.That(manager.ValidateProjectForWordAddInAsync(Id, request), Is.False);
                await Assert.ThrowsAsync<ArgumentException>(() => manager.GetConfigurationValuesAsync(Id).WaitAsync(timeout));
                second = manager.LoadProjectAsync(request);
                Assert.That(second.IsCompleted, Is.False);
            }
            finally
            {
                resume.Set();
            }

            var results = await Task.WhenAll(first, second).WaitAsync(timeout);
            Assert.That(results[0].Success && results[1].Success, Is.True);
            Assert.That(results[1].Documents, Is.EqualTo(results[0].Documents));
            Assert.That(results[1].Documents, Is.Not.SameAs(results[0].Documents));
            Assert.That(versions, Has.Count.EqualTo(1));
            factory.Received(1).CreateSharePointFileProvider(request);
            files.Received(1).ReadAllBytes(Arg.Is<string>(path => path.EndsWith(".docx")));
        }

        [UnitTestAttribute(
            Identifier = "8257b023-19a8-4e39-b89d-01d9204eb6fd",
            Purpose = "Refresh a loaded project and then unload it twice",
            PostCondition = "Refresh releases only the old services and final unload releases the replacement and shared SharePoint plugin once")]
        [Test]
        public async Task RefreshAndUnload_DisposeVersionsAndSharedPluginAtTheirOwnBoundaries()
        {
            await LoadProject();
            var original = GetDocument(versions[0]);
            var refresh = await manager.RefreshProjectDocumentsAsync(Id, processTags: false);

            Assert.That(refresh.Success, Is.True, refresh.Error);
            AssertDisposed(versions[0]);
            Assert.Throws<ObjectDisposedException>(() => original.ToText());
            var replacement = GetDocument(versions[1]);
            Assert.That(replacement.ToText(), Is.EqualTo("Test"));
            Assert.That(versions[1].GetRequiredService<IConfiguration>().ProjectID, Is.EqualTo(Id));
            ((IDisposable)files).DidNotReceive().Dispose();

            await manager.UnloadProjectAsync(Id);
            await manager.UnloadProjectAsync(Id);
            AssertDisposed(versions[1]);
            Assert.Throws<ObjectDisposedException>(() => replacement.ToText());
            ((IDisposable)files).Received(1).Dispose();
        }

        [UnitTestAttribute(
            Identifier = "226132a9-a3be-453d-af42-493e18bb7d30",
            Purpose = "Handle a configuration read failure when the SharePoint plugin also throws during cleanup",
            PostCondition = "The original read error is reported and the project is never published")]
        [Test]
        public async Task LoadProjectAsync_CleanupFails_PreservesConfigurationError()
        {
            files.ReadAllText(Arg.Any<string>()).Returns(_ => throw new IOException("Read failed"));
            ((IDisposable)files).When(plugin => plugin.Dispose()).Do(_ => throw new IOException("Dispose failed"));

            var result = await manager.LoadProjectAsync(request);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("Unable to read project config file"));
            Assert.That(result.Error, Does.Not.Contain("Dispose failed"));
            Assert.That(versions, Is.Empty);
            Assert.That(manager.ValidateProjectForWordAddInAsync(Id, request), Is.False);
            ((IDisposable)files).Received(1).Dispose();
        }

        [UnitTestAttribute(
            Identifier = "2f63b711-dbdd-4a1c-9f0d-59047d6e914c",
            Purpose = "Fail document service construction after the replacement provider has been created",
            PostCondition = "The failed provider is disposed and the original document and plugin remain usable")]
        [Test]
        public async Task RefreshProjectDocumentsAsync_InitializationFails_KeepsCurrentVersion()
        {
            await LoadProject();
            var original = GetDocument(versions[0]);
            var broken = Substitute.For<IServiceProvider, IDisposable>();
            broken.GetService(typeof(DocumentProcessingService)).Returns(_ => throw new InvalidOperationException("No documents"));
            factory.Create(Arg.Any<IFileProviderPlugin>(), Arg.Any<IConfiguration>(), Arg.Any<string>()).Returns(broken);

            var refresh = await manager.RefreshProjectDocumentsAsync(Id, processTags: true);

            Assert.That(refresh.Success, Is.False);
            Assert.That(refresh.Error, Does.Contain("No documents"));
            ((IDisposable)broken).Received(1).Dispose();
            ((IDisposable)files).DidNotReceive().Dispose();
            Assert.That(original.ToText(), Is.EqualTo("Test"));
            Assert.That((await manager.GetConfigurationValuesAsync(Id))["CompanyName"], Is.EqualTo("Acme Inc."));
        }

        [UnitTestAttribute(
            Identifier = "f6a8d150-aaec-4cd5-9bb9-5e56812a6c1d",
            Purpose = "Fail template initialization after the service provider has been created",
            PostCondition = "Both the partial provider and its SharePoint plugin are released and no project is published")]
        [Test]
        public async Task LoadProjectAsync_TemplateReadFails_ReleasesPartialProject()
        {
            files.ReadAllBytes(Arg.Is<string>(path => path.EndsWith(".docx"))).Returns(_ => throw new IOException("Template offline"));

            var result = await manager.LoadProjectAsync(request);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("Template offline"));
            Assert.That(manager.ValidateProjectForWordAddInAsync(Id, request), Is.False);
            AssertDisposed(versions[0]);
            ((IDisposable)files).Received(1).Dispose();
        }

        [UnitTestAttribute(
            Identifier = "f1f5bcb9-b853-4544-a7d6-bdeb5344f7d1",
            Purpose = "Unload a project while its first template is being read",
            PostCondition = "The completed load cannot republish the removed project and releases its resources")]
        [Test]
        public async Task LoadProjectAsync_UnloadedDuringRead_DiscardsCandidate()
        {
            Task unload = null;
            files.ReadAllBytes(Arg.Is<string>(path => path.EndsWith(".docx"))).Returns(_ =>
            {
                unload = manager.UnloadProjectAsync(Id);
                return CreateValidDocx();
            });

            var result = await manager.LoadProjectAsync(request);

            await unload.WaitAsync(timeout);
            Assert.That(result.Success, Is.False);
            Assert.That(manager.ValidateProjectForWordAddInAsync(Id, request), Is.False);
            AssertDisposed(versions[0]);
            ((IDisposable)files).Received(1).Dispose();
        }

        [UnitTestAttribute(
            Identifier = "043bf7eb-c99e-4be8-b1c9-3cb87c638f58",
            Purpose = "Unload a project while a replacement provider is reading its templates",
            PostCondition = "Neither provider survives the reload and the session remains unloaded")]
        [Test]
        public async Task RefreshProjectDocumentsAsync_UnloadedDuringRead_ReleasesBothVersions()
        {
            await LoadProject();
            Task unload = null;
            files.ReadAllBytes(Arg.Is<string>(path => path.EndsWith(".docx"))).Returns(_ =>
            {
                unload = manager.UnloadProjectAsync(Id);
                return CreateValidDocx();
            });

            var result = await manager.RefreshProjectDocumentsAsync(Id, processTags: false);

            await unload.WaitAsync(timeout);
            Assert.That(result.Success, Is.False);
            Assert.That(manager.ValidateProjectForWordAddInAsync(Id, request), Is.False);
            AssertDisposed(versions[0]);
            AssertDisposed(versions[1]);
            ((IDisposable)files).Received(1).Dispose();
        }

        [UnitTestAttribute(
            Identifier = "35d62a90-607d-4642-8715-55baadf64cb3",
            Purpose = "Fail a pending template download while a configuration read waits for the same project",
            PostCondition = "The download reports its original error and the queued read resumes against the same loaded project")]
        [Test]
        public async Task GetTemplateFileContentAsync_DownloadFails_ReleasesWaitingRequest()
        {
            await LoadProject();
            var read = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            files.ReadAllBytesAsync(Arg.Any<string>()).Returns(read.Task);
            var download = manager.GetTemplateFileContentAsync(Id, "template.docx");
            var queued = manager.GetConfigurationValuesAsync(Id);
            var failure = new IOException("Download failed");
            try
            {
                Assert.That(queued.IsCompleted, Is.False);
            }
            finally
            {
                read.TrySetException(failure);
            }

            var error = await Assert.ThrowsAsync<IOException>(() => download.WaitAsync(timeout));
            Assert.That(error, Is.SameAs(failure));
            Assert.That((await queued.WaitAsync(timeout))["CompanyName"], Is.EqualTo("Acme Inc."));
            Assert.That(versions, Has.Count.EqualTo(1));
        }

        [UnitTestAttribute(
            Identifier = "79aaae4d-5b74-42e5-89bf-e6916744324f",
            Purpose = "Unload a project with a template download in progress and another request waiting",
            PostCondition = "Queued requests are rejected immediately and resources stay usable until the download finishes")]
        [Test]
        public async Task UnloadProjectAsync_DownloadInProgress_DefersCleanupAndRejectsQueuedRequests()
        {
            await LoadProject();
            var read = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            files.ReadAllBytesAsync(Arg.Any<string>()).Returns(read.Task);
            var download = manager.GetTemplateFileContentAsync(Id, "template.docx");
            var queued = manager.GetConfigurationValuesAsync(Id);
            try
            {
                Assert.That(queued.IsCompleted, Is.False);
                Assert.That(manager.ValidateProjectForWordAddInAsync(Id, request), Is.True);
                await manager.UnloadProjectAsync(Id).WaitAsync(timeout);
                await Assert.ThrowsAsync<ArgumentException>(() => queued.WaitAsync(timeout));
                Assert.That(manager.ValidateProjectForWordAddInAsync(Id, request), Is.False);
                Assert.That(versions[0].GetRequiredService<IConfiguration>().ProjectID, Is.EqualTo(Id));
                ((IDisposable)files).DidNotReceive().Dispose();
            }
            finally
            {
                read.TrySetResult([1, 2]);
            }

            Assert.That(await download.WaitAsync(timeout), Is.EqualTo(new byte[] { 1, 2 }));
            AssertDisposed(versions[0]);
            ((IDisposable)files).Received(1).Dispose();
        }

        [UnitTestAttribute(
            Identifier = "6a0a6e45-d0de-46b0-996e-cf6b90d7df0d",
            Purpose = "Stop the host with an idle project and a second project downloading a template",
            PostCondition = "Idle services close immediately and the active project closes after its request completes")]
        [Test]
        public async Task HostShutdown_ReleasesAllSessionsWhenTheirRequestsFinish()
        {
            await LoadProject();
            var other = request with { ProjectIdentifier = "project-2", SPDriveId = "drive2" };
            var otherFiles = CreateFiles();
            factory.CreateSharePointFileProvider(other).Returns(otherFiles);
            var loaded = await manager.LoadProjectAsync(other);
            Assert.That(loaded.Success, Is.True, loaded.Error);
            var read = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            files.ReadAllBytesAsync(Arg.Any<string>()).Returns(read.Task);
            var download = manager.GetTemplateFileContentAsync(Id, "template.docx");

            try
            {
                host.Dispose();
                AssertDisposed(versions[1]);
                ((IDisposable)otherFiles).Received(1).Dispose();
                ((IDisposable)files).DidNotReceive().Dispose();
                Assert.That(manager.ValidateProjectForWordAddInAsync(Id, request), Is.False);
                await Assert.ThrowsAsync<ObjectDisposedException>(() => manager.GetConfigurationValuesAsync(Id));
            }
            finally
            {
                read.TrySetResult([]);
            }

            await download.WaitAsync(timeout);
            AssertDisposed(versions[0]);
            ((IDisposable)files).Received(1).Dispose();
        }
    }
}
