using Microsoft.AspNetCore.Mvc;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services;
using RoboClerk.Server.Configuration;
using RoboClerk.ContentCreators;

namespace RoboClerk.Server.Controllers
{
    [ApiController]
    [Route("api/word-addin")]
    public class WordAddInController : ControllerBase
    {
        private readonly IProjectManager projectManager;
        private readonly ISharePointService sharePointService;
        private readonly ServerConfiguration serverConfiguration;
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public WordAddInController(
            IProjectManager projectManager, 
            ISharePointService sharePointService,
            ServerConfiguration serverConfiguration)
        {
            this.projectManager = projectManager;
            this.sharePointService = sharePointService;
            this.serverConfiguration = serverConfiguration;
        }

        /// <summary>
        /// Get metadata for all available content creators
        /// </summary>
        [HttpGet("content-creators/metadata")]
        public async Task<ActionResult<List<ContentCreatorMetadata>>> GetContentCreatorMetadata([FromQuery] string projectId, [FromQuery] bool refresh = false)
        {
            if (string.IsNullOrEmpty(projectId))
            {
                return BadRequest("Project ID is required.");
            }

            try
            {
                logger.Debug($"Getting metadata for all content creators. ProjectId: {projectId}, Refresh: {refresh}");
                
                var metadata = await projectManager.GetContentCreatorMetadataAsync(projectId, refresh);
                
                logger.Info($"Returning metadata for {metadata.Count} content creators");
                return Ok(metadata);
            }
            catch (ArgumentException)
            {
                logger.Warn($"Project {projectId} not found");
                return NotFound($"Project {projectId} not found or not loaded.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Error getting content creator metadata");
                return StatusCode(500, "Failed to get content creator metadata");
            }
        }

        /// <summary>
        /// Load a SharePoint project for the Word add-in session
        /// Supports two modes:
        /// 1. Document URL mode: Provide DocumentUrl, server extracts all necessary information
        /// 2. Legacy mode: Provide ProjectPath, SPDriveId, ProjectRoot, etc. directly
        /// </summary>
        [HttpPost("project/load")]
        public async Task<ActionResult<ProjectLoadResult>> LoadSharePointProject([FromBody] LoadProjectRequest request)
        {
            try
            {
                logger.Info($"Loading SharePoint project");
                
                LoadProjectRequest effectiveRequest = request;
                
                // If document URL is provided, extract project information
                if (!string.IsNullOrEmpty(request.DocumentUrl))
                {
                    logger.Info($"Extracting project information from document URL");
                    
                    var clientSecret = serverConfiguration.SharePoint.ClientSecret;
                    
                    if (string.IsNullOrEmpty(clientSecret))
                    {
                        logger.Error("SPClientSecret not provided");
                        return BadRequest(new ProjectLoadResult
                        {
                            Success = false,
                            Error = "SharePoint client secret must be provided via command line option (-o SPClientSecret=<value>) or environment variable (SP_CLIENT_SECRET)"
                        });
                    }
                    
                    var spInfo = await sharePointService.ExtractProjectInfoFromDocumentUrlAsync(
                        request.DocumentUrl, 
                        clientSecret);
                        
                    if (!spInfo.Success)
                    {
                        logger.Warn($"Failed to extract project information: {spInfo.Error}");
                        return BadRequest(new ProjectLoadResult
                        {
                            Success = false,
                            Error = spInfo.Error
                        });
                    }
                    
                    // Create effective request with extracted information
                    // ProjectPath from SharePoint service already includes sp:// prefix
                    effectiveRequest = request with
                    {
                        ProjectPath = request.ProjectPath ?? spInfo.ProjectPath,
                        SPDriveId = request.SPDriveId ?? spInfo.DriveId,
                        SPSiteUrl = request.SPSiteUrl ?? spInfo.SiteUrl
                    };
                    
                    logger.Info($"Extracted project info - Site: {effectiveRequest.SPSiteUrl}, Drive: {effectiveRequest.SPDriveId}, ProjectPath: {effectiveRequest.ProjectPath}");
                }
                else
                {
                    // Legacy mode - validate required fields
                    if (string.IsNullOrEmpty(request.ProjectPath) || 
                        string.IsNullOrEmpty(request.SPDriveId))
                    {
                        return BadRequest(new ProjectLoadResult
                        {
                            Success = false,
                            Error = "Either DocumentUrl or all of (ProjectPath, SPDriveId) must be provided"
                        });
                    }
                    
                    logger.Info($"Loading project using legacy mode: {request.ProjectPath}");
                }
                
                var result = await projectManager.LoadProjectAsync(effectiveRequest);
                if (!result.Success)
                {
                    logger.Warn($"Failed to load project: {result.Error}");
                    return BadRequest(result);
                }
                
                if (!serverConfiguration.API.EnableDocumentRender)
                    result = result with { Capabilities = result.Capabilities.Where(c => c is not ("documentRenderV1" or "tagIssuesV1")).ToArray() };

                // Automatically validate the project for Word add-in use
                var isValid = projectManager.ValidateProjectForWordAddInAsync(result.ProjectId!, effectiveRequest);
                if (!isValid)
                {
                    // The session is already gone. Another load may now own the same ID.
                    return BadRequest(new ProjectLoadResult 
                    { 
                        Success = false, 
                        Error = "Project is not properly configured for Word add-in use with SharePoint" 
                    });
                }

                logger.Info($"Successfully loaded and validated SharePoint project: {result.ProjectId}");
                return Ok(result);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Error loading SharePoint project");
                return StatusCode(500, "Failed to load SharePoint project");
            }
        }

        /// <summary>
        /// Refresh a project to discover all available templates and RoboClerk content controls
        /// Can take a long time when all content controls are processed
        /// </summary>
        [HttpPost("project/{projectId}/refresh")]
        public async Task<ActionResult<RefreshResult>> RefreshProject(string projectId, [FromQuery] bool processTags = false)
        {
            try
            {
                logger.Info($"Refreshing project {projectId} with processTags={processTags}");
                
                var result = await projectManager.RefreshProjectDocumentsAsync(projectId, processTags);
                if (!result.Success)
                {
                    logger.Warn($"Failed to refresh project: {result.Error}");
                    return BadRequest(result);
                }

                logger.Info($"Project refresh complete for {projectId}");
                return Ok(result);
            }
            catch (ArgumentException)
            {
                logger.Warn($"Project {projectId} not found or not loaded");
                return NotFound("SharePoint project not loaded. Please load the project first.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Error refreshing project {projectId}");
                return StatusCode(500, "Failed to refresh project");
            }
        }

        /// <summary>
        /// Refresh a specific document in the project and clear its virtual content controls
        /// </summary>
        [HttpPost("project/{projectId}/document/{documentId}/refresh")]
        public async Task<ActionResult<RefreshResult>> RefreshDocument(string projectId, string documentId)
        {
            try
            {
                logger.Info($"Refreshing document {documentId} in project {projectId}");
                
                var result = await projectManager.RefreshDocumentAsync(projectId, documentId);
                if (!result.Success)
                {
                    logger.Warn($"Failed to refresh document: {result.Error}");
                    return BadRequest(result);
                }

                logger.Info($"Document {documentId} refreshed successfully");
                return Ok(result);
            }
            catch (ArgumentException)
            {
                logger.Warn($"Project {projectId} not found or not loaded");
                return NotFound("SharePoint project not loaded. Please load the project first.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Error refreshing document {documentId} in project {projectId}");
                return StatusCode(500, "Failed to refresh document");
            }
        }

        /// <summary>
        /// Render an ordered live Word snapshot or check saved project evidence.
        /// </summary>
        [HttpPost("project/{projectId}/document/render")]
        [RequestSizeLimit(8 * 1024 * 1024)]
        public async Task<ActionResult<DocumentRenderResult>> RenderDocument(
            string projectId, [FromBody] DocumentRenderRequest request, CancellationToken cancellationToken)
        {
            if (!serverConfiguration.API.EnableDocumentRender)
                return NotFound(new { error = "Document rendering is disabled on this server." });

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Min(240, serverConfiguration.API.RequestTimeoutSeconds)));
            try
            {
                return Ok(await projectManager.RenderDocumentAsync(projectId, request, timeout.Token));
            }
            catch (RenderConflictException ex)
            {
                return Conflict(new { error = ex.Message, ex.ProjectRevision });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (BadHttpRequestException ex)
            {
                return StatusCode(ex.StatusCode, new { error = ex.Message });
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return StatusCode(504, new { error = "The document calculation timed out." });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.Error(ex, "Document calculation failed for {ProjectId}", projectId);
                return StatusCode(500, new { error = "Could not calculate the document. Check project inputs." });
            }
        }

        [HttpPost("project/{projectId}/content")]
        public async Task<ActionResult<TagContentResult>> GenerateContentForContentControl(
            string projectId, 
            [FromBody] RoboClerkContentControlTagRequest request)
        {
            try
            {
                logger.Info($"Generating content for content control {request.ContentControlId} with tag {request.RoboClerkTag} in document {request.DocumentId}");

                var result = await projectManager.GetTagContentWithContentControlAsync(projectId, request);
                if (!result.Success)
                {
                    logger.Warn($"Failed to generate content: {result.Error}");
                    return BadRequest(result);
                }

                var contentLength = result.Content?.Length ?? 0;
                logger.Info($"Successfully generated {contentLength} characters of OpenXML content");
                return Ok(result);
            }
            catch (ArgumentException)
            {
                logger.Warn($"Project {projectId} not found or not loaded");
                return NotFound("SharePoint project not loaded. Please load the project first.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Error generating content for content control {request.ContentControlId}");
                return StatusCode(500, "Failed to generate content");
            }
        }

        /// <summary>
        /// Refresh data sources (e.g., when Redmine data has been updated)
        /// </summary>
        [HttpPost("project/{projectId}/refreshds")]
        public async Task<ActionResult<RefreshResult>> RefreshDataSources(string projectId)
        {
            try
            {
                logger.Info($"Refreshing data sources for project {projectId}");
                
                var result = await projectManager.RefreshProjectDataSourcesAsync(projectId);
                if (!result.Success)
                {
                    logger.Warn($"Failed to refresh data sources: {result.Error}");
                    return BadRequest(result);
                }

                logger.Info("Data sources refreshed successfully");
                return Ok(result);
            }
            catch (ArgumentException)
            {
                logger.Warn($"Project {projectId} not found or not loaded");
                return NotFound("SharePoint project not loaded. Please load the project first.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Error refreshing data sources for project {projectId}");
                return StatusCode(500, "Failed to refresh data sources");
            }
        }

        /// <summary>
        /// Get virtual tag statistics for debugging purposes
        /// </summary>
        [HttpGet("project/{projectId}/virtual-tags/stats")]
        public async Task<ActionResult<Dictionary<string, int>>> GetVirtualTagStatistics(string projectId)
        {
            try
            {
                logger.Debug($"Getting virtual tag statistics for project {projectId}");
                
                var stats = await projectManager.GetVirtualTagStatisticsAsync(projectId);
                return Ok(stats);
            }
            catch (ArgumentException)
            {
                logger.Warn($"Project {projectId} not found or not loaded");
                return NotFound("SharePoint project not loaded. Please load the project first.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Error getting virtual tag statistics for {projectId}");
                return StatusCode(500, "Failed to get virtual tag statistics");
            }
        }

        /// <summary>
        /// Update project configuration through the Word add-in
        /// </summary>
        [HttpPut("project/{projectId}/configuration")]
        public async Task<ActionResult<ConfigurationUpdateResult>> UpdateProjectConfiguration(
            string projectId, 
            [FromBody] ConfigurationContentRequest request)
        {
            try
            {
                logger.Info($"Updating configuration for project {projectId}");

                // Validate updates first
                var validation = await projectManager.ValidateConfigurationUpdatesAsync(projectId, request.Content);
                if (!validation.IsValid)
                {
                    logger.Warn($"Configuration validation failed: {string.Join(", ", validation.Errors)}");
                    return BadRequest(new { Errors = validation.Errors, Warnings = validation.Warnings });
                }

                var result = await projectManager.UpdateProjectConfigurationAsync(projectId, request.Content);
                if (!result.Success)
                {
                    logger.Warn($"Failed to update configuration: {result.Error}");
                    return BadRequest(result);
                }

                logger.Info($"Successfully updated configuration. Reload required: {result.RequiresProjectReload}");
                return Ok(result);
            }
            catch (ArgumentException)
            {
                logger.Warn($"Project {projectId} not found or not loaded");
                return NotFound("SharePoint project not loaded. Please load the project first.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Error updating configuration for project {projectId}");
                return StatusCode(500, "Failed to update configuration");
            }
        }

        /// <summary>
        /// Get raw project configuration content as TOML
        /// </summary>
        [HttpGet("project/{projectId}/configuration/raw")]
        public async Task<ActionResult<string>> GetProjectConfigurationContent(string projectId)
        {
            try
            {
                logger.Debug($"Getting raw configuration content for project {projectId}");
                
                var content = await projectManager.GetProjectConfigurationContentAsync(projectId);
                return Ok(content);
            }
            catch (ArgumentException)
            {
                logger.Warn($"Project {projectId} not found or not loaded");
                return NotFound("SharePoint project not loaded. Please load the project first.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Error getting configuration content for project {projectId}");
                return StatusCode(500, "Failed to get configuration content");
            }
        }

        /// <summary>
        /// Get configuration values for a project
        /// </summary>
        [HttpGet("project/{projectId}/configuration/values")]
        public async Task<ActionResult<Dictionary<string, string>>> GetConfigurationValues(string projectId)
        {
            try
            {
                logger.Debug($"Getting configuration values for project {projectId}");
                
                var values = await projectManager.GetConfigurationValuesAsync(projectId);
                return Ok(values);
            }
            catch (ArgumentException)
            {
                logger.Warn($"Project {projectId} not found or not loaded");
                return NotFound("SharePoint project not loaded. Please load the project first.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Error getting configuration values for project {projectId}");
                return StatusCode(500, "Failed to get configuration values");
            }
        }

        /// <summary>
        /// Update configuration values for a project
        /// </summary>
        [HttpPut("project/{projectId}/configuration/values")]
        public async Task<ActionResult<ConfigurationUpdateResult>> UpdateConfigurationValues(
            string projectId, 
            [FromBody] Dictionary<string, string> values)
        {
            try
            {
                logger.Info($"Updating configuration values for project {projectId}");

                var result = await projectManager.UpdateConfigurationValuesAsync(projectId, values);
                if (!result.Success)
                {
                    logger.Warn($"Failed to update configuration values: {result.Error}");
                    return BadRequest(result);
                }

                logger.Info($"Successfully updated configuration values. Reload required: {result.RequiresProjectReload}");
                return Ok(result);
            }
            catch (ArgumentException)
            {
                logger.Warn($"Project {projectId} not found or not loaded");
                return NotFound("SharePoint project not loaded. Please load the project first.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Error updating configuration values for project {projectId}");
                return StatusCode(500, "Failed to update configuration values");
            }
        }

        /// <summary>
        /// Validate configuration changes without applying them
        /// </summary>
        [HttpPost("project/{projectId}/configuration/validate")]
        public async Task<ActionResult<ConfigurationValidationResult>> ValidateConfigurationUpdates(
            string projectId, 
            [FromBody] ConfigurationContentRequest request)
        {
            try
            {
                logger.Debug($"Validating configuration changes for project {projectId}");
                
                var result = await projectManager.ValidateConfigurationUpdatesAsync(projectId, request.Content);
                return Ok(result);
            }
            catch (ArgumentException)
            {
                logger.Warn($"Project {projectId} not found or not loaded");
                return NotFound("SharePoint project not loaded. Please load the project first.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Error validating configuration for project {projectId}");
                return StatusCode(500, "Failed to validate configuration");
            }
        }

        /// <summary>
        /// Get available template filenames for use with TemplateSection content creator
        /// </summary>
        [HttpGet("project/{projectId}/template-filenames")]
        public async Task<ActionResult<AvailableTemplateFilesResult>> GetAvailableTemplateFileNames(
            string projectId, 
            [FromQuery] bool includeConfigured = false)
        {
            try
            {
                logger.Debug($"Getting available template files for project {projectId}, includeConfigured: {includeConfigured}");
                
                var result = await projectManager.GetAvailableTemplateFilesAsync(projectId, includeConfigured);
                if (!result.Success)
                {
                    logger.Warn($"Failed to get template files: {result.Error}");
                    return BadRequest(result);
                }

                logger.Info($"Found {result.AvailableTemplateFiles.Count} available template files for project {projectId}");
                return Ok(result);
            }
            catch (ArgumentException)
            {
                logger.Warn($"Project {projectId} not found or not loaded");
                return NotFound("SharePoint project not loaded. Please load the project first.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Error getting available template files for project {projectId}");
                return StatusCode(500, "Failed to get available template files");
            }
        }

        /// <summary>
        /// Get a specific template file (binary)
        /// </summary>
        [HttpGet("project/{projectId}/template-file")]
        public async Task<IActionResult> GetTemplateFile(string projectId, [FromQuery] string fileName,
            [FromQuery] string? projectRevision = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(projectId))
                return BadRequest("Project ID is required");

            if (string.IsNullOrEmpty(fileName))
                return BadRequest("Filename is required");

            try
            {
                logger.Debug($"Getting template file content: {fileName} for project {projectId}");
                
                var content = projectRevision == null
                    ? await projectManager.GetTemplateFileContentAsync(projectId, fileName)
                    : await projectManager.GetTemplateFileContentAsync(projectId, fileName, projectRevision, cancellationToken);
                
                return File(content, "application/vnd.openxmlformats-officedocument.wordprocessingml.document", fileName);
            }
            catch (RenderConflictException ex)
            {
                return Conflict(new { error = ex.Message, ex.ProjectRevision });
            }
            catch (ArgumentException ex)
            {
                logger.Warn($"Invalid request for template file: {ex.Message}");
                return BadRequest(ex.Message);
            }
            catch (FileNotFoundException)
            {
                logger.Warn($"Template file not found: {fileName}");
                return NotFound($"Template file not found: {fileName}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.Error(ex, $"Error getting template file content for project {projectId}");
                return StatusCode(500, "Failed to get template file content");
            }
        }

        /// <summary>
        /// End Word add-in session and cleanup resources
        /// </summary>
        [HttpDelete("project/{projectId}")]
        public async Task<ActionResult> EndSession(string projectId)
        {
            try
            {
                logger.Info($"Ending Word add-in session for project {projectId}");
                
                await projectManager.UnloadProjectAsync(projectId);
                
                logger.Info("Word add-in session ended successfully");
                return NoContent();
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Error ending session for project {projectId}");
                return StatusCode(500, "Failed to end session");
            }
        }

        /// <summary>
        /// Health check endpoint for Word add-in connectivity
        /// </summary>
        [HttpGet("health")]
        public ActionResult<object> HealthCheck()
        {
            return Ok(new 
            { 
                status = "healthy", 
                service = "RoboClerk Server API",
                timestamp = DateTime.UtcNow,
                version = GetType().Assembly.GetName().Version?.ToString()
            });
        }
    }
}
