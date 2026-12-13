using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.Core;
using RoboClerk.Core.Configuration;
using RoboClerk.Server.Configuration;
using RoboClerk.Server.Controllers;
using RoboClerk.Server.Services;
using RoboClerk.Server.Services.Documents;
using RoboClerk.Server.Services.Projects;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    internal class TestServerServiceRegistration
    {
        [UnitTestAttribute(
            Identifier = "b5ef6c09-d9a1-4702-8bb0-de03b6ce5711",
            Purpose = "Validate the server dependencies and activate the Word controller without a web host",
            PostCondition = "The container shares both supplied configurations and the Word health action succeeds")]
        [Test]
        public void AddRoboClerkServer_UsesSuppliedConfigurationsAndResolvesWordController()
        {
            var server = new ServerConfiguration();
            var core = Substitute.For<IConfiguration>();
            using var root = new ServiceCollection()
                .AddRoboClerkServer(server, core)
                .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

            Assert.That(root.GetRequiredService<ServerConfiguration>(), Is.SameAs(server));
            Assert.That(root.GetRequiredService<IConfiguration>(), Is.SameAs(core));
            var controller = ActivatorUtilities.CreateInstance<WordAddInController>(root);
            Assert.That(controller.HealthCheck().Result, Is.TypeOf<OkObjectResult>());
        }

        [UnitTestAttribute(
            Identifier = "9f5998b7-db20-424f-9612-0ba668040c8b",
            Purpose = "Replace the server filesystem with a mock containing a local plugin file",
            PostCondition = "The local file provider reads the file through the registered filesystem")]
        [Test]
        public void LocalProvider_UsesRegisteredFileSystem()
        {
            var files = new MockFileSystem();
            var path = TestingHelpers.ConvertFilePath(@"C:\plugins\settings.toml");
            files.AddFile(path, new MockFileData("RetryCount = 3"));
            using var root = new ServiceCollection()
                .AddRoboClerkServer(new ServerConfiguration(), Substitute.For<IConfiguration>())
                .Replace(ServiceDescriptor.Singleton<IFileSystem>(files))
                .BuildServiceProvider();

            var provider = root.GetRequiredService<IFileProviderPlugin>();

            Assert.That(provider.ReadAllText(path), Is.EqualTo("RetryCount = 3"));
        }

        [UnitTestAttribute(
            Identifier = "c4f2a65e-0e7e-4799-a6e6-de58cd69644f",
            Purpose = "Create a project through the factory registered by the server",
            PostCondition = "The project shares the plugin loader and owns its settings, data sources and document services")]
        [Test]
        public void ProjectServices_UseProjectSettingsAndShareTheServerPluginLoader()
        {
            using var root = new ServiceCollection()
                .AddRoboClerkServer(new ServerConfiguration(), Substitute.For<IConfiguration>())
                .BuildServiceProvider();
            var files = Substitute.For<IFileProviderPlugin>();
            files.GetPathPrefix().Returns("sp://");
            var settings = Substitute.For<IConfiguration>();

            var factory = root.GetRequiredService<IProjectServiceProviderFactory>();
            using var project = (ServiceProvider)factory.Create(files, settings, "sp://site/project");

            Assert.That(project.GetRequiredService<IPluginLoader>(), Is.SameAs(root.GetRequiredService<IPluginLoader>()));
            Assert.That(project.GetRequiredService<IConfiguration>(), Is.SameAs(settings));
            var serverServices = root.GetRequiredService<IServiceProviderIsService>();
            var projectServices = project.GetRequiredService<IServiceProviderIsService>();
            foreach (var type in new[] { typeof(IDataSources), typeof(TagRenderingService), typeof(DocumentProcessingService) })
            {
                Assert.That(serverServices.IsService(type), Is.False, type.Name);
                Assert.That(projectServices.IsService(type), Is.True, type.Name);
            }
        }
    }
}
