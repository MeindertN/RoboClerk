using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.ContentCreators;
using RoboClerk.Core;
using RoboClerk.Core.Configuration;
using System;
using System.Linq;

namespace RoboClerk.Tests
{
    [TestFixture]
    public class TestContentCreatorRegistration
    {
        [UnitTestAttribute(
            Identifier = "6d0e2457-8759-42c2-86a2-07e6cd932d9a",
            Purpose = "Create a content creator factory without a project service provider",
            PostCondition = "Construction identifies the missing service provider before any creator lookup")]
        [Test]
        public void ContentCreatorFactory_MissingServiceProvider_RejectsConstruction()
        {
            var error = Assert.Throws<ArgumentNullException>(() =>
                new ContentCreatorFactory(null, Substitute.For<ITraceabilityAnalysis>()));

            Assert.That(error.ParamName, Is.EqualTo("serviceProvider"));
        }

        private static ServiceProvider CreateProject(string creatorName)
        {
            var analysis = Substitute.For<ITraceabilityAnalysis>();
            analysis.GetTraceEntityForAnyProperty("REQ")
                .Returns(new TraceEntity(creatorName, "Requirement", "REQ", TraceEntityType.Truth));
            return new ServiceCollection()
                .AddSingleton(analysis)
                .AddSingleton(Substitute.For<IConfiguration>())
                .AddSingleton(Substitute.For<IDataSources>())
                .AddContentCreators()
                .BuildServiceProvider();
        }

        [UnitTestAttribute(
            Identifier = "c0628ee4-dff9-4a34-ba78-706a32c9fefe",
            Purpose = "Use the same trace abbreviation for different requirement types in two projects",
            PostCondition = "Each factory continues to use its own project mappings when sharing the creator catalog")]
        [Test]
        public void CreateContentCreator_SharedAbbreviation_ResolvesWithinEachProject()
        {
            using var first = CreateProject(nameof(SystemRequirement));
            using var second = CreateProject(nameof(SoftwareRequirement));
            var system = first.GetRequiredService<IContentCreatorFactory>();
            var software = second.GetRequiredService<IContentCreatorFactory>();

            Assert.That(system.CreateContentCreator(DataSource.SLMS, "REQ"), Is.TypeOf<SystemRequirement>());
            Assert.That(software.CreateContentCreator(DataSource.SLMS, "REQ"), Is.TypeOf<SoftwareRequirement>());
            Assert.That(system.CreateContentCreator(DataSource.SLMS, "REQ"), Is.TypeOf<SystemRequirement>());
        }

        [UnitTestAttribute(
            Identifier = "df2f5f86-fa3d-4e17-a5db-25c4e46b482c",
            Purpose = "Resolve a named creator with an absent or unknown name or a name reserved for a built-in source",
            PostCondition = "Every invalid lookup reports a creator error without resolving an unrelated source")]
        [Test]
        public void CreateContentCreator_InvalidNamedLookup_ReportsMissingCreator()
        {
            using var provider = CreateProject(nameof(SoftwareRequirement));
            var factory = provider.GetRequiredService<IContentCreatorFactory>();
            foreach (var id in new[] { null, "Missing", nameof(PostLayout) })
            {
                var error = Assert.Throws<InvalidOperationException>(() => factory.CreateContentCreator(DataSource.Source, id));
                Assert.That(error.Message, Does.Contain("No content creator found for source 'Source'"));
            }
        }

        [UnitTestAttribute(
            Identifier = "4b58d57e-b368-4c14-b704-0ff4a1e1a16f",
            Purpose = "Register built-in creators twice and build two independent project containers",
            PostCondition = "Each provider has its own singleton factory, one registration per creator and fresh transient instances")]
        [Test]
        public void AddContentCreators_SeparateProviders_RespectsCreatorAndFactoryLifetimes()
        {
            var services = new ServiceCollection();
            services.AddSingleton(Substitute.For<ITraceabilityAnalysis>());
            services.AddContentCreators().AddContentCreators();

            using var first = services.BuildServiceProvider();
            using var second = services.BuildServiceProvider();
            var factory = first.GetRequiredService<IContentCreatorFactory>();
            Assert.That(first.GetRequiredService<IContentCreatorFactory>(), Is.SameAs(factory));
            Assert.That(second.GetRequiredService<IContentCreatorFactory>(), Is.Not.SameAs(factory));
            Assert.That(first.GetServices<PostLayout>().Count(), Is.EqualTo(1));
            var post = factory.CreateContentCreator(DataSource.Post);
            Assert.That(post, Is.TypeOf<PostLayout>());
            Assert.That(factory.CreateContentCreator(DataSource.Post), Is.Not.SameAs(post));
            Assert.That(first.GetRequiredService<IWebResources>(), Is.Not.SameAs(first.GetRequiredService<IWebResources>()));
        }

        [UnitTestAttribute(
            Identifier = "406bfa35-b80d-40e1-b24a-7380d2d93b4a",
            Purpose = "Resolve an internal content creator by name with a host-supplied web resource dependency",
            PostCondition = "The factory finds the diagram creator case-insensitively and registration preserves the supplied dependency")]
        [Test]
        public void AddContentCreators_NamedCreator_PreservesHostWebResources()
        {
            var web = Substitute.For<IWebResources>();
            var services = new ServiceCollection();
            services.AddSingleton(web);
            services.AddSingleton(Substitute.For<IConfiguration>());
            services.AddSingleton(Substitute.For<IDataSources>());
            services.AddSingleton(Substitute.For<ITraceabilityAnalysis>());
            services.AddSingleton(Substitute.For<IFileProviderPlugin>());
            services.AddContentCreators();

            using var provider = services.BuildServiceProvider();
            var factory = provider.GetRequiredService<IContentCreatorFactory>();
            var diagram = factory.CreateContentCreator(DataSource.Web, "krokidiagram");

            Assert.That(diagram, Is.TypeOf<KrokiDiagram>());
            Assert.That(provider.GetRequiredService<IWebResources>(), Is.SameAs(web));
        }
    }
}
