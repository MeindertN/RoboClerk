using Microsoft.CodeAnalysis.Scripting;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.ASCIIDOCSupport;
using RoboClerk.Core.FileProviders;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RoboClerk.Tests;

[TestFixture]
public class TestItemTemplateCompiler
{
    private const string Counter = """
        [csx:
            AddTrace("setup");
            int n = 0;
            string Mark(string label)
            {
                AddTrace(label);
                return label + (++n);
            }
        ][csx:Mark("A")]|[csx:Mark("B")]|[csx:Mark("C")]
        """;
    private readonly string root = TestingHelpers.ConvertFilePath(@"C:\input");
    private IConfiguration config;
    private MockFileSystem fs;
    private LocalFileSystemPlugin files;
    private ItemTemplateCompiler compiler;
    private CompiledTemplateStore store;
    private ITemplatePublicationTrust trust;

    [SetUp]
    public void SetUp()
    {
        fs = new MockFileSystem();
        files = new LocalFileSystemPlugin(fs);
        config = Substitute.For<IConfiguration>();
        config.OutputFormat.Returns("DOCX");
        config.TemplateDir.Returns(root);
        config.ProjectID.Returns("same-project");
        compiler = new ItemTemplateCompiler();
        trust = Substitute.For<ITemplatePublicationTrust>();
        trust.IsTrusted(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        store = new CompiledTemplateStore(config, files, compiler, trust);
    }

    private ProjectItemTemplateCatalog CreateCatalog() => new(config, files, compiler, store);
    private string PathFor(string stem) => files.Combine(root, ItemTemplatePaths.Relative(config.OutputFormat, stem));

    private void Write(string content, string stem = "Requirement") => files.WriteAllText(PathFor(stem), content);

    private ScriptingBridge NewBridge() => new(Substitute.For<IDataSources>(), Substitute.For<ITraceabilityAnalysis>(),
        new TraceEntity("T", "Test", "T", TraceEntityType.Truth), config);

    private void CheckEngines(string content, Action<Func<ScriptingBridge, string>> check)
    {
        Write(content);
        using var script = CompiledItemTemplate.Compile(content);
        check(script.Render);
        using var dynamicCatalog = CreateCatalog();
        var dynamicRenderer = dynamicCatalog.Resolve("Requirement");
        Assert.That(dynamicRenderer.Engine, Is.EqualTo(ItemTemplateEngine.Dynamic));
        check(dynamicRenderer.RenderItemTemplate);
        store.Publish();
        using var precompiled = CreateCatalog();
        var renderer = precompiled.Resolve("Requirement");
        Assert.That(renderer.Engine, Is.EqualTo(ItemTemplateEngine.Precompiled));
        check(renderer.RenderItemTemplate);
    }

    [Test]
    [Explicit("Measures collectible generated assemblies, garbage collection and memory over repeated reloads.")]
    [UnitTestAttribute(Identifier = "63d45f21-a62c-4576-bd9a-b19f572e5f15",
        Purpose = "Replace a catalog repeatedly while using both precompiled and dynamically rebuilt variants.",
        PostCondition = "Each generation uses its own current source and old assembly contexts are collectible after disposal.")]
    public void MeasureTemplateReloads()
    {
        Write(Counter);
        Write("original", "Risk");
        store.Publish();
        RenderAndUnload(-1);
        Collect();
        var before = GC.GetTotalMemory(true);
        var counts = Enumerable.Range(0, 3).Select(GC.CollectionCount).ToArray();
        var allocated = GC.GetTotalAllocatedBytes(true);
        var pause = GC.GetTotalPauseDuration();
        var contexts = Enumerable.Range(0, 12).Select(RenderAndUnload).ToArray();
        var elapsed = GC.GetTotalPauseDuration() - pause;
        var allocation = GC.GetTotalAllocatedBytes(true) - allocated;
        var collections = string.Join("/", counts.Select((count, gen) => GC.CollectionCount(gen) - count));
        for (var attempt = 0; attempt < 5 && contexts.Any(c => c.IsAlive); attempt++)
            Collect();
        TestContext.Out.WriteLine($"12 mixed reloads, managed bytes {before} to {GC.GetTotalMemory(true)}, " +
            $"allocated {allocation} bytes, GC 0/1/2 {collections}, GC pause {elapsed.TotalMilliseconds:F2} ms before forced collection");
        Assert.That(contexts.Count(c => c.IsAlive), Is.Zero);

        static void Collect()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference RenderAndUnload(int generation)
    {
        Write($"risk {generation}", "Risk");
        var existing = AssemblyLoadContext.All.ToHashSet();
        using var catalog = CreateCatalog();
        var precompiled = catalog.Resolve("Requirement");
        Assert.That(precompiled.Engine, Is.EqualTo(ItemTemplateEngine.Precompiled));
        Assert.That(precompiled.RenderItemTemplate(NewBridge()), Is.EqualTo("A1|B2|C3"));
        var dynamicRenderer = catalog.Resolve("Risk");
        Assert.That(dynamicRenderer.Engine, Is.EqualTo(ItemTemplateEngine.Dynamic));
        Assert.That(dynamicRenderer.RenderItemTemplate(NewBridge()), Is.EqualTo($"risk {generation}"));
        return new WeakReference(AssemblyLoadContext.All.OfType<TemplateLoadContext>().Single(c => !existing.Contains(c)));
    }

    [UnitTestAttribute(
        Identifier = "ec89bc84-dd40-493d-9570-04af32bd30f5",
        Purpose = "Compare execution order, setup state and trace side effects on all three engines",
        PostCondition = "Each render starts from zero and records setup, A, B, C in source order")]
    [Test]
    public void SetupAndExpressionsRunOnceFromLeftToRight()
    {
        CheckEngines(Counter, render =>
        {
            for (int i = 0; i < 2; i++)
            {
                var bridge = NewBridge();
                var result = render(bridge);
                Assert.That(result, Is.EqualTo("A1|B2|C3"));
                Assert.That(result, Is.Not.EqualTo("A3|B2|C1"), "Legacy reverse evaluation baseline");
                Assert.That(bridge.Traces, Is.EqualTo(new[] { "setup", "A", "B", "C" }));
            }
        });
    }

    [UnitTestAttribute(
        Identifier = "96c1c6b2-16ac-4bb3-9708-bd44e9dc03e7",
        Purpose = "Preserve literal spans around setup, null expressions, adjacent expressions and nested tag output",
        PostCondition = "Every engine emits the exact literal and replacement text")]
    [Test]
    public void LiteralAndExpressionSpansArePreserved()
    {
        const string content = "α[csx:string tag = \"@@SLMS:SWR()@@\";]\r\n[csx:null][csx:tag]😊";
        CheckEngines(content, render => Assert.That(render(NewBridge()), Is.EqualTo("α\r\n@@SLMS:SWR()@@😊")));
    }

    [UnitTestAttribute(
        Identifier = "aa015af5-5836-4c50-b90c-ed01a8751216",
        Purpose = "A failing expression must stop before later effects on every engine",
        PostCondition = "The first failure includes a template location and only prior traces remain on the bridge")]
    [Test]
    public void FailureStopsBeforeLaterExpressions()
    {
        const string source = """
            [csx:string Mark(string s) { AddTrace(s); return s; }]
            [csx:Mark("first")][csx:int.Parse("bad").ToString()][csx:Mark("last")]
            """;
        CheckEngines(source, render =>
        {
            var bridge = NewBridge();
            var error = Assert.Throws<AggregateException>(() => render(bridge));
            Assert.That(error.Message, Does.Contain("(2,"));
            Assert.That(bridge.Traces, Is.EqualTo(new[] { "first" }));
        });
    }

    [UnitTestAttribute(
        Identifier = "a498a756-e085-435e-9889-94531aea4fb4",
        Purpose = "A setup failure must prevent all expression evaluation and must never trigger another engine",
        PostCondition = "Only one setup trace is observed on each engine")]
    [Test]
    public void SetupFailureStopsAllExpressions()
    {
        const string source = """
            [csx:AddTrace("setup"); int n = int.Parse("bad"); string Later() { AddTrace("later"); return ""; }]
            [csx:Later()]
            """;
        CheckEngines(source, render =>
        {
            var bridge = NewBridge();
            Assert.Throws<AggregateException>(() => render(bridge));
            Assert.That(bridge.Traces, Is.EqualTo(new[] { "setup" }));
        });
    }

    [UnitTestAttribute(
        Identifier = "25da2901-9291-4103-b73a-a8cb8a229ce0",
        Purpose = "Freeze even unused variants and absent files until project replacement",
        PostCondition = "New catalogs see edits while old catalogs with the same public project ID remain isolated")]
    [Test]
    public void CapturePinsUnusedSourcesAndMissingVariants()
    {
        Write("old");
        using var old = CreateCatalog();
        old.Capture();
        Write("new");
        Write("added", "SOUP");
        using var next = CreateCatalog();
        next.Capture();
        Assert.That(old.Resolve("Requirement").RenderItemTemplate(NewBridge()), Is.EqualTo("old"));
        Assert.Throws<FileNotFoundException>(() => old.Resolve("SOUP"));
        Assert.That(next.Resolve("SOUP").RenderItemTemplate(NewBridge()), Is.EqualTo("added"));
        Assert.That(next.Resolve("Requirement").RenderItemTemplate(NewBridge()), Is.EqualTo("new"));
        Assert.That(old.UsesOnlyShippedTemplates, Is.False);
        Assert.That(old.UsedStems, Is.EquivalentTo(new[] { "Requirement" }));
    }

    [UnitTestAttribute(
        Identifier = "77a43775-8d42-49c0-9acc-03ff4497eec9",
        Purpose = "Match compiled renderers to individual source files and keep source authoritative",
        PostCondition = "Only matching sources run precompiled and absent sources stay unavailable")]
    [Test]
    public void MixedGenerationUsesOnlyExactSourceMatches()
    {
        Write("unchanged");
        Write("before", "Risk");
        Write("removed", "SOUP");
        var published = store.Publish();
        byte[] original = files.ReadAllBytes(published.Path);
        Write("after", "Risk");
        Write("added", "Anomaly");
        files.DeleteFile(PathFor("SOUP"));
        using var catalog = CreateCatalog();
        catalog.Capture();
        Assert.That(catalog.Resolve("Requirement").Engine, Is.EqualTo(ItemTemplateEngine.Precompiled));
        Assert.That(catalog.Resolve("Risk").Engine, Is.EqualTo(ItemTemplateEngine.Dynamic));
        Assert.That(catalog.Resolve("Risk").RenderItemTemplate(NewBridge()), Is.EqualTo("after"));
        Assert.That(catalog.Resolve("Anomaly").Engine, Is.EqualTo(ItemTemplateEngine.Dynamic));
        Assert.Throws<FileNotFoundException>(() => catalog.Resolve("SOUP"));
        Assert.That(files.ReadAllBytes(published.Path), Is.EqualTo(original));
    }

    [UnitTestAttribute(
        Identifier = "61c016db-5895-4de2-9c2d-058967d49f11",
        Purpose = "Reject missing or obsolete evaluation order markers, incompatible compiler references and corrupt manifests",
        PostCondition = "The compatible source is compiled on demand and always runs left to right")]
    [Test]
    public void IncompatibleManifestUsesSource()
    {
        Write(Counter);
        var published = store.Publish();
        var manifest = files.ReadAllText(published.Path);
        foreach (var bad in new[] { manifest.Replace("LeftToRight", "Reverse"), manifest.Replace("ExpressionOrder", "Legacy"),
            manifest.Replace("System.Linq,", "Incompatible,"), "bad TOML [" })
        {
            files.WriteAllText(published.Path, bad);
            using var catalog = CreateCatalog();
            var renderer = catalog.Resolve("Requirement");
            Assert.That(renderer.Engine, Is.EqualTo(ItemTemplateEngine.Dynamic));
            Assert.That(renderer.RenderItemTemplate(NewBridge()), Is.EqualTo("A1|B2|C3"));
        }
    }

    [UnitTestAttribute(
        Identifier = "f368247f-396e-4e8e-b3d2-4838844ae0b3",
        Purpose = "Reject an untrusted or altered compiled assembly without changing an already captured project",
        PostCondition = "Only the original project can use its previously verified bytes")]
    [Test]
    public void TrustAndAssemblyDigestAreRequired()
    {
        Write("trusted source");
        store.Publish();
        using var original = CreateCatalog();
        original.Capture();
        trust.IsTrusted(Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        using var untrusted = CreateCatalog();
        Assert.That(untrusted.Resolve("Requirement").Engine, Is.EqualTo(ItemTemplateEngine.Dynamic));
        trust.IsTrusted(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        var dll = files.GetFiles(root, "*.dll", SearchOption.AllDirectories).Single();
        files.WriteAllBytes(dll, [0, 1, 2]);
        using var corrupt = CreateCatalog();
        Assert.That(corrupt.Resolve("Requirement").Engine, Is.EqualTo(ItemTemplateEngine.Dynamic));
        Assert.That(original.Resolve("Requirement").Engine, Is.EqualTo(ItemTemplateEngine.Precompiled));
        Assert.That(original.Resolve("Requirement").RenderItemTemplate(NewBridge()), Is.EqualTo("trusted source"));
    }

    [UnitTestAttribute(
        Identifier = "dfe2a032-220b-4d40-8737-bd2fe56e6516",
        Purpose = "Reject an invalid replacement with a useful original source diagnostic",
        PostCondition = "A failed compile or validation preserves the previous catalog and manifest")]
    [Test]
    public void InvalidSourceDoesNotReplaceAnActiveGeneration()
    {
        Write("valid");
        var published = store.Publish();
        var original = files.ReadAllBytes(published.Path);
        using var active = CreateCatalog();
        var renderer = active.Resolve("Requirement");
        Write("title\n[csx:string label = ;]\n[csx:label]");
        var failure = Assert.Throws<CompilationErrorException>(() => store.Publish());
        Assert.That(failure.Message, Does.Contain("Requirement.html(2,"));
        using var candidate = CreateCatalog();
        Assert.Throws<CompilationErrorException>(() => candidate.Capture(active.UsedStems));
        Assert.That(files.ReadAllBytes(published.Path), Is.EqualTo(original));
        Assert.That(renderer.RenderItemTemplate(NewBridge()), Is.EqualTo("valid"));
    }

    [UnitTestAttribute(
        Identifier = "998e3522-ba79-495e-b32f-b9d178c408a7",
        Purpose = "Verify script-only setup declarations can run without an assembly",
        PostCondition = "Publication identifies the compatibility requirement and normal use executes the original script")]
    [Test]
    public void ValidScriptOnlyTemplateUsesCompatibilityEngine()
    {
        Write("[csx:public string Greeting() => \"hello\";][csx:Greeting()]");
        Assert.Throws<ScriptOnlyTemplateException>(() => store.Publish());
        using var catalog = CreateCatalog();
        var renderer = catalog.Resolve("Requirement");
        Assert.That(renderer.Engine, Is.EqualTo(ItemTemplateEngine.Script));
        Assert.That(renderer.RenderItemTemplate(NewBridge()), Is.EqualTo("hello"));
    }

    [UnitTestAttribute(
        Identifier = "23f0009b-1b05-48ad-acd4-74ee551eab8a",
        Purpose = "Render one lazily compiled variant from concurrent callers",
        PostCondition = "All callers share one renderer while their script state and traces are independent")]
    [Test]
    public void ConcurrentCallsBindOneRendererAndUseFreshBridges()
    {
        Write(Counter);
        using var catalog = CreateCatalog();
        catalog.Capture();
        var results = new ItemTemplateRenderer[16];
        Parallel.For(0, results.Length, index =>
        {
            var renderer = catalog.Resolve("Requirement");
            var bridge = NewBridge();
            Assert.That(renderer.RenderItemTemplate(bridge), Is.EqualTo("A1|B2|C3"));
            Assert.That(bridge.Traces, Is.EqualTo(new[] { "setup", "A", "B", "C" }));
            results[index] = renderer;
        });
        Assert.That(results.Distinct().Count(), Is.EqualTo(1));
    }

    private sealed class InterruptedPublisher(MockFileSystem fs) : LocalFileSystemPlugin(fs)
    {
        public override void MoveFile(string sourcePath, string destinationPath, bool overwrite = false) =>
            throw new IOException("Publication interrupted");
    }

    [UnitTestAttribute(
        Identifier = "afca8108-9dee-43e2-a4d5-55f4d0b43f2b",
        Purpose = "Simulate a failure at the final manifest switch",
        PostCondition = "The prior manifest and assembly remain the active publication")]
    [Test]
    public void InterruptedPublicationKeepsLastGoodSet()
    {
        Write("valid");
        var published = store.Publish();
        byte[] before = files.ReadAllBytes(published.Path);
        var broken = new CompiledTemplateStore(config, new InterruptedPublisher(fs), compiler, trust);
        Assert.Throws<IOException>(() => broken.Publish());
        Assert.That(files.ReadAllBytes(published.Path), Is.EqualTo(before));
        using var catalog = CreateCatalog();
        Assert.That(catalog.Resolve("Requirement").Engine, Is.EqualTo(ItemTemplateEngine.Precompiled));
    }

    [UnitTestAttribute(
        Identifier = "cb9bd440-7ca9-49fc-90d2-c3f3072688ef",
        Purpose = "Compile and render all embedded item template variants against identical sample items across formats",
        PostCondition = "Scripts, generated code and precompiled assemblies yield identical content and ordered trace evidence")]
    [Test]
    public void AllShippedTemplatesAgreeWithScriptingEngine()
    {
        const string prefix = "RoboClerk.Core.ItemTemplates.";
        var assembly = typeof(ItemTemplateCompiler).Assembly;
        var sources = new List<(string Format, string Stem, string Text)>();
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var parts = resource[prefix.Length..].Split('.');
            using var stream = assembly.GetManifestResourceStream(resource);
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            var bytes = buffer.ToArray();
            fs.AddFile(files.Combine(root, ItemTemplatePaths.Relative(parts[0], parts[1])), new MockFileData(bytes));
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true);
            sources.Add((parts[0], parts[1], reader.ReadToEnd()));
        }

        Assert.That(sources.Count, Is.EqualTo(36));
        var published = store.Publish();
        Assert.That(published.TemplateCount, Is.EqualTo(36));
        Assert.That(published.Formats, Is.EquivalentTo(new[] { "ASCIIDOC", "HTML", "DOCX" }));

        foreach (var group in sources.GroupBy(item => item.Format))
        {
            config.OutputFormat.Returns(group.Key);
            using var precompiled = CreateCatalog();
            using var dynamicCatalog = new ProjectItemTemplateCatalog(config, files, compiler, Substitute.For<ICompiledTemplateStore>());
            precompiled.Capture();
            Assert.That(precompiled.UsesOnlyShippedTemplates, Is.True);
            foreach (var template in group)
            {
                using var script = CompiledItemTemplate.Compile(template.Text);
                var dynamicRenderer = dynamicCatalog.Resolve(template.Stem);
                var renderer = precompiled.Resolve(template.Stem);
                var label = template.Format + "/" + template.Stem;
                Assert.That(dynamicRenderer.Engine, Is.EqualTo(ItemTemplateEngine.Dynamic), label);
                Assert.That(renderer.Engine, Is.EqualTo(ItemTemplateEngine.Precompiled), label);
                foreach (bool withLinks in new[] { false, true })
                {
                    var baseline = SampleBridge(template.Stem, withLinks);
                    string expected = script.Render(baseline);
                    foreach (var candidate in new[] { dynamicRenderer, renderer })
                    {
                        var actual = SampleBridge(template.Stem, withLinks);
                        Assert.That(candidate.RenderItemTemplate(actual), Is.EqualTo(expected), label);
                        Assert.That(actual.Traces, Is.EqualTo(baseline.Traces), label);
                    }
                }
            }
        }
    }

    private ScriptingBridge SampleBridge(string stem, bool withLinks)
    {
        LinkedItem item = stem.Split('_')[0] switch
        {
            "Anomaly" => new AnomalyItem(),
            "DocContent" => new DocContentItem { DocContent = "@@Document:Title()@@" },
            "Eliminated" => new EliminatedLinkedItem(),
            "Requirement" => new RequirementItem(RequirementType.SoftwareRequirement) { RequirementDescription = "= Heading\n\nDetails" },
            "Risk" => new RiskItem { RiskControlMeasure = withLinks ? "Monitor" : "" },
            "SOUP" => new SOUPItem { SOUPInstalledByUser = withLinks, SOUPPerformanceCritical = withLinks },
            "SoftwareSystemTest" => new SoftwareSystemTestItem(),
            "UnitTest" => new UnitTestItem(),
            _ => throw new ArgumentException(stem)
        };
        item.ItemID = "21";
        item.ItemTitle = "Sample";
        var bridge = NewBridge();
        var tag = "@@SLMS:SWR(showResults=" + withLinks + ")@@";
        bridge.Tag = new RoboClerkTextTag(0, tag.Length, tag, true);
        if (withLinks)
        {
            var parent = new RequirementItem(RequirementType.SoftwareRequirement) { ItemID = "22", ItemTitle = "Parent" };
            bridge.Sources.GetItem("22").Returns(parent);
            var link = item switch
            {
                RequirementItem => ItemLinkType.Parent,
                RiskItem => ItemLinkType.RiskControl,
                SoftwareSystemTestItem => ItemLinkType.Tests,
                UnitTestItem when stem.EndsWith("_brief", StringComparison.Ordinal) => ItemLinkType.UnitTests,
                _ => ItemLinkType.Related
            };
            item.AddLinkedItem(new ItemLink("22", link));
        }
        bridge.Item = item;
        bridge.Items = [item];
        return bridge;
    }

    [UnitTestAttribute(
        Identifier = "608ef257-eeed-4c7f-97a8-697cee079103",
        Purpose = "Use CLI precompilation independently of data sources and load it in a new DI scope",
        PostCondition = "The registered resolver uses a compiled project template and leaves existing output alone")]
    [Test]
    public void CliPrecompileUsesConfiguredFolderWithoutDocumentServices()
    {
        Write(Counter);
        var output = TestingHelpers.ConvertFilePath(@"C:\output\existing.txt");
        files.WriteAllText(output, "preserve");
        Assert.That(Program.PrecompileTemplates(config, files), Is.Zero);
        using var services = new ServiceCollection()
            .AddSingleton(config)
            .AddSingleton<IFileProviderPlugin>(files)
            .AddSingleton(trust)
            .AddItemTemplates()
            .BuildServiceProvider();
        var resolver = services.GetRequiredService<IItemTemplateResolver>();
        Assert.That(resolver.Resolve("Requirement").Engine, Is.EqualTo(ItemTemplateEngine.Precompiled));
        Assert.That(files.ReadAllText(output), Is.EqualTo("preserve"));
    }

    [UnitTestAttribute(
        Identifier = "b2e1afc6-cbdd-48d3-bf16-b6417a70968f",
        Purpose = "Verify bounded remote capture and distinguish absence from a failed read",
        PostCondition = "Reads stop after capture, absent variants fail on use and a storage failure rejects a replacement")]
    [Test]
    public void RemoteCatalogFreezesSourcesAndPropagatesStorageErrors()
    {
        var provider = Substitute.For<IFileProviderPlugin, IVersionedFileProvider>();
        var remote = (IVersionedFileProvider)provider;
        provider.Combine(Arg.Any<string[]>()).Returns(call => string.Join("/", call.Arg<string[]>()));
        var noArtifacts = Substitute.For<ICompiledTemplateStore>();
        int readers = 0, maxReaders = 0, calls = 0;
        bool offline = false;
        remote.ReadBytesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => Read(call.Arg<string>()));
        async Task<byte[]> Read(string name)
        {
            Interlocked.Increment(ref calls);
            int active = Interlocked.Increment(ref readers);
            try
            {
                lock (provider)
                    maxReaders = Math.Max(maxReaders, active);
                await Task.Yield();
                if (offline)
                    throw new UnauthorizedAccessException("unavailable");
                if (!name.EndsWith("Requirement.html", StringComparison.Ordinal))
                    throw new FileNotFoundException(name);
                return Encoding.UTF8.GetBytes("original");
            }
            finally
            {
                Interlocked.Decrement(ref readers);
            }
        }

        using var catalog = new ProjectItemTemplateCatalog(config, provider, compiler, noArtifacts);
        catalog.Capture();
        int captured = calls;
        Assert.That(maxReaders, Is.InRange(1, 4));
        offline = true;
        Assert.That(catalog.Resolve("Requirement").RenderItemTemplate(NewBridge()), Is.EqualTo("original"));
        Assert.Throws<FileNotFoundException>(() => catalog.Resolve("SOUP"));
        Assert.That(calls, Is.EqualTo(captured));
        using var replacement = new ProjectItemTemplateCatalog(config, provider, compiler, noArtifacts);
        var error = Assert.Throws<IOException>(() => replacement.Capture());
        Assert.That(error.InnerException, Is.TypeOf<UnauthorizedAccessException>());
    }

    [UnitTestAttribute(
        Identifier = "f24d86d2-bbe9-407e-bcc5-606fb90b20b1",
        Purpose = "Verify a project load cannot publish a mix of item template revisions",
        PostCondition = "Changes between the capture passes reject the candidate before any rendering")]
    [Test]
    public void SourceEditDuringCaptureRejectsCandidate()
    {
        Write("old");
        var artifacts = Substitute.For<ICompiledTemplateStore>();
        artifacts.Read("DOCX").Returns(_ =>
        {
            Write("changed");
            return (CompiledTemplateSet)null;
        });
        using var candidate = new ProjectItemTemplateCatalog(config, files, compiler, artifacts);
        var error = Assert.Throws<IOException>(() => candidate.Capture());
        Assert.That(error.Message, Does.Contain("Requirement.html"));
        Assert.That(candidate.UsedStems, Is.Empty);
    }

    [UnitTestAttribute(
        Identifier = "c047dddf-0e82-4064-aa3c-78977699618d",
        Purpose = "Verify a custom template records different links based on the current item",
        PostCondition = "Changing state on the same renderer changes the observed parent link exactly once")]
    [Test]
    public void ConditionalTracingIsAnExecutionDecision()
    {
        const string source = """
            [csx:
                using RoboClerk;
                var requirement = (RequirementItem)Item;
                AddTrace(requirement.ItemID);
                if (requirement.RequirementState == "Approved")
                    GetLinkedField(requirement, ItemLinkType.Parent);
            ][csx:requirement.ItemID]
            """;
        CheckEngines(source, render =>
        {
            var bridge = SampleBridge("Requirement", true);
            ((RequirementItem)bridge.Item).RequirementState = "Draft";
            Assert.That(render(bridge), Is.EqualTo("21"));
            ((RequirementItem)bridge.Item).RequirementState = "Approved";
            Assert.That(render(bridge), Is.EqualTo("21"));
            Assert.That(bridge.Traces, Is.EqualTo(new[] { "21", "21", "22" }));
        });
    }

    [UnitTestAttribute(
        Identifier = "3ffe7974-74e9-4414-abff-207c1609c61b",
        Purpose = "Roll back generated renderers independently of document calculations",
        PostCondition = "Script mode reads neither the published artifacts nor the code generator and uses pinned source in reading order")]
    [Test]
    public void ScriptOverrideBypassesGeneratedCodeAndRetainsPinnedSources()
    {
        Write(Counter);
        config.ConfigOverrideOrDefault("ItemTemplateEngine", "").Returns("Script");
        var artifacts = Substitute.For<ICompiledTemplateStore>();
        var generator = Substitute.For<IItemTemplateCompiler>();
        using var catalog = new ProjectItemTemplateCatalog(config, files, generator, artifacts);
        catalog.Capture();
        Write("after capture");
        var renderer = catalog.Resolve("Requirement");
        Assert.That(renderer.Engine, Is.EqualTo(ItemTemplateEngine.Script));
        Assert.That(renderer.RenderItemTemplate(NewBridge()), Is.EqualTo("A1|B2|C3"));
        artifacts.DidNotReceiveWithAnyArgs().Read(default);
        generator.DidNotReceiveWithAnyArgs().Compile(default);
    }
}
