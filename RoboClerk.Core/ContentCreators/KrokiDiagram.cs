using RoboClerk.Core.Configuration;
using RoboClerk.Core;
using RoboClerk.Core.DocxSupport;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RoboClerk.ContentCreators
{
    public interface IWebResources
    {
        Task<byte[]> DownloadImageAsync(string url, string diagramSource, CancellationToken cancellationToken = default);
    }

    public class WebResources : IWebResources
    {
        private static readonly HttpClient _httpClient = new HttpClient()
        {
            Timeout = TimeSpan.FromSeconds(30) // Set a reasonable timeout
        };
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private readonly HttpClient httpClient;

        public WebResources() : this(_httpClient)
        {
        }

        internal WebResources(HttpClient httpClient)
        {
            this.httpClient = httpClient;
        }

        public async Task<byte[]> DownloadImageAsync(string url, string diagramSource, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(url))
                throw new ArgumentException("URL must not be empty", nameof(url));

            try
            {
                logger.Debug($"Requesting diagram image from {url}");
                using var body = new StringContent(diagramSource, Encoding.UTF8, "text/plain");
                using var response = await httpClient.PostAsync(url, body, cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                logger.Error($"HTTP request failed when downloading from Kroki: {ex.Message}");
                throw new Exception($"Failed to download diagram from Kroki service. The service may be temporarily unavailable. Error: {ex.Message}", ex);
            }
            catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException || cancellationToken.IsCancellationRequested)
            {
                logger.Error($"Request to Kroki service timed out: {ex.Message}");
                throw new Exception("Request to Kroki service timed out. The service may be temporarily unavailable or experiencing high load.", ex);
            }
            catch (Exception ex)
            {
                logger.Error($"Unexpected error when downloading from Kroki: {ex.Message}");
                throw new Exception($"Unexpected error occurred while downloading diagram from Kroki service: {ex.Message}", ex);
            }
        }
    }

    internal class KrokiDiagram : ContentCreatorBase
    {
        private readonly IFileProviderPlugin fileSystem;
        private readonly IWebResources webResources;

        public KrokiDiagram(IDataSources data, ITraceabilityAnalysis analysis, IConfiguration conf, IFileProviderPlugin fs, IWebResources webRes)
            : base(data, analysis, conf)
        {
            fileSystem = fs;
            webResources = webRes;
        }

        /// <summary>
        /// Static metadata for the KrokiDiagram content creator
        /// </summary>
        public static ContentCreatorMetadata StaticMetadata { get; } = new ContentCreatorMetadata(
            "Web",
            "Kroki Diagram",
            "Generates diagrams using the Kroki web service (PlantUML, GraphViz, Mermaid, and many more)")
        {
            Category = "Diagrams & Visualization",
            Tags = new List<ContentCreatorTag>
            {
                new ContentCreatorTag("KrokiDiagram", "Generates a diagram from embedded diagram source code", "KrokiDiagram")
                {
                    Category = "Diagram Generation",
                    Description = "Sends diagram source code to the Kroki web service (https://kroki.io) and embeds the resulting image in the document. " +
                        "The diagram source code should be placed between the opening and closing tags. " +
                        "Supports PlantUML, GraphViz, Mermaid, Ditaa, BlockDiag, SeqDiag, ActDiag, NwDiag, C4-PlantUML, and many other diagram types. " +
                        "The generated image is automatically saved to the media directory and referenced in the document. " +
                        "If the Kroki service is unavailable, an error message is displayed instead of breaking the document generation.",
                    Parameters = new List<ContentCreatorParameter>
                    {
                        new ContentCreatorParameter("type", 
                            "Type of diagram (e.g., plantuml, graphviz, mermaid, ditaa, etc.)", 
                            ParameterValueType.String, required: false, defaultValue: "plantuml")
                        {
                            AllowedValues = new List<string> { "plantuml", "graphviz", "mermaid", "ditaa", "blockdiag", "seqdiag", "actdiag", "nwdiag", "c4plantuml" },
                            ExampleValue = "plantuml",
                            Description = "Specifies the diagram syntax/format. Defaults to 'plantuml' if not specified."
                        },
                        new ContentCreatorParameter("format", 
                            "Output image format", 
                            ParameterValueType.String, required: false, defaultValue: "png")
                        {
                            AllowedValues = new List<string> { "png", "svg", "base64", "text", "utext", "pdf" },
                            ExampleValue = "png",
                            Description = "Image format for the generated diagram. PNG is recommended for compatibility."
                        },
                        new ContentCreatorParameter("xDim", 
                            "Width of the image", 
                            ParameterValueType.String, required: false)
                        {
                            ExampleValue = "600",
                            Description = "Width of the image in pixels (or other units if specified)."
                        },
                        new ContentCreatorParameter("yDim", 
                            "Height of the image", 
                            ParameterValueType.String, required: false)
                        {
                            ExampleValue = "400",
                            Description = "Height of the image in pixels (or other units if specified)."
                        },
                        new ContentCreatorParameter("caption", 
                            "Caption text to display with the diagram", 
                            ParameterValueType.String, required: false)
                        {
                            ExampleValue = "System Architecture Diagram",
                            Description = "Optional caption displayed below/alongside the diagram"
                        },
                        new ContentCreatorParameter("payload", 
                            "Raw diagram source code", 
                            ParameterValueType.MultiLineString, required: false, encoding: ParameterEncoding.Base64)
                        {
                            ExampleValue = "@startuml\nAlice -> Bob: Hello\n@enduml",
                            Description = "If provided, this raw diagram source code is used instead of the tag contents."
                        }
                    },
                    ExampleUsage = "@@Web:KrokiDiagram(type=plantuml,format=png,caption=Example Diagram,xDim=500)\n@startuml\nAlice -> Bob: Hello\n@enduml\n@@"
                }
            }
        };

        public override ContentCreatorMetadata GetMetadata() => StaticMetadata;

        public override string GetContent(IRoboClerkTag tag, DocumentConfig doc)
        {
            //we are hardcoding the kroki URL for now
            string krokiURL = "https://kroki.io";

            string krokiPayload = tag.GetParameterOrDefault("payload", string.Empty);
            if (string.IsNullOrEmpty(krokiPayload))
            {
                krokiPayload = tag.Contents;
                if (tag is RoboClerkDocxTag docxTag)
                {
                    krokiPayload = docxTag.OriginalContents;
                    if (docxTag.OriginalContainsDrawing || krokiPayload.TrimStart().StartsWith("Diagram Error:", StringComparison.Ordinal))
                        krokiPayload = string.Empty;
                }
            }
            else
            {
                krokiPayload = Encoding.UTF8.GetString(Convert.FromBase64String(krokiPayload));
            }

            if (string.IsNullOrWhiteSpace(krokiPayload))
                throw new InvalidOperationException("The Kroki tag has no saved diagram source. Restore the original source or set the payload parameter.");

            string diagramType = tag.GetParameterOrDefault("type", "plantuml");
            string imageFormat = tag.GetParameterOrDefault("format", "png");
            string imageCaption = tag.GetParameterOrDefault("caption", string.Empty);
            string xDim = tag.GetParameterOrDefault("xDim", string.Empty);
            string yDim = tag.GetParameterOrDefault("yDim", string.Empty);
            logger.Debug($"Retrieving an image from the kroki server \"{krokiURL}\". Diagram type: {diagramType}. Image format: {imageFormat}. With the following caption: \"{imageCaption}\".");
            
            try
            {
                //download the image and save it to the media directory with timeout
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var endpoint = $"{krokiURL}/{Uri.EscapeDataString(diagramType)}/{Uri.EscapeDataString(imageFormat)}";
                byte[] imagebytes = webResources.DownloadImageAsync(endpoint, krokiPayload, cts.Token).GetAwaiter().GetResult();
                string imagetag = string.Empty;
                if (configuration.OutputFormat.ToUpper() == "HTML" || configuration.OutputFormat.ToUpper() == "DOCX")
                {
                    string mimeType = "image/png";
                    if (imageFormat.Equals("svg", StringComparison.OrdinalIgnoreCase))
                    {
                        mimeType = "image/svg+xml";
                    }
                    else if (!imageFormat.Equals("png", StringComparison.OrdinalIgnoreCase))
                    {
                        mimeType = $"image/{imageFormat.ToLower()}";
                    }

                    string base64Image = Convert.ToBase64String(imagebytes);
                    string sizeAttrs = string.Empty;
                    if (!string.IsNullOrEmpty(xDim)) sizeAttrs += $" width=\"{xDim}\"";
                    if (!string.IsNullOrEmpty(yDim)) sizeAttrs += $" height=\"{yDim}\"";

                    imagetag = $"<img src=\"data:{mimeType};base64,{base64Image}\" alt=\"{imageCaption}\"{sizeAttrs} />";
                    if (imageCaption != string.Empty)
                    {
                        imagetag = $"{imagetag}\n<figcaption>{imageCaption}</figcaption>";
                    }
                    return imagetag;
                }

                //determine the file path for the output
                string toplineDir = fileSystem.GetFileName(configuration.MediaDir);
                string targetDir = fileSystem.Combine(configuration.OutputDir, toplineDir);
                string fileName = $"{Guid.NewGuid():N}.{imageFormat}";
                string filePath = $"{targetDir}/{fileName}";
                fileSystem.WriteAllBytes(filePath, imagebytes);

                string attributes = imageCaption;
                if (!string.IsNullOrEmpty(xDim))
                {
                    if (!string.IsNullOrEmpty(attributes)) attributes += ",";
                    attributes += $"width={xDim}";
                }
                if (!string.IsNullOrEmpty(yDim))
                {
                    if (!string.IsNullOrEmpty(attributes)) attributes += ",";
                    attributes += $"height={yDim}";
                }

                imagetag = $"image::{toplineDir}/{fileName}[{attributes}]";
                if (imageCaption != string.Empty)
                {
                    imagetag = $".{imageCaption}\n{imagetag}";
                }
                return imagetag;
            }
            catch (Exception ex)
            {
                logger.Error($"Failed to generate Kroki diagram: {ex.Message}");
                
                // Return a fallback representation instead of throwing
                string fallbackContent = $"[Diagram unavailable: {ex.Message}]";
                
                if (configuration.OutputFormat.ToUpper() == "HTML" || configuration.OutputFormat.ToUpper() == "DOCX")
                {
                    return $"<div class=\"diagram-error\" style=\"border: 1px solid #ff0000; padding: 10px; background-color: #ffe6e6;\">" +
                           $"<strong>Diagram Error:</strong> {fallbackContent}" +
                           (imageCaption != string.Empty ? $"<br><em>Caption: {imageCaption}</em>" : "") +
                           "</div>";
                }
                else if(configuration.OutputFormat.ToUpper() == "ASCIIDOC")
                {
                    string errorBlock = $"[ERROR]\n====\nDiagram Error: {fallbackContent}";
                    if (imageCaption != string.Empty)
                    {
                        errorBlock += $"\nCaption: {imageCaption}";
                    }
                    errorBlock += "\n====";
                    return errorBlock;
                }
                else
                {
                    return fallbackContent;
                }
            }
        }
    }
}
