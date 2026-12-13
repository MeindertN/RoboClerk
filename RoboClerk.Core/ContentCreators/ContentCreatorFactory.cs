using Microsoft.Extensions.DependencyInjection;
using RoboClerk.Core.Configuration;
using RoboClerk.Core;
using System;
using System.Collections.Generic;

namespace RoboClerk.ContentCreators
{
    /// <summary>
    /// Factory implementation that uses dependency injection to create content creators.
    /// This eliminates the need for large if/else chains and manual instantiation.
    /// </summary>
    public class ContentCreatorFactory : IContentCreatorFactory
    {
        // Only type information is shared. Instances and trace aliases belong to the current project.
        private static readonly Dictionary<DataSource, Type> sourceTypes = new()
        {
            [DataSource.Trace] = typeof(Trace),
            [DataSource.Config] = typeof(ConfigurationValue),
            [DataSource.Post] = typeof(PostLayout),
            [DataSource.Reference] = typeof(Reference),
            [DataSource.Document] = typeof(Document),
            [DataSource.AI] = typeof(AIContentCreator)
        };
        private static readonly IReadOnlyDictionary<string, Type> namedTypes = ContentCreatorRegistration.CreatorTypes
            .Where(type => !sourceTypes.ContainsValue(type))
            .ToDictionary(type => type.Name, StringComparer.OrdinalIgnoreCase);

        private readonly IServiceProvider serviceProvider;
        private readonly ITraceabilityAnalysis traceAnalysis;

        public ContentCreatorFactory(IServiceProvider serviceProvider, ITraceabilityAnalysis traceAnalysis)
        {
            this.serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            this.traceAnalysis = traceAnalysis;
        }

        public IContentCreator CreateContentCreator(DataSource source, string? contentCreatorId = null)
        {
            if (source == DataSource.Comment)
                return new CommentContentCreator();

            if (sourceTypes.TryGetValue(source, out var sourceType))
                return (IContentCreator)serviceProvider.GetRequiredService(sourceType);

            var name = traceAnalysis.GetTraceEntityForAnyProperty(contentCreatorId)?.ID ?? contentCreatorId;
            if (!string.IsNullOrEmpty(name) && namedTypes.TryGetValue(name, out var type))
                return (IContentCreator)serviceProvider.GetRequiredService(type);

            throw new InvalidOperationException($"No content creator found for source '{source}' and content creator ID '{contentCreatorId}'");
        }
    }

    /// <summary>
    /// Simple content creator for Comment source that returns empty string.
    /// </summary>
    internal class CommentContentCreator : IContentCreator
    {
        public ContentCreatorMetadata GetMetadata()
        {
            var metadata = new ContentCreatorMetadata("Comment", "Comment", 
                "Allows adding comments to templates that will be removed during processing. Only relevant for text based formats like ASCIIDOC or HTML");
            
            metadata.Category = "Utility";

            var commentTag = new ContentCreatorTag("[Any]", "Adds a comment that will be removed");
            commentTag.Category = "Comments";
            commentTag.Description = "Content within comment tags is ignored and removed during document generation. " +
                "Useful for adding notes or temporarily disabling content.";
            commentTag.ExampleUsage = "@@@Comment:Note()A comment that will be removed@@@";
            metadata.Tags.Add(commentTag);

            return metadata;
        }

        public string GetContent(IRoboClerkTag tag, DocumentConfig doc)
        {
            return string.Empty;
        }
    }
}
