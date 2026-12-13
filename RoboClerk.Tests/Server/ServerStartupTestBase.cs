using Microsoft.AspNetCore.Builder;
using NLog;
using NUnit.Framework;
using RoboClerk.Server;
using RoboClerk.Server.Configuration;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Threading.Tasks;
using ServerProgram = global::Program;

namespace RoboClerk.Tests.Server
{
    [NonParallelizable]
    public abstract class ServerStartupTestBase
    {
        protected static readonly string ServerPath = TestingHelpers.ConvertFilePath(@"C:\startup tests\server.toml");
        protected static readonly string CorePath = TestingHelpers.ConvertFilePath(@"C:\startup tests\core.toml");
        protected MockFileSystem Files { get; private set; }

        private ServerTestEnvironment environment;
        private WebApplication app;

        [SetUp]
        public void SetUpStartup()
        {
            Files = new MockFileSystem();
            environment = new ServerTestEnvironment();
        }

        [TearDown]
        public async Task TearDownStartup()
        {
            try
            {
                if (app != null)
                    await app.DisposeAsync();
            }
            finally
            {
                app = null;
                environment.Dispose();
            }
        }

        protected WebApplication BuildServer(string serverToml, params string[] options)
        {
            Files.AddFile(CorePath, new MockFileData(ProjectConfigurationTestData.BaseConfigurationToml));
            Files.AddFile(ServerPath, new MockFileData(serverToml));
            string[] args = ["-s", ServerPath, "-c", CorePath];
            return BuildWithArguments(options.Length == 0 ? args : [.. args, "-o", .. options]);
        }

        protected WebApplication BuildWithArguments(params string[] args)
        {
            var commandLine = ServerCommandLine.Parse(args, TextWriter.Null);
            Assert.That(commandLine, Is.Not.Null);
            var options = new WebApplicationOptions
            {
                // Under NUnit the entry assembly is the test host, so specify where MVC should find controllers.
                ApplicationName = typeof(ServerConfiguration).Assembly.GetName().Name
            };
            app = ServerProgram.BuildApplication(commandLine, Files, LogManager.GetLogger("ServerStartupTests"), options);
            return app;
        }
    }
}
