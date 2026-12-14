using CommandLine;
using System.Collections.Generic;

namespace RoboClerk
{
    internal class CommandlineOptions
    {
        [Option('c', "configurationFile", Required = false, HelpText = "Indicate the location of the RoboClerk configuration file.")]
        public string ConfigurationFile { get; set; }

        [Option('p', "projectFile", Required = false, HelpText = "Indicate the location of the RoboClerk project configuration file.")]
        public string ProjectConfigurationFile { get; set; }

        [Option('o', "options", Required = false, HelpText = "Space-separated configuration overrides, for example --options \"Redmine.Risk.fields.failure_mode=Description\"")]
        public IEnumerable<string> ConfigurationOptions { get; set; }

        [Option("precompile-templates", HelpText = "Compile local item templates for all available output formats, without generating documents.")]
        public bool PrecompileTemplates { get; set; }

        [Option("preview-data-source", HelpText = "Preview a data source plugin without generating documents. For example, --preview-data-source RedmineSLMSPlugin --item 1234,1250")]
        public string PreviewDataSource { get; set; }

        [Option("preview-mappings", HelpText = "Alias for --preview-data-source.")]
        public string PreviewMappings { get; set; }

        [Option("item", HelpText = "One item ID or a comma-separated list of item IDs to preview.")]
        public string PreviewItems { get; set; }

        [Option("preview-json", HelpText = "Write the data source preview as JSON to standard output.")]
        public bool PreviewJson { get; set; }

        public bool PreviewRequested => PreviewDataSource != null || PreviewMappings != null || PreviewItems != null || PreviewJson;
    }
}
