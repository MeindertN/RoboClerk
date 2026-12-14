using RoboClerk.Core.Configuration;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Projects;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services.Documents
{
    /// <summary>Accesses Word templates through the current project's file provider.</summary>
    internal sealed class TemplateService(IConfiguration configuration, IFileProviderPlugin fileProvider)
    {
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        // Configuration is immutable for this project's lifetime. Resolve logical IDs by full
        // configured path so equally named files in subdirectories cannot shadow one another.
        private readonly Lazy<Dictionary<string, DocumentConfig>> bindings = new(() =>
            GetDocxDocuments(configuration).ToDictionary(
                doc => ProjectPaths.NormalizePath(fileProvider.Combine(configuration.TemplateDir, doc.DocumentTemplate)),
                StringComparer.OrdinalIgnoreCase));

        internal void ValidateBindings()
        {
            var documents = bindings.Value.Values;
            if (documents.Select(doc => doc.RoboClerkID).Distinct().Count() != documents.Count)
                throw new InvalidDataException("Each Word document must have a distinct RoboClerk ID.");
        }

        private static bool IsDocx(string fileName) =>
            fileName.EndsWith(".docx", StringComparison.OrdinalIgnoreCase);

        public static IEnumerable<DocumentConfig> GetDocxDocuments(IConfiguration configuration) =>
            configuration.Documents.Where(document => IsDocx(document.DocumentTemplate));

        // Project configuration can specify a relative path. Downloads accept only a filename.
        public byte[] ReadConfiguredTemplate(DocumentConfig document) =>
            fileProvider.ReadAllBytes(fileProvider.Combine(configuration.TemplateDir, document.DocumentTemplate));

        public async Task<byte[]> GetTemplateFileContentAsync(string fileName, string? projectRevision = null,
            CancellationToken token = default)
        {
            if (string.IsNullOrEmpty(fileName))
                throw new ArgumentException("Filename cannot be empty");
            if (!IsDocx(fileName))
                throw new ArgumentException("Only .docx files are supported");
            if (fileName.Contains("..") || fileName.Contains('/') || fileName.Contains('\\'))
                throw new ArgumentException("Invalid filename: directory traversal not allowed");

            try
            {
                var path = fileProvider.Combine(configuration.TemplateDir, fileName);
                if (projectRevision != null && fileProvider is IVersionedFileProvider versioned)
                {
                    var before = await versioned.GetVersionAsync(path, token);
                    var bytes = await versioned.ReadBytesAsync(path, token);
                    bool stable;
                    if (before != null)
                        stable = before == await versioned.GetVersionAsync(path, token);
                    else
                    {
                        var after = await versioned.ReadBytesAsync(path, token);
                        stable = bytes.AsSpan().SequenceEqual(after);
                    }
                    token.ThrowIfCancellationRequested();
                    if (!stable)
                        throw new RenderConflictException($"Template '{fileName}' changed during download. Refresh again.", projectRevision);
                    return bytes;
                }
                if (!fileProvider.FileExists(path))
                    throw new FileNotFoundException($"Template file not found: {fileName}");

                return await fileProvider.ReadAllBytesAsync(path);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Failed to read template {FileName} for project {ProjectId}", fileName, configuration.ProjectID);
                throw;
            }
        }

        /// <summary>Tag requests identify a configured document by its full location.</summary>
        public (DocumentConfig? Document, string? Error) ResolveDocument(string documentPath)
        {
            var fileName = fileProvider.GetFileName(documentPath);
            if (string.IsNullOrEmpty(fileName))
                return (null, "Invalid document path: could not extract filename");

            var path = ProjectPaths.NormalizePath(documentPath);
            if (bindings.Value.TryGetValue(path, out var document))
                return (document, null);

            var expected = ProjectPaths.NormalizePath(configuration.TemplateDir);
            var actual = ProjectPaths.NormalizePath(fileProvider.GetDirectoryName(documentPath));
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                return (null, $"Document '{fileName}' is not in the template directory. Expected: '{expected}', Found: '{actual}'");

            return (null, $"Document '{fileName}' not found in project configuration");
        }

        public AvailableTemplateFilesResult GetAvailableTemplateFiles(bool includeConfiguredTemplates = false)
        {
            try
            {
                return ListTemplateFiles(includeConfiguredTemplates);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Failed to get available template files for project {ProjectId}", configuration.ProjectID);
                return new AvailableTemplateFilesResult { Error = $"Failed to get available template files: {ex.Message}" };
            }
        }

        private AvailableTemplateFilesResult ListTemplateFiles(bool includeConfiguredTemplates)
        {
            var configured = GetDocxDocuments(configuration)
                .Select(document => document.DocumentTemplate)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var directory = configuration.TemplateDir;
            var normalizedDirectory = ProjectPaths.NormalizePath(directory);
            var files = new List<TemplateFileInfo>();
            var unconfiguredCount = 0;

            foreach (var path in EnumerateTemplates(directory))
            {
                try
                {
                    var fileName = fileProvider.GetFileName(path);
                    var isConfigured = configured.Contains(fileName);
                    if (!IsDocx(fileName) || (isConfigured && !includeConfiguredTemplates))
                        continue;

                    files.Add(new TemplateFileInfo
                    {
                        FileName = fileName,
                        RelativePath = fileProvider.GetRelativePath(normalizedDirectory, ProjectPaths.NormalizePath(path)),
                        FullPath = path,
                        FileSizeBytes = fileProvider.GetFileSize(path),
                        LastModified = fileProvider.GetLastWriteTime(path),
                        IsDocx = true
                    });
                    if (!isConfigured)
                        unconfiguredCount++;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Skipping unreadable template {TemplatePath}", path);
                }
            }

            return new AvailableTemplateFilesResult
            {
                Success = true,
                AvailableTemplateFiles = files.OrderBy(file => file.FileName).ToList(),
                TotalTemplateFiles = configured.Count + unconfiguredCount,
                ConfiguredDocuments = configured.Count,
                UnconfiguredTemplateFiles = unconfiguredCount
            };
        }

        private string[] EnumerateTemplates(string directory)
        {
            try
            {
                if (fileProvider.DirectoryExists(directory))
                    return fileProvider.GetFiles(directory, "*.docx", SearchOption.AllDirectories);

                logger.Warn("Template directory does not exist: {TemplateDirectory}", directory);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Error enumerating template directory {TemplateDirectory}", directory);
            }

            return [];
        }
    }
}
