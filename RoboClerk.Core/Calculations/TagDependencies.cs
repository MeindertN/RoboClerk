using RoboClerk.Core.Configuration;

namespace RoboClerk.Core.Calculations;

/// <summary>Classifies an operation without activating creators, template scripts or data plugins.</summary>
public sealed record TagDependencies
{
    public bool IsMatrix { get; private init; }
    public bool IsCount { get; private init; }
    public bool IsReset { get; private init; }
    public bool IsList { get; private init; }
    public bool External { get; private init; }
    public bool IsTemplateSection { get; private init; }
    public bool Unknown { get; private init; }
    public string? FileName { get; private init; }
    public string? EntityId { get; private init; }
    public bool RequiresProject => IsMatrix || Unknown;
    public bool RequiresSnapshot => RequiresProject || IsCount;
    public IReadOnlyList<string> RequiredDocumentIds { get; private init; } = [];
    public bool UsesTemplate { get; private init; }
    public bool MayProduceEvidence { get; private init; }
    public bool UsesClock { get; private init; }

    public static TagDependencies Describe(IRoboClerkTag tag, IConfiguration configuration)
    {
        string Resolve(string alias) => configuration.TruthEntities?.FirstOrDefault(entity =>
            entity.ID == alias || entity.Name == alias || entity.Abbreviation == alias)?.ID ?? alias;

        bool Enabled(string key) => string.Equals(tag.GetParameterOrDefault(key), "true", StringComparison.OrdinalIgnoreCase);
        string name = tag.ContentCreatorID;
        switch (tag.Source)
        {
            case DataSource.Comment:
            case DataSource.Post:
                return new();
            case DataSource.Config:
            case DataSource.Reference:
            case DataSource.Trace:
                // Even literal project values may contain nested tags.
                return new() { MayProduceEvidence = true };
            case DataSource.Document:
                if (name.Equals("CountEntities", StringComparison.OrdinalIgnoreCase))
                    return new() { IsCount = true, IsReset = Enabled("restart"), EntityId = Resolve(tag.GetParameterOrDefault("entity")) };
                if (name.Equals("GenDateTime", StringComparison.OrdinalIgnoreCase))
                    return new() { UsesClock = true };
                return new() { MayProduceEvidence = true };
            case DataSource.AI:
                return new() { External = true };
        }

        string creator = Resolve(name);
        string? matrixSource = creator.ToUpperInvariant() switch
        {
            "TRACEMATRIX" => Resolve(tag.GetParameterOrDefault("source")),
            "SYSTEMLEVELTRACEABILITYMATRIX" => "SystemRequirement",
            "SOFTWARELEVELTRACEABILITYMATRIX" => "SoftwareRequirement",
            "RISKTRACEABILITYMATRIX" => "Risk",
            _ => null
        };
        if (matrixSource != null)
        {
            var rules = configuration.TraceConfig?.FirstOrDefault(rule => rule.ID == matrixSource);
            return new()
            {
                IsMatrix = true,
                EntityId = matrixSource,
                RequiredDocumentIds = (configuration.Documents ?? [])
                    .Where(doc => rules == null || rules.Traces.ContainsKey(doc.RoboClerkID))
                    .Select(doc => doc.RoboClerkID).ToArray()
            };
        }

        switch (creator.ToUpperInvariant())
        {
            case "KROKIDIAGRAM":
                return new() { External = true };
            case "TEMPLATESECTION":
                return new() { IsTemplateSection = true, FileName = tag.GetParameterOrDefault("filename") };
            case "EXCELTABLE":
                return new() { MayProduceEvidence = true, FileName = tag.GetParameterOrDefault("filename") };
            case "SYSTEMREQUIREMENT":
            case "SOFTWAREREQUIREMENT":
            case "DOCUMENTATIONREQUIREMENT":
            case "DOCCONTENT":
            case "RISK":
            case "ANOMALY":
            case "SOUP":
            case "ELIMINATED":
            case "SOFTWARESYSTEMTEST":
            case "UNITTEST":
                bool usesTemplate = creator switch
                {
                    "SoftwareSystemTest" or "UnitTest" => !Enabled("CheckResults"),
                    "SOUP" => Enabled("Brief") || !Enabled("CheckSOUP"),
                    _ => true
                };
                return new() { EntityId = creator, IsList = true, UsesTemplate = usesTemplate, MayProduceEvidence = true };
            default:
                return new()
                {
                    Unknown = true,
                    MayProduceEvidence = true,
                    RequiredDocumentIds = (configuration.Documents ?? []).Select(doc => doc.RoboClerkID).ToArray()
                };
        }
    }
}
