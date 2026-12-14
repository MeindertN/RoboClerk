using RoboClerk.ContentCreators;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services.Documents;

/// <summary>Build a project-specific picker without changing the registry's static metadata.</summary>
internal static class WordTagMetadata
{
    public static List<ContentCreatorMetadata> ForProject(IConfiguration configuration, IFileProviderPlugin files)
    {
        return ContentCreatorMetadataRegistry.GetAllMetadata(configuration, files).Select(group =>
            new ContentCreatorMetadata(group.Source, group.Name, group.Description)
            {
                Category = group.Category,
                Tags = group.Tags.SelectMany(tag => Expand(group.Source, tag, configuration)).ToList()
            }).ToList();
    }

    private static IEnumerable<ContentCreatorTag> Expand(string source, ContentCreatorTag tag, IConfiguration config)
    {
        if (source == "Trace")
        {
            foreach (var entity in config.TruthEntities)
                yield return new ContentCreatorTag(entity.Name, tag.Description, tag.ContentCreatorName)
                {
                    WireSource = "Trace", WireName = entity.ID, Aliases = [entity.Abbreviation, entity.Name],
                    Category = tag.Category, Parameters = tag.Parameters,
                    ExampleUsage = $"@@Trace:{entity.ID}(ID=21)@@"
                };
            yield break;
        }

        var name = source is "Document" or "AI" || string.IsNullOrEmpty(tag.ContentCreatorName)
            ? tag.TagID : tag.ContentCreatorName;
        var entityType = source == "SLMS" ? config.TruthEntities.FirstOrDefault(e => e.ID == name) : null;
        yield return new ContentCreatorTag(tag.TagID, tag.Description, tag.ContentCreatorName)
        {
            Category = tag.Category, Parameters = tag.Parameters, ExampleUsage = tag.ExampleUsage,
            WireSource = tag.WireSource ?? source, WireName = tag.WireName ?? name,
            Aliases = entityType == null ? tag.Aliases : [..tag.Aliases, entityType.Abbreviation, entityType.Name]
        };
    }
}
