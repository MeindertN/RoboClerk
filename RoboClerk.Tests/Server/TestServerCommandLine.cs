using NUnit.Framework;
using RoboClerk.Server;
using System;
using System.IO;
using ServerProgram = global::Program;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    [NonParallelizable]
    internal class TestServerCommandLine
    {
        [UnitTestAttribute(
            Identifier = "5cea85dd-9788-480a-8b9d-44367a89355a",
            Purpose = "Use long switches with attached file paths and a group of overrides between them",
            PostCondition = "Both paths are selected and the parser keeps an empty value and the last value for a repeated key")]
        [Test]
        public void AttachedPathsAndOverrides_AreBoundToTheirOwnSwitches()
        {
            var commandLine = ServerCommandLine.Parse(
                ["--configurationFile=core.toml", "-o", "Flag=", "Mapping=a", ",", "Mapping=b=c",
                 "--serverConfigurationFile=server.toml"], TextWriter.Null);

            Assert.That(commandLine.ConfigurationFile, Is.EqualTo("core.toml"));
            Assert.That(commandLine.ServerConfigurationFile, Is.EqualTo("server.toml"));
            Assert.That(commandLine.Overrides, Has.Count.EqualTo(2));
            Assert.That(commandLine.Overrides["Flag"], Is.Empty);
            Assert.That(commandLine.Overrides["Mapping"], Is.EqualTo("b=c"));
        }

        [UnitTestAttribute(
            Identifier = "b4d10b74-1948-4b87-9779-6460127defde",
            Purpose = "Pass switches without values including a missing file path immediately before another switch",
            PostCondition = "The parser identifies each incomplete switch instead of using defaults or consuming the next switch")]
        [Test]
        public void MissingValues_IdentifyTheIncompleteOption()
        {
            Assert.That(Reject("-s", "-c", "core.toml"), Does.Contain("--serverConfigurationFile"));
            Assert.That(Reject("--configurationFile"), Does.Contain("--configurationFile"));
            Assert.That(Reject("-o"), Does.Contain("--options"));
            Assert.That(Reject("-c", "   "), Does.Contain("--configurationFile"));
        }

        [UnitTestAttribute(
            Identifier = "92cc0b9a-d210-4453-9282-07c1299299c2",
            Purpose = "Repeat a configuration file switch and pass a positional argument outside the options list",
            PostCondition = "The server rejects ambiguous input without disclosing argument values")]
        [Test]
        public void RepeatedSwitchAndStrayArgument_FailWithoutEchoingValues()
        {
            Assert.That(Reject("-s", "first.toml", "-s", "second.toml"),
                Does.Contain("--serverConfigurationFile").And.Not.Contain("second.toml"));
            Assert.That(Reject("unbound-value"), Does.Contain("-o").And.Not.Contain("unbound-value"));
        }

        [UnitTestAttribute(
            Identifier = "199991d0-af23-4bcb-b93e-fe914a0f0a08",
            Purpose = "Report invalid switches and malformed overrides without printing credentials",
            PostCondition = "The diagnostic omits the dummy credential and neither console stream receives raw parser output")]
        [Test]
        public void InvalidArguments_KeepCredentialsOutOfDiagnostics()
        {
            const string secret = "private-test-value";
            var (output, error) = CaptureConsole(() =>
            {
                Assert.That(Reject("--unknown=" + secret), Does.Contain("unknown").And.Not.Contain(secret));
                Assert.That(Reject("--invalid:" + secret), Does.Not.Contain(secret));
                Assert.That(Reject("-o", "SPClientSecret=" + secret, "broken-token"), Does.Not.Contain(secret));
                Assert.That(Reject("-o", " =" + secret), Does.Not.Contain(secret));
                Assert.That(Reject("-o", "=" + secret), Does.Not.Contain(secret));
                Assert.That(Reject("-o", secret), Does.Not.Contain(secret));
            });

            Assert.That(output, Is.Empty);
            Assert.That(error, Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "83ee1071-3335-47ce-aac6-3023b1daa59e",
            Purpose = "Invoke the server entry point with a malformed override after a credential",
            PostCondition = "The server exits with code one and prints only a sanitized error to standard error")]
        [Test]
        public void InvalidOverride_ExitsWithSanitizedError()
        {
            var (output, error) = CaptureConsole(() =>
                Assert.That(ServerProgram.Main(["-o", "SPClientSecret=dummy-secret", "broken-token"]), Is.EqualTo(1)));

            Assert.That(output, Is.Empty);
            Assert.That(error, Does.Contain("position 2").And.Contain("<IDENTIFIER>=<VALUE>")
                .And.Not.Contain("dummy-secret").And.Not.Contain("broken-token"));
        }

        [UnitTestAttribute(
            Identifier = "a0f3c880-2c18-4513-8ea6-16bbb2a287c1",
            Purpose = "Request server usage without any configuration files",
            PostCondition = "The server lists the supported switches on standard output and exits successfully")]
        [Test]
        public void Help_PrintsOptionsWithoutStarting()
        {
            var (output, error) = CaptureConsole(() => Assert.That(ServerProgram.Main(["--help"]), Is.Zero));

            Assert.That(error, Is.Empty);
            Assert.That(output, Does.Contain("--configurationFile")
                .And.Contain("--serverConfigurationFile").And.Contain("--options"));
        }

        [UnitTestAttribute(
            Identifier = "48678271-f874-4271-8dec-231fab0d5f3f",
            Purpose = "Request version information without any configuration files",
            PostCondition = "The server prints its version without help text and exits successfully")]
        [Test]
        public void Version_PrintsVersionWithoutStarting()
        {
            var (output, error) = CaptureConsole(() => Assert.That(ServerProgram.Main(["--version"]), Is.Zero));

            Assert.That(error, Is.Empty);
            Assert.That(output, Does.Match(@"\d+\.\d+").And.Not.Contain("--options"));
        }

        private static (string Output, string Error) CaptureConsole(Action action)
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            var originalOutput = Console.Out;
            var originalError = Console.Error;
            try
            {
                Console.SetOut(output);
                Console.SetError(error);
                action();
                return (output.ToString(), error.ToString());
            }
            finally
            {
                Console.SetOut(originalOutput);
                Console.SetError(originalError);
            }
        }

        private static string Reject(params string[] args)
        {
            using var output = new StringWriter();
            var error = Assert.Throws<ArgumentException>(() => ServerCommandLine.Parse(args, output));
            Assert.That(output.ToString(), Is.Empty);
            return error.Message;
        }
    }
}
