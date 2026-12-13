using CommandLine;
using CommandLine.Text;
using RoboClerk.Core.Configuration;

namespace RoboClerk.Server
{
    internal sealed record ServerCommandLine(
        string? ConfigurationFile, string? ServerConfigurationFile, Dictionary<string, string> Overrides)
    {
        // Help and version requests print once and finish without constructing a host.
        internal static ServerCommandLine? Parse(string[] args, TextWriter output)
        {
            // Parser-generated diagnostics can include raw tokens containing credentials.
            using var parser = new Parser(settings => settings.HelpWriter = null);
            var result = parser.ParseArguments<CommandlineOptions>(args);
            if (result is NotParsed<CommandlineOptions>)
            {
                var error = result.Errors.FirstOrDefault(e => e is not (HelpRequestedError or VersionRequestedError));
                if (error != null)
                    throw new ArgumentException(DescribeError(error));

                output.WriteLine(HelpText.AutoBuild(result));
                return null;
            }

            var options = result.Value;
            if (options.UnexpectedArguments.Any())
                throw new ArgumentException("Unexpected argument. Use -o KEY=VALUE for configuration overrides.");

            return new ServerCommandLine(
                ReadPath(options.ConfigurationFile, "--configurationFile"),
                ReadPath(options.ServerConfigurationFile, "--serverConfigurationFile"),
                ConfigurationOverrides.Parse(options.ConfigurationOptions));
        }

        private static string? ReadPath(IEnumerable<string> values, string option)
        {
            var path = values.SingleOrDefault();
            if (path != null && string.IsNullOrWhiteSpace(path))
                throw new ArgumentException($"Option '{option}' requires a file path.");
            return path;
        }

        private static string DescribeError(Error error) => error switch
        {
            UnknownOptionError unknown when IsOptionName(unknown.Token) =>
                $"Unknown server option '{unknown.Token}'. Use --help to list available options.",
            MissingValueOptionError missing => $"Option '--{missing.NameInfo.LongName}' requires a value.",
            RepeatedOptionError repeated => $"Option '--{repeated.NameInfo.LongName}' was specified more than once.",
            _ => "Invalid server arguments. Use --help to list available options."
        };

        private static bool IsOptionName(string name) =>
            name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
    }
}
