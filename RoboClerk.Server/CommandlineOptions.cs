using CommandLine;

namespace RoboClerk.Server
{
    internal sealed class CommandlineOptions
    {
        // Single-item sequences make the parser reject a file switch without a path.
        [Option('c', "configurationFile", Min = 1, Max = 1, MetaValue = "PATH",
            HelpText = "Path to the RoboClerk configuration file.")]
        public IEnumerable<string> ConfigurationFile { get; set; } = [];

        [Option('s', "serverConfigurationFile", Min = 1, Max = 1, MetaValue = "PATH",
            HelpText = "Path to the server configuration file.")]
        public IEnumerable<string> ServerConfigurationFile { get; set; } = [];

        [Option('o', "options", Min = 1, MetaValue = "KEY=VALUE",
            HelpText = "Space-separated configuration overrides, for example -o Server.HttpPort=8080 OutputFormat=DOCX.")]
        public IEnumerable<string> ConfigurationOptions { get; set; } = [];

        // Otherwise CommandLineParser silently discards unbound values.
        [Value(0, Hidden = true)]
        public IEnumerable<string> UnexpectedArguments { get; set; } = [];
    }
}
