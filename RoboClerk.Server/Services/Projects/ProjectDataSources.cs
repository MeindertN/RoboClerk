using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services.Projects;

/// <summary>
/// Project operations hold the exclusive lease. Build the replacement (including cross-plugin
/// links or a checkpoint) before changing the view seen by creators and template bridges.
/// </summary>
internal sealed class ProjectDataSources : DataSourcesBase, IDisposable
{
    private readonly Func<IDataSources> create;
    private readonly ProjectRevision revision;
    private readonly CalculationFiles inputs;
    private IDataSources current;

    public ProjectDataSources(IConfiguration configuration, IFileProviderPlugin files,
        IDataSourcesFactory factory, ProjectRevision revision, CalculationFiles inputs) : base(configuration, files)
    {
        this.revision = revision;
        this.inputs = inputs;
        create = () => factory.CreateDataSources(configuration);
        current = create();
        revision.DataLoaded();
    }

    public override void RefreshDataSources()
    {
        var candidate = create();
        var previous = current;
        current = candidate;
        revision.DataLoaded();
        ProjectContext.DisposeResource(previous);
    }

    public void Dispose() => ProjectContext.DisposeResource(current);

    public override Stream GetFileStreamFromTemplateDir(string fileName) =>
        inputs.Open(fileName) ?? base.GetFileStreamFromTemplateDir(fileName);

    public override List<SOUPItem> GetAllSOUP() => current.GetAllSOUP();
    public override List<EliminatedSOUPItem> GetAllEliminatedSOUP() => current.GetAllEliminatedSOUP();
    public override List<RiskItem> GetAllRisks() => current.GetAllRisks();
    public override List<EliminatedRiskItem> GetAllEliminatedRisks() => current.GetAllEliminatedRisks();
    public override List<ExternalDependency> GetAllExternalDependencies() => current.GetAllExternalDependencies();
    public override List<TestResult> GetAllTestResults() => current.GetAllTestResults();
    public override List<EliminatedTestResult> GetAllEliminatedTestResults() => current.GetAllEliminatedTestResults();
    public override List<UnitTestItem> GetAllUnitTests() => current.GetAllUnitTests();
    public override List<EliminatedUnitTestItem> GetAllEliminatedUnitTests() => current.GetAllEliminatedUnitTests();
    public override List<RequirementItem> GetAllSoftwareRequirements() => current.GetAllSoftwareRequirements();
    public override List<EliminatedRequirementItem> GetAllEliminatedSoftwareRequirements() => current.GetAllEliminatedSoftwareRequirements();
    public override List<RequirementItem> GetAllSystemRequirements() => current.GetAllSystemRequirements();
    public override List<EliminatedRequirementItem> GetAllEliminatedSystemRequirements() => current.GetAllEliminatedSystemRequirements();
    public override List<RequirementItem> GetAllDocumentationRequirements() => current.GetAllDocumentationRequirements();
    public override List<EliminatedRequirementItem> GetAllEliminatedDocumentationRequirements() => current.GetAllEliminatedDocumentationRequirements();
    public override List<DocContentItem> GetAllDocContents() => current.GetAllDocContents();
    public override List<EliminatedDocContentItem> GetAllEliminatedDocContents() => current.GetAllEliminatedDocContents();
    public override List<SoftwareSystemTestItem> GetAllSoftwareSystemTests() => current.GetAllSoftwareSystemTests();
    public override List<EliminatedSoftwareSystemTestItem> GetAllEliminatedSoftwareSystemTests() => current.GetAllEliminatedSoftwareSystemTests();
    public override List<AnomalyItem> GetAllAnomalies() => current.GetAllAnomalies();
    public override List<EliminatedAnomalyItem> GetAllEliminatedAnomalies() => current.GetAllEliminatedAnomalies();
}
