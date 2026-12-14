using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.Server.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static RoboClerk.Tests.Server.ProjectConfigurationTestData;
using static RoboClerk.Tests.Server.WordDocumentTestData;

namespace RoboClerk.Tests.Server;

public partial class TestProjectManager
{
    [Test]
    [Explicit("Measures warm server latency and managed memory with mock storage. Run separately from the test suite.")]
    [UnitTestAttribute(Identifier = "3770aa31-a129-43e0-b01b-ebdaf235b8c1",
        Purpose = "Measure single and concurrent Word previews of linked requirements with equal control IDs in two projects.",
        PostCondition = "Counts, shipped template output, matrix rows and editor-specific results remain isolated at every size.")]
    public async Task RenderDocumentAsync_MeasureConcurrentEditors()
    {
        var assembly = typeof(ItemTemplatePaths).Assembly;
        using var resource = assembly.GetManifestResourceStream(assembly.GetName().Name + ".ItemTemplates.DOCX.Requirement.html");
        using var source = new MemoryStream();
        resource.CopyTo(source);
        var template = source.ToArray();
        const string list = "SLMS:SoftwareRequirement()";
        const string rules = """
                    Doc1.forward = ["ALL"]
                    Doc1.backward = ["ALL"]
                    Doc1.forwardLink = "DOC"
                    Doc1.backwardLink = "DOC"
                    Doc2.forward = ["OPTIONAL"]
                    Doc2.backward = ["OPTIONAL"]
                    Doc2.forwardLink = "DOC"
                    Doc2.backwardLink = "DOC"
            """;
        mockSharePointProvider.ReadAllBytes(Arg.Is<string>(path => path.EndsWith("/template.docx")))
            .Returns(CreateValidDocx(CreateControl(list, "", 2)));
        mockSharePointProvider.ReadAllBytes(Arg.Is<string>(path => path.EndsWith("/second.docx")))
            .Returns(CreateValidDocx(CreateControl("Ref:Doc1()", "", 1)));
        mockSharePointProvider.ReadAllBytes(Arg.Is<string>(path => path.EndsWith("/ItemTemplates/DOCX/Requirement.html")))
            .Returns(template);

        foreach (int size in new[] { 100, 1000, 3000 })
        {
            var plugins = new List<IDataSourcePlugin>();
            async Task<(string Id, DocumentRenderRequest Request)> Load(string label)
            {
                var root = $"testsite/measure{label}{size}";
                var name = $"Source{label}{size}";
                var plugin = Substitute.For<IDataSourcePlugin>();
                plugins.Add(plugin);
                plugin.GetSystemRequirements().Returns(Enumerable.Range(1, size).Select(i =>
                    new RequirementItem(RequirementType.SystemRequirement) { ItemID = $"SR-{i}" }).ToArray());
                plugin.GetSoftwareRequirements().Returns(Enumerable.Range(1, size).Select(i =>
                {
                    var item = new RequirementItem(RequirementType.SoftwareRequirement)
                        { ItemID = $"SWR-{i}", ItemTitle = $"Project {label} item {i}" };
                    item.AddLinkedItem(new ItemLink($"SR-{i}", ItemLinkType.Parent));
                    return item;
                }).ToArray());
                mockPluginLoader.LoadByName<IDataSourcePlugin>(Arg.Any<string>(), name, Arg.Any<Action<IServiceCollection>>())
                    .Returns(plugin);
                var config = GetValidProjectConfig().Replace(providerPath, root)
                    .Replace("DataSourcePlugin = []", $"DataSourcePlugin = [\"{name}\"]")
                    .Replace("[TraceConfig.SystemRequirement]", "[TraceConfig.SystemRequirement]\n" + rules);
                SetupProjectConfiguration(projectConfigPath.Replace(providerPath, root), config + WithTwoDocuments);
                var project = await projectManager.LoadProjectAsync(CreateLoadRequest() with { ProjectPath = "sp://" + root });
                Assert.That(project.Success, Is.True, project.Error);
                var controls = new WordControlInput[size];
                controls[0] = new("body/1", "SLMS:TraceMatrix(source=SR)");
                controls[1] = new("body/2", list);
                controls[2] = new("body/3", "Document:CountEntities(entity=SWR)");
                controls[3] = new("body/4", "Document:Title()");
                for (int i = 4; i < size; i++)
                    controls[i] = new($"body/{i + 1}", $"Trace:SystemRequirement(ID=SR-{i})");
                return (project.ProjectId, Batch(project, controls) with
                    { DocumentPath = $"sp://{root}/Templates/template.docx" });
            }

            var first = await Load("A");
            var second = await Load("B");
            var otherControls = first.Request.Controls.ToArray();
            otherControls[3] = new("body/4", "Document:Identifier()");
            var coauthor = first.Request with { Controls = otherControls, RequestId = "editor-2" };
            var count = first.Request with { Selected = ["body/3"] };

            async Task<double> Measure(Task<long> start, string id, DocumentRenderRequest request)
            {
                var timestamp = await start.ConfigureAwait(false);
                var result = await projectManager.RenderDocumentAsync(id, request, default).ConfigureAwait(false);
                double ms = Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
                AssertComplete(result);
                if (request.Selected != null)
                    Assert.That(result.Results.Single().Content, Is.EqualTo(size.ToString()));
                else
                {
                    Assert.That(result.Results.Count, Is.EqualTo(size));
                    Assert.That(result.Results[0].Content, Does.Contain("Trace Present").And.Not.Contain("MISSING"));
                    var label = id == first.Id ? "A" : "B";
                    Assert.That(result.Results[1].Content, Does.Contain($"Project {label} item {size}"));
                    Assert.That(result.Results[2].Content, Is.EqualTo(size.ToString()));
                    Assert.That(result.Results[3].Content, Is.EqualTo(request == coauthor ? "Doc1" : "Test Document"));
                }
                return ms;
            }

            long ManagedBytes()
            {
                // Do not charge the benchmark for the substitutes' growing call histories.
                mockSharePointProvider.ClearReceivedCalls();
                foreach (var plugin in plugins)
                    plugin.ClearReceivedCalls();
                return GC.GetTotalMemory(forceFullCollection: true);
            }

            // Warm both project-specific compilers, data sources, DOCX parsing and the count-only path.
            foreach (var (id, request) in new[] { first, second, (first.Id, count) })
                await Measure(Task.FromResult(Stopwatch.GetTimestamp()), id, request);
            var before = ManagedBytes();
            foreach (var mode in new[] { "count", "single", "shared", "separate" })
            {
                var timings = new List<double>();
                while (timings.Count < 20)
                {
                    // Both editor continuations are released together. Durations include the project queue.
                    var gate = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var one = Measure(gate.Task, first.Id, mode == "count" ? count : first.Request);
                    var other = mode switch
                    {
                        "shared" => Measure(gate.Task, first.Id, coauthor),
                        "separate" => Measure(gate.Task, second.Id, second.Request),
                        _ => null
                    };
                    gate.SetResult(Stopwatch.GetTimestamp());
                    if (other == null)
                        timings.Add(await one);
                    else
                        timings.AddRange(await Task.WhenAll(one, other));
                }
                timings.Sort();
                TestContext.Out.WriteLine($"{size} {mode}, n=20, p50 {(timings[9] + timings[10]) / 2:F2} ms, p95 {timings[18]:F2} ms");
            }
            TestContext.Out.WriteLine($"{size} managed heap after warmup {before:N0} bytes, after samples {ManagedBytes():N0} bytes");
            await projectManager.UnloadProjectAsync(first.Id);
            await projectManager.UnloadProjectAsync(second.Id);
        }
    }
}
