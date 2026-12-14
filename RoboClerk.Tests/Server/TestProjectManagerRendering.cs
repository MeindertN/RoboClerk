using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.Core.Calculations;
using RoboClerk.Core.Configuration;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Documents;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using static RoboClerk.Tests.Server.ProjectConfigurationTestData;
using static RoboClerk.Tests.Server.WordDocumentTestData;

namespace RoboClerk.Tests.Server;

public partial class TestProjectManager
{
    [Test]
    [UnitTestAttribute(Identifier = "4ca7dc16-a874-49a5-821a-4f4b5b1daef8",
        Purpose = "Round-trip picker wire identifiers through the server using a trace, reference, property and count.",
        PostCondition = "Display labels stay separate from runnable names and the operations resolve without accidental aliases.")]
    public async Task WordMetadata_ProducesRunnableBatchDefinitions()
    {
        var loaded = await LoadRequirements();
        var metadata = await projectManager.GetContentCreatorMetadataAsync(projectId);
        var tags = metadata.SelectMany(group => group.Tags).ToArray();
        string Definition(string source, string name, string parameters)
        {
            var tag = tags.Single(t => t.WireSource == source && t.WireName == name);
            return $"{tag.WireSource}:{tag.WireName}({parameters})";
        }
        var list = tags.Single(t => t.WireSource == "SLMS" && t.WireName == "SystemRequirement");
        Assert.That(list.Aliases, Does.Contain("SR"));
        var company = tags.Single(t => t.WireSource == "Config" && t.TagID == "CompanyName");
        Assert.That(company.WireName, Is.EqualTo("ConfigurationValue"));
        var result = await Calculate(Batch(loaded,
            new("body/1", Definition("Ref", "Doc1", "Title=true")),
            new("body/2", Definition("Trace", "SystemRequirement", "ID=21")),
            new("body/3", Definition("Document", "Title", "")),
            new("body/4", Definition("Document", "CountEntities", "entity=SR"))));
        AssertComplete(result);
        Assert.That(result.Results.Select(r => r.Content), Is.EqualTo(new[] { "Test Document", "(21)", "Test Document", "0" }));
    }

    private const string SavedPath = templateDirectory + "/template.docx";
    private const string Property = "Config:ConfigurationValue(key=CompanyName)";
    private const string FirstTrace = "Trace:SystemRequirement(ID=21)";
    private const string NextTrace = "Trace:SystemRequirement(ID=22)";
    private const string WithTwoDocuments = """

        [Document.Doc2]
        identifier = "Doc2"
        title = "Second document"
        abbreviation = "SD"
        template = "second.docx"
        """;

    private static DocumentRenderRequest Batch(ProjectLoadResult project, params WordControlInput[] controls) => new()
    {
        RequestId = "r1", SnapshotId = "s1", ProjectRevision = project.ProjectRevision,
        RoboClerkId = "Doc1", DocumentPath = "sp://" + SavedPath, Controls = controls
    };

    private Task<DocumentRenderResult> Calculate(DocumentRenderRequest request, CancellationToken token = default) =>
        projectManager.RenderDocumentAsync(projectId, request, token);

    private static void AssertComplete(DocumentRenderResult result) =>
        Assert.That(result.Complete, Is.True, string.Join(Environment.NewLine, result.Diagnostics));

    private Task<ProjectLoadResult> LoadRequirements(params IDataSourcePlugin[] replacements)
    {
        var plugin = Substitute.For<IDataSourcePlugin>();
        plugin.GetSystemRequirements().Returns(new[]
        {
            new RequirementItem(RequirementType.SystemRequirement) { ItemID = "21", ItemTitle = "First" },
            new RequirementItem(RequirementType.SystemRequirement) { ItemID = "22", ItemTitle = "Second" }
        });
        mockPluginLoader.LoadByName<IDataSourcePlugin>(
            Arg.Any<string>(), "TestSource", Arg.Any<Action<IServiceCollection>>()).Returns(plugin, replacements);
        return LoadTestProject(GetValidProjectConfig().Replace("DataSourcePlugin = []", "DataSourcePlugin = [\"TestSource\"]"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "7a6ca029-7f92-478d-8f8a-a6b84562eec1",
        Purpose = "Refresh the seven example trace controls and then refresh only one corrected trace.",
        PostCondition = "Five errors carry the right IDs and owners, and the second response covers only the selected control.")]
    public async Task RenderDocumentAsync_TraceIssues_IdentifyFailedControlsAndReportCoverage()
    {
        var plugin = Substitute.For<IDataSourcePlugin>();
        plugin.GetSystemRequirements().Returns(new[]
        {
            new RequirementItem(RequirementType.SystemRequirement) { ItemID = "2" }
        });
        plugin.GetSoftwareRequirements().Returns(new[]
        {
            new RequirementItem(RequirementType.SoftwareRequirement) { ItemID = "3" },
            new RequirementItem(RequirementType.SoftwareRequirement) { ItemID = "4" }
        });
        mockPluginLoader.LoadByName<IDataSourcePlugin>(Arg.Any<string>(), "TestSource",
            Arg.Any<Action<IServiceCollection>>()).Returns(plugin);
        var config = GetValidProjectConfig().Replace("DataSourcePlugin = []", "DataSourcePlugin = [\"TestSource\"]")
            .Replace("abbreviation = \"SR\"", "abbreviation = \"SYS\"");
        var loaded = await LoadTestProject(config);
        var request = Batch(loaded,
            new("body/1", "Trace:SWR(id=10)"), new("body/2", "Trace:SWR(Id=1234321)"),
            new("body/3", "Trace:SWR(id=12)"), new("body/4", "Trace:SWR(id=3)"),
            new("body/5", "Trace:SR(id=4)"), new("body/6", "Trace:SYS(id=2)"),
            new("body/7", "Trace:SWR(id=89)"));
        var preview = await Calculate(request);
        Assert.That(preview.Complete, Is.False);
        Assert.That(preview.CheckedKeys, Is.EqualTo(request.Controls.Select(c => c.Key)));
        Assert.That(preview.IssuesTruncated, Is.False);
        var failed = preview.Results.Where(r => r.Action == "error").ToArray();
        Assert.That(failed.Select(r => r.Key), Is.EqualTo(new[] { "body/1", "body/2", "body/3", "body/5", "body/7" }));
        Assert.That(failed.Select(r => r.Issues.Single().TargetId), Is.EqualTo(new[] { "10", "1234321", "12", "4", "89" }));
        Assert.That(failed.All(r => r.Diagnostics?.Count > 0 && r.Issues[0].Severity == "error"), Is.True);
        Assert.That(failed[3].Issues.Single().Code, Is.EqualTo("trace.unknownType"));
        Assert.That(failed[3].Issues.Single().Remedy, Does.Contain("Trace:SWR(id=4)"));
        Assert.That(preview.Results.Where(r => r.Action == "replace").SelectMany(r => r.Issues), Is.Empty);
        var json = JsonSerializer.SerializeToElement(preview, JsonSerializerOptions.Web);
        Assert.That(json.GetProperty("checkedKeys").GetArrayLength(), Is.EqualTo(7));
        Assert.That(json.GetProperty("results")[0].GetProperty("issues")[0].GetProperty("targetId").GetString(), Is.EqualTo("10"));

        var corrected = request.Controls.Select(c => c.Key == "body/5" ? c with { Tag = "Trace:SWR(id=4)" } : c).ToArray();
        var single = await Calculate(request with { Selected = ["body/5"], Controls = corrected });
        AssertComplete(single);
        Assert.That(single.CheckedKeys, Is.EqualTo(new[] { "body/5" }));
        Assert.That(single.Results.Single().Issues, Is.Empty);
    }

    [Test]
    [UnitTestAttribute(Identifier = "ccfb11bf-8f2d-4fe8-91cd-be61949fc061",
        Purpose = "Limit authoring feedback across multiple controls in one response.",
        PostCondition = "The issue budget preserves each fitting prefix, signals truncation and resets for the next response.")]
    public void PreviewIssues_BoundedAcrossControls()
    {
        var issue = new TagIssue("sample.warning", "warning", "Warning", "Example", "Review the tag.");
        var budget = new DocumentRenderService.PreviewIssueBudget(long.MaxValue);
        Assert.That(budget.Take(Enumerable.Repeat(issue, 999).ToArray()).Count, Is.EqualTo(999));
        Assert.That(budget.Truncated, Is.False);
        Assert.That(budget.Take([issue, issue]).Count, Is.EqualTo(1));
        Assert.That(budget.Truncated, Is.True);
        var small = new DocumentRenderService.PreviewIssueBudget(1);
        Assert.That(small.Take([issue]), Is.Empty);
        Assert.That(small.Truncated, Is.True);
    }

    [Test]
    [UnitTestAttribute(Identifier = "a4dc9e82-53f3-4bb6-ad63-24d1d62c25c0",
        Purpose = "Retarget and remove the same saved Word control while a coauthor previews another definition.",
        PostCondition = "Saved evidence is replaced on each change and remains independent of every live preview.")]
    public async Task RenderDocumentAsync_RetargetAndDelete_ReplacesSavedEvidence()
    {
        var loaded = await LoadRequirements();
        var original = Batch(loaded, new WordControlInput("body/7", FirstTrace));
        var saved = original with { Mode = "saved" };
        mockSharePointProvider.ReadAllBytes(SavedPath).Returns(CreateValidDocx(CreateControl(FirstTrace, "", 7)));
        var first = await Calculate(saved);
        AssertComplete(first);
        Assert.That(first.CheckedKeys, Is.Empty);
        Assert.That(first.Results.SelectMany(r => r.Issues), Is.Empty);
        Assert.That(first.MatchesSaved, Is.True);
        Assert.That(first.Evidence.Single().SourceId, Is.EqualTo("21"));
        var preview = await Calculate(Batch(loaded, new WordControlInput("body/7", NextTrace)));
        AssertComplete(preview);
        Assert.That(preview.Evidence, Is.Empty);
        var same = await Calculate(saved);
        Assert.That(same.Evidence.Single().SourceId, Is.EqualTo("21"));

        mockSharePointProvider.ReadAllBytes(SavedPath).Returns(CreateValidDocx(CreateControl(NextTrace, "", 7)));
        var changed = await Calculate(saved);
        AssertComplete(changed);
        Assert.That(changed.MatchesSaved, Is.False);
        Assert.That(changed.InputFingerprint, Is.Not.EqualTo(first.InputFingerprint));
        var fact = changed.Evidence.Single();
        Assert.That((fact.SourceId, fact.TargetId, fact.ControlKey), Is.EqualTo(("22", "Doc1", "body/7")));
        await Assert.ThrowsAsync<RenderConflictException>(() => Calculate(saved with { Selected = ["body/7"] }));

        mockSharePointProvider.ReadAllBytes(SavedPath).Returns(CreateValidDocx());
        var removed = await Calculate(saved);
        AssertComplete(removed);
        Assert.That(removed.Evidence, Is.Empty);
    }

    [Test]
    [UnitTestAttribute(Identifier = "56ebeb45-a9c0-4dcc-a556-7c25843ff0bc",
        Purpose = "Refresh just the ordered counts from two coauthors with different live controls.",
        PostCondition = "Each sees the selected prefix and reset for their own snapshot without reading template files.")]
    public async Task RenderDocumentAsync_SelectedCount_UsesOnlyLivePrefix()
    {
        var loaded = await LoadRequirements();
        var count = "Document:CountEntities(entity=SystemRequirement)";
        var request = Batch(loaded, new("body/1", "SLMS:SystemRequirement()"), new("body/2", count),
            new("body/3", "Document:CountEntities(entity=SR,restart=true)"), new("body/4", count))
            with { Selected = ["body/2", "body/3", "body/4"] };
        var other = request with { Controls = [new("body/1", "SLMS:SR(ItemID=22)"), .. request.Controls.Skip(1)] };
        mockSharePointProvider.ClearReceivedCalls();
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(i =>
            Task.Run(() => Calculate(i % 2 == 0 ? request : other))));
        for (int i = 0; i < results.Length; i++)
        {
            AssertComplete(results[i]);
            var outputs = results[i].Results;
            Assert.That(results[i].CheckedKeys, Is.EqualTo(request.Selected));
            Assert.That(outputs[0].Content, Is.EqualTo(i % 2 == 0 ? "2" : "1"));
            Assert.That(outputs[0].Scope, Is.EqualTo("prefix"));
            Assert.That(outputs[1].Action, Is.EqualTo("noOutput"));
            Assert.That(outputs[2].Content, Is.EqualTo("0"));
        }
        mockSharePointProvider.DidNotReceive().ReadAllBytes(Arg.Any<string>());
        await Assert.ThrowsAsync<ArgumentException>(() => Calculate(request with { FullSnapshot = false }));
    }

    [Test]
    [UnitTestAttribute(Identifier = "37fadbdc-4d8a-4656-a501-b8f54ba4c79c",
        Purpose = "Preview a reference, then check the saved links in both directions across documents.",
        PostCondition = "The preview uses metadata only and the saved links keep the referring document even with identical control IDs.")]
    public async Task RenderDocumentAsync_Reference_UsesConfigurationAndKeepsOwners()
    {
        var loaded = await LoadTestProject(GetValidProjectConfig() + WithTwoDocuments);
        var request = Batch(loaded, new WordControlInput("body/1", "Ref:Doc2(Title=true)"));
        mockSharePointProvider.ClearReceivedCalls();
        var rendered = await Calculate(request);
        AssertComplete(rendered);
        Assert.That(rendered.Results.Single().Content, Does.Contain("Second document"));
        mockSharePointProvider.DidNotReceive().ReadAllBytes(Arg.Any<string>());
        mockSharePointProvider.ReadAllBytes(SavedPath).Returns(CreateValidDocx(CreateControl("Ref:Doc2()", "", 1)));
        mockSharePointProvider.ReadAllBytes(templateDirectory + "/second.docx")
            .Returns(CreateValidDocx(CreateControl("Ref:Doc1()", "", 1)));
        var saved = await Calculate(request with { Mode = "saved" });
        AssertComplete(saved);
        Assert.That(saved.Evidence.Select(f => (f.DocumentId, f.SourceId, f.TargetId, f.IsReference)),
            Is.EquivalentTo(new[] { ("Doc1", "Doc1", "Doc2", true), ("Doc2", "Doc2", "Doc1", true) }));
    }

    [Test]
    [UnitTestAttribute(Identifier = "73d6f20f-9792-49cb-b224-78f35799802f",
        Purpose = "Change the saved file between the initial read and final verification with no provider version support.",
        PostCondition = "One replay uses the latest input and a second race returns a conflict without publishing partial results.")]
    public async Task RenderDocumentAsync_StorageRace_RetriesOnceThenConflicts()
    {
        var loaded = await LoadRequirements();
        var request = Batch(loaded) with { Mode = "saved" };
        byte[] first = CreateValidDocx(CreateControl(FirstTrace, "", 1));
        byte[] next = CreateValidDocx(CreateControl(NextTrace, "", 1));
        mockSharePointProvider.ReadAllBytes(SavedPath).Returns(first, next, next, next);
        var result = await Calculate(request);
        AssertComplete(result);
        Assert.That(result.Evidence.Single().SourceId, Is.EqualTo("22"));
        mockSharePointProvider.ReadAllBytes(SavedPath).Returns(first, next, first, next);
        await Assert.ThrowsAsync<RenderConflictException>(() => Calculate(request));
        mockSharePointProvider.ReadAllBytes(SavedPath).Returns(first);
        Assert.That((await Calculate(request)).Evidence.Single().SourceId, Is.EqualTo("21"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "d983847a-890c-4b6a-9633-8e5d45fe9272",
        Purpose = "Fail to read one participating saved document after a successful check.",
        PostCondition = "The incomplete check does not reuse old facts or publish a partial set and an independent preview still succeeds.")]
    public async Task RenderDocumentAsync_UnavailableDocument_BlocksSavedEvidence()
    {
        var loaded = await LoadTestProject(GetValidProjectConfig() + WithTwoDocuments);
        var preview = Batch(loaded, new WordControlInput("body/1", Property));
        var request = preview with { Mode = "saved" };
        mockSharePointProvider.ReadAllBytes(SavedPath).Returns(CreateValidDocx(CreateControl("Ref:Doc2()", "", 1)));
        Assert.That((await Calculate(request)).Evidence.Count, Is.EqualTo(1));
        mockSharePointProvider.ReadAllBytes(templateDirectory + "/second.docx").Returns(_ => throw new IOException("Offline"));
        var failed = await Calculate(request);
        Assert.That(failed.Complete, Is.False);
        Assert.That(failed.Evidence, Is.Empty);
        Assert.That(failed.Diagnostics.Single(), Does.Contain("Doc2"));
        Assert.That((await Calculate(preview)).Results.Single().Content, Is.EqualTo("Acme Inc."));
    }

    [Test]
    [UnitTestAttribute(Identifier = "f5c8e2d7-f043-44ec-9ea6-e53624e30aa4",
        Purpose = "Submit stale, duplicate and incorrectly bound controls after changing project values.",
        PostCondition = "The server rejects stale revisions and malformed snapshots and applies only the new values.")]
    public async Task RenderDocumentAsync_RequiresExactProjectAndDocumentIdentity()
    {
        var loaded = await LoadTestProject();
        Assert.That(loaded.Capabilities, Contains.Item("documentRenderV1"));
        Assert.That(loaded.Capabilities, Contains.Item("tagIssuesV1"));
        var request = Batch(loaded, new WordControlInput("body/1", Property));
        var other = await projectManager.LoadProjectAsync(CreateLoadRequest() with
            { ProjectIdentifier = projectId, SPDriveId = "other" });
        Assert.That(other.Success, Is.False);
        var sameLocation = await projectManager.LoadProjectAsync(CreateLoadRequest() with { ProjectPath = projectPath + "/" });
        Assert.That(sameLocation.ProjectId, Is.EqualTo(loaded.ProjectId));
        Assert.That(sameLocation.Capabilities, Contains.Item("tagIssuesV1"));
        Assert.That(sameLocation.ProjectRevision, Is.EqualTo(loaded.ProjectRevision));
        var alias = await projectManager.LoadProjectAsync(CreateLoadRequest() with { ProjectIdentifier = "duplicate" });
        Assert.That(alias.Success, Is.False);
        await Assert.ThrowsAsync<ArgumentException>(() => Calculate(request with { RoboClerkId = "Other" }));
        await Assert.ThrowsAsync<ArgumentException>(() => Calculate(request with { DocumentPath = "sp://other/template.docx" }));
        await Assert.ThrowsAsync<ArgumentException>(() => Calculate(request with { Controls = [..request.Controls, ..request.Controls] }));
        var update = await projectManager.UpdateConfigurationValuesAsync(projectId, new() { ["CompanyName"] = "New" });
        Assert.That(update.Success, Is.True, update.Error);
        await Assert.ThrowsAsync<RenderConflictException>(() => Calculate(request));
        var current = await Calculate(request with { ProjectRevision = update.ProjectRevision });
        Assert.That(current.Results.Single().Content, Is.EqualTo("New"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "5b5618ba-887f-471b-b285-0dd4855fefde",
        Purpose = "Refresh loaded requirements using a failing candidate and then replace the data successfully.",
        PostCondition = "A failed candidate leaves the old data usable and success rejects stale render requests.")]
    public async Task RenderDocumentAsync_FailedDataRefresh_KeepsPreviousRevision()
    {
        var offline = Substitute.For<IDataSourcePlugin>();
        offline.When(p => p.RefreshItems()).Do(_ => throw new IOException("Source offline"));
        var replacement = Substitute.For<IDataSourcePlugin>();
        var loaded = await LoadRequirements(offline, replacement);
        var request = Batch(loaded, new("body/1", "SLMS:SystemRequirement()"),
            new("body/2", "Document:CountEntities(entity=SR)")) with { Selected = ["body/2"] };
        var original = await Calculate(request);
        Assert.That(original.Results.Single().Content, Is.EqualTo("2"));
        var failed = await projectManager.RefreshProjectDataSourcesAsync(projectId);
        Assert.That(failed.Success, Is.False);
        var retained = await Calculate(request);
        Assert.That(retained.Results.Single().Content, Is.EqualTo("2"));
        Assert.That(retained.DataRevision, Is.EqualTo(original.DataRevision));
        var refresh = await projectManager.RefreshProjectDataSourcesAsync(projectId);
        Assert.That(refresh.Success, Is.True, refresh.Error);
        await Assert.ThrowsAsync<RenderConflictException>(() => Calculate(request));
        var updated = await Calculate(request with { ProjectRevision = refresh.ProjectRevision });
        Assert.That(updated.DataRevision, Is.Not.EqualTo(original.DataRevision));
        Assert.That(updated.Results.Single().Content, Is.EqualTo("0"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "055e5db6-d295-45fc-a9dd-cfd7bf82ac58",
        Purpose = "Cancel a queued render while a download owns the project and let a subsequent editor proceed.",
        PostCondition = "The canceled request completes before release and cannot block the next waiting calculation.")]
    public async Task RenderDocumentAsync_CanceledWaiter_DoesNotStrandTheProject()
    {
        var request = Batch(await LoadTestProject(), new WordControlInput("body/1", Property));
        var pending = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        mockSharePointProvider.ReadAllBytesAsync(SavedPath).Returns(pending.Task);
        var active = projectManager.GetTemplateFileContentAsync(projectId, "template.docx");
        using var cancellation = new CancellationTokenSource();
        var canceled = Calculate(request, cancellation.Token);
        var successor = Calculate(request);
        try
        {
            Assert.That(successor.IsCompleted, Is.False);
            cancellation.Cancel();
            await Assert.CatchAsync<OperationCanceledException>(() => canceled.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            pending.SetResult(CreateValidDocx());
        }
        await active;
        AssertComplete(await successor.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Test]
    [UnitTestAttribute(Identifier = "1eb85a79-3bd1-4cfb-9ff9-41bc3b1fdc28",
        Purpose = "Read nested controls and a repeated header with a signed Word control ID.",
        PostCondition = "The body is visited in pre-order, unsigned IDs match Word and a shared header is counted once.")]
    public void WordSnapshotReader_MapsNestedAndSharedHeaderControls()
    {
        using var bytes = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(bytes, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var part = main.AddNewPart<HeaderPart>();
            part.Header = new Header(CreateControl(Property, "test", -1));
            SectionProperties Section() => new(new HeaderReference
                { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(part) });
            var parent = CreateControl(Property, "", 1);
            parent.GetFirstChild<SdtContentBlock>().Append(CreateControl(Property, "", -1));
            main.Document = new Document(new Body(parent, new Paragraph(new ParagraphProperties(Section())), Section()));
        }
        var items = WordSnapshotReader.Read(bytes.ToArray(), Substitute.For<IConfiguration>(), CancellationToken.None);
        Assert.That(items.Select(i => i.Key), Is.EqualTo(new[] { "body/1", "body/4294967295", "header-1-primary/4294967295" }));
        Assert.That(items[1].ParentKey, Is.EqualTo("body/1"));
        Assert.That(items[2].ParentKey, Is.Null);
    }

    [Test]
    [UnitTestAttribute(Identifier = "037da2f4-c37f-47a4-a366-efd5b09f431e",
        Purpose = "Render equal control IDs in two loaded projects with different customized requirement scripts.",
        PostCondition = "Outputs and traces remain project-local and only a successful reload replaces a pinned script.")]
    public async Task RenderDocumentAsync_ConcurrentProjects_KeepTheirOwnProgramsAndEvidence()
    {
        const string item = "Templates/ItemTemplates/DOCX/Requirement.html";
        const string other = "testsite/other";
        const string definition = "SLMS:SystemRequirement()";
        byte[] Script(string layout, int traceId) =>
            System.Text.Encoding.UTF8.GetBytes($"[csx: AddTrace(\"{traceId}\"); ]\n{layout}");
        var source = Script("Blue", 21);
        mockSharePointProvider.ReadAllBytes(providerPath + "/" + item).Returns(_ => source);
        mockSharePointProvider.ReadAllBytes(other + "/" + item).Returns(Script("Green", 22));
        mockSharePointProvider.ReadAllBytes(Arg.Is<string>(p => p.EndsWith(".docx")))
            .Returns(CreateValidDocx(CreateControl(definition, "", 1)));
        var config = GetValidProjectConfig().Replace("DataSourcePlugin = []", "DataSourcePlugin = [\"TestSource\"]");
        SetupProjectConfiguration(projectConfigPath, config);
        SetupProjectConfiguration(projectConfigPath.Replace(providerPath, other), config.Replace(providerPath, other));
        mockPluginLoader.LoadByName<IDataSourcePlugin>(Arg.Any<string>(), "TestSource",
            Arg.Any<Action<IServiceCollection>>()).Returns(_ =>
        {
            var plugin = Substitute.For<IDataSourcePlugin>();
            plugin.GetSystemRequirements().Returns(new[]
            {
                new RequirementItem(RequirementType.SystemRequirement) { ItemID = "21", ItemTitle = "One" },
                new RequirementItem(RequirementType.SystemRequirement) { ItemID = "22", ItemTitle = "Two" }
            });
            return plugin;
        });

        var projects = await Task.WhenAll(Task.Run(() => projectManager.LoadProjectAsync(CreateLoadRequest())),
            Task.Run(() => projectManager.LoadProjectAsync(CreateLoadRequest() with { ProjectPath = "sp://" + other })));
        var first = projects[0];
        var second = projects[1];
        Assert.That(first.Success, Is.True, first.Error);
        Assert.That(second.Success, Is.True, second.Error);
        Assert.That(first.ProjectId, Is.Not.EqualTo(second.ProjectId));
        Assert.That(first.ProjectRevision, Is.Not.EqualTo(second.ProjectRevision));

        async Task Check(ProjectLoadResult project, string root, string layout, string trace)
        {
            var request = Batch(project, new WordControlInput("body/1", definition)) with
                { DocumentPath = "sp://" + root + "/Templates/template.docx" };
            var live = await projectManager.RenderDocumentAsync(project.ProjectId, request, default);
            AssertComplete(live);
            Assert.That(live.Results.Single().Content, Does.Contain(layout));
            var report = await projectManager.RenderDocumentAsync(project.ProjectId, request with { Mode = "saved" }, default);
            AssertComplete(report);
            Assert.That(report.Evidence.Single().SourceId, Is.EqualTo(trace));
        }
        mockSharePointProvider.ClearReceivedCalls();
        source = Script("Orange", 22);
        await Task.WhenAll(Task.Run(() => Check(first, providerPath, "Blue", "21")),
            Task.Run(() => Check(second, other, "Green", "22")));
        mockSharePointProvider.DidNotReceive().ReadAllBytes(Arg.Is<string>(p => p.Contains("ItemTemplates/")));

        source = System.Text.Encoding.UTF8.GetBytes("[csx: invalid C#; ]");
        var failed = await projectManager.RefreshProjectDocumentsAsync(first.ProjectId, false);
        Assert.That(failed.Success, Is.False);
        var retained = Batch(first, new WordControlInput("body/1", definition));
        var oldPreview = await projectManager.RenderDocumentAsync(first.ProjectId, retained, default);
        Assert.That(oldPreview.Results.Single().Content, Does.Contain("Blue"));
        await Assert.ThrowsAsync<RenderConflictException>(() =>
            projectManager.RenderDocumentAsync(first.ProjectId, retained with { Mode = "saved" }, default));
        source = Script("Orange", 22);
        var reload = await projectManager.RefreshProjectDocumentsAsync(first.ProjectId, false);
        Assert.That(reload.Success, Is.True, reload.Error);
        await Check(first with { ProjectRevision = reload.ProjectRevision }, providerPath, "Orange", "22");
        await Check(second, other, "Green", "22");
    }

    [Test]
    [UnitTestAttribute(Identifier = "cf320edf-4a88-4976-a749-eab821bffd35",
        Purpose = "Expand a nested matrix from a configuration value after discovering the required document columns.",
        PostCondition = "The server fetches the saved dependency only, retries the pure calculation and guards the complete live document.")]
    public async Task RenderDocumentAsync_NestedMatrix_VerifiesRemoteInputsAndUsesLiveDocument()
    {
        const string rules = """
                    Doc1.forward = ["ALL"]
                    Doc1.backward = ["ALL"]
                    Doc1.forwardLink = "DOC"
                    Doc1.backwardLink = "DOC"
                    Doc2.forward = ["ALL"]
                    Doc2.backward = ["ALL"]
                    Doc2.forwardLink = "DOC"
                    Doc2.backwardLink = "DOC"
            """;
        var config = GetValidProjectConfig().Replace("[TraceConfig.SystemRequirement]", "[TraceConfig.SystemRequirement]\n" + rules)
            .Replace("Acme Inc.", "@@SLMS:TraceMatrix(source=SR)@@") + WithTwoDocuments;
        var loaded = await LoadTestProject(config);
        var request = Batch(loaded, new("body/1", Property), new("body/2", "Ref:Doc2()")) with { Selected = ["body/1"] };
        mockSharePointProvider.ClearReceivedCalls();
        var preview = await Calculate(request);
        AssertComplete(preview);
        Assert.That(preview.Results.Single().Scope, Is.EqualTo("document"));
        Assert.That(preview.Results.Single().Issues, Is.Empty);
        Assert.That(preview.CheckedKeys, Is.EqualTo(request.Selected));
        mockSharePointProvider.Received(2).ReadAllBytes(templateDirectory + "/second.docx");
        mockSharePointProvider.DidNotReceive().ReadAllBytes(SavedPath);
        var legacy = await projectManager.GetTagContentWithContentControlAsync(projectId,
            CreateTagRequest() with { RoboClerkTag = Property });
        Assert.That(legacy.Success, Is.False);
        Assert.That(legacy.Error, Does.Contain("snapshot"));

        // A problem in another document belongs to the selected matrix, even if that document uses the same key.
        mockSharePointProvider.ReadAllBytes(templateDirectory + "/second.docx")
            .Returns(CreateValidDocx(CreateControl("Trace:SR(ID=999)", "", 1)));
        var unavailable = await Calculate(request);
        Assert.That(unavailable.Complete, Is.False);
        Assert.That(unavailable.CheckedKeys, Is.EqualTo(request.Selected));
        var issue = unavailable.Results.Single().Issues.Single();
        Assert.That(issue.Code, Is.EqualTo("matrix.incomplete"));
        Assert.That(issue.Message, Does.Contain("Doc2"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "2061bea2-0685-43b4-ac83-a309171c9a84",
        Purpose = "Change a second saved document while the first retains its explicit trace and verified version.",
        PostCondition = "Only changed inputs are recalculated and disabling the saved cache yields identical evidence.")]
    public async Task RenderDocumentAsync_SavedReuse_PreservesVerifiedOwners()
    {
        var plugin = Substitute.For<IDataSourcePlugin>();
        plugin.GetSystemRequirements().Returns(new[]
        {
            new RequirementItem(RequirementType.SystemRequirement) { ItemID = "21", ItemTitle = "First" }
        });
        mockPluginLoader.LoadByName<IDataSourcePlugin>(Arg.Any<string>(), "TestSource",
            Arg.Any<Action<IServiceCollection>>()).Returns(plugin);
        var config = GetValidProjectConfig().Replace("DataSourcePlugin = []", "DataSourcePlugin = [\"TestSource\"]");
        var loaded = await LoadTestProject(config + WithTwoDocuments);
        var request = Batch(loaded) with { Mode = "saved" };
        mockSharePointProvider.ReadAllBytes(SavedPath).Returns(CreateValidDocx(CreateControl(FirstTrace, "", 1)));
        var initial = await Calculate(request);
        AssertComplete(initial);
        Assert.That(initial.Evidence.Count, Is.EqualTo(1));

        plugin.ClearReceivedCalls();
        mockSharePointProvider.ReadAllBytes(templateDirectory + "/second.docx")
            .Returns(CreateValidDocx(CreateControl("Ref:Doc1()", "", 1)));
        var cached = await Calculate(request);
        AssertComplete(cached);
        Assert.That(cached.Evidence.Count, Is.EqualTo(2));
        plugin.DidNotReceive().GetSystemRequirements();

        services.GetRequiredService<RoboClerk.Server.Configuration.ServerConfiguration>().Performance.EnableResponseCaching = false;
        var uncached = await Calculate(request);
        AssertComplete(uncached);
        Assert.That(uncached.Evidence, Is.EqualTo(cached.Evidence));
        plugin.Received().GetSystemRequirements();
    }

    [Test]
    [UnitTestAttribute(Identifier = "5adf49ec-5baa-4259-9d54-f2b4308926a1",
        Purpose = "Exercise a template section download when its bytes or project revision change.",
        PostCondition = "Only stable bytes from the requested project generation can be inserted into Word.")]
    public async Task TemplateSection_ChangingDownload_RejectsStaleFile()
    {
        var loaded = await LoadTestProject();
        var path = templateDirectory + "/section.docx";
        var first = CreateValidDocx();
        var next = CreateValidDocx(CreateControl(Property, "", 7));
        mockSharePointProvider.ReadAllBytes(path).Returns(first, next);
        Task<byte[]> Download(string revision) =>
            projectManager.GetTemplateFileContentAsync(projectId, "section.docx", revision, default);
        await Assert.ThrowsAsync<RenderConflictException>(() => Download(loaded.ProjectRevision));
        Assert.That(await Download(loaded.ProjectRevision), Is.EqualTo(next));
        await Assert.ThrowsAsync<RenderConflictException>(() => Download("stale"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "3bb5326d-38b3-4c79-9b8e-8810cfdeb6c8",
        Purpose = "Lose access to a document during final verification and then fail a project replacement.",
        PostCondition = "The saved check identifies the missing file and the old preview survives the failed reload.")]
    public async Task SavedDocument_FinalReadFails_CannotCertifyOrPublishAPartialReplacement()
    {
        var loaded = await LoadTestProject();
        var preview = Batch(loaded, new WordControlInput("body/1", Property));
        mockSharePointProvider.ReadAllBytes(SavedPath).Returns(_ => CreateValidDocx(),
            _ => throw new FileNotFoundException("Removed"));
        var saved = await Calculate(preview with { Mode = "saved" });
        Assert.That(saved.Complete, Is.False);
        Assert.That(saved.Diagnostics.Single(), Does.Contain("Doc1"));
        var reload = await projectManager.RefreshProjectDocumentsAsync(projectId, processTags: false);
        Assert.That(reload.Success, Is.False);
        AssertComplete(await Calculate(preview));
        await Assert.ThrowsAsync<RenderConflictException>(() => Calculate(preview with { Mode = "saved" }));
    }
}
