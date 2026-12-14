namespace RoboClerk.Core.Calculations;

/// <summary>
/// Keep mutable items local to a single script bridge. A linked lookup and the selected
/// item still refer to the same instance. Only the host can refresh data or load files.
/// </summary>
internal sealed class ScriptDataSources(IDataSources inner, CalculationTraceAnalysis analysis) : IDataSources
{
    private readonly Dictionary<LinkedItem, LinkedItem> copies = new(ReferenceEqualityComparer.Instance);

    internal T Copy<T>(T original) where T : LinkedItem
    {
        analysis.Cancellation.ThrowIfCancellationRequested();
        // Some of the legacy typed getters can return null for missing items.
        if (original == null)
            return original!;
        if (!copies.TryGetValue(original, out var copy))
        {
            copy = original.CopyForCalculation();
            copies[original] = copy;
            copies[copy] = copy;
        }
        return (T)copy;
    }

    public void RefreshDataSources() => throw new InvalidOperationException("Cannot refresh data from a calculation template.");
    public string GetTemplateFile(string fileName) => throw new InvalidOperationException("Unversioned template reads are unsupported during calculation.");
    public Stream GetFileStreamFromTemplateDir(string fileName) => throw new InvalidOperationException("Unversioned file reads are unsupported during calculation.");
    public string ToJSON() => inner.ToJSON();
    public string GetConfigValue(string key) => inner.GetConfigValue(key);
    public Item? GetItem(string id) => analysis.FindItem(id) is { } item ? Copy(item) : null;
    public List<ExternalDependency> GetAllExternalDependencies() => inner.GetAllExternalDependencies()
        .Select(item => new ExternalDependency(item.Name, item.Version, item.Conflict)).ToList();

    public List<LinkedItem> GetItems(TraceEntity te) => inner.GetItems(te).Select(Copy).ToList();
    public List<AnomalyItem> GetAllAnomalies() => inner.GetAllAnomalies().Select(Copy).ToList();
    public List<EliminatedAnomalyItem> GetAllEliminatedAnomalies() => inner.GetAllEliminatedAnomalies().Select(Copy).ToList();
    public List<RequirementItem> GetAllSoftwareRequirements() => inner.GetAllSoftwareRequirements().Select(Copy).ToList();
    public List<EliminatedRequirementItem> GetAllEliminatedSoftwareRequirements() => inner.GetAllEliminatedSoftwareRequirements().Select(Copy).ToList();
    public List<UnitTestItem> GetAllUnitTests() => inner.GetAllUnitTests().Select(Copy).ToList();
    public List<EliminatedUnitTestItem> GetAllEliminatedUnitTests() => inner.GetAllEliminatedUnitTests().Select(Copy).ToList();
    public List<SoftwareSystemTestItem> GetAllSoftwareSystemTests() => inner.GetAllSoftwareSystemTests().Select(Copy).ToList();
    public List<EliminatedSoftwareSystemTestItem> GetAllEliminatedSoftwareSystemTests() => inner.GetAllEliminatedSoftwareSystemTests().Select(Copy).ToList();
    public List<RequirementItem> GetAllSystemRequirements() => inner.GetAllSystemRequirements().Select(Copy).ToList();
    public List<EliminatedRequirementItem> GetAllEliminatedSystemRequirements() => inner.GetAllEliminatedSystemRequirements().Select(Copy).ToList();
    public List<TestResult> GetAllTestResults() => inner.GetAllTestResults().Select(Copy).ToList();
    public List<EliminatedTestResult> GetAllEliminatedTestResults() => inner.GetAllEliminatedTestResults().Select(Copy).ToList();
    public List<RequirementItem> GetAllDocumentationRequirements() => inner.GetAllDocumentationRequirements().Select(Copy).ToList();
    public List<EliminatedRequirementItem> GetAllEliminatedDocumentationRequirements() => inner.GetAllEliminatedDocumentationRequirements().Select(Copy).ToList();
    public List<RiskItem> GetAllRisks() => inner.GetAllRisks().Select(Copy).ToList();
    public List<EliminatedRiskItem> GetAllEliminatedRisks() => inner.GetAllEliminatedRisks().Select(Copy).ToList();
    public List<SOUPItem> GetAllSOUP() => inner.GetAllSOUP().Select(Copy).ToList();
    public List<EliminatedSOUPItem> GetAllEliminatedSOUP() => inner.GetAllEliminatedSOUP().Select(Copy).ToList();
    public List<DocContentItem> GetAllDocContents() => inner.GetAllDocContents().Select(Copy).ToList();
    public List<EliminatedDocContentItem> GetAllEliminatedDocContents() => inner.GetAllEliminatedDocContents().Select(Copy).ToList();
    public AnomalyItem GetAnomaly(string id) => Copy(inner.GetAnomaly(id));
    public RequirementItem GetSoftwareRequirement(string id) => Copy(inner.GetSoftwareRequirement(id));
    public EliminatedRequirementItem GetEliminatedSoftwareRequirement(string id) => Copy(inner.GetEliminatedSoftwareRequirement(id));
    public SoftwareSystemTestItem GetSoftwareSystemTest(string id) => Copy(inner.GetSoftwareSystemTest(id));
    public UnitTestItem GetUnitTest(string id) => Copy(inner.GetUnitTest(id));
    public EliminatedUnitTestItem GetEliminatedUnitTest(string id) => Copy(inner.GetEliminatedUnitTest(id));
    public RequirementItem GetSystemRequirement(string id) => Copy(inner.GetSystemRequirement(id));
    public EliminatedRequirementItem GetEliminatedSystemRequirement(string id) => Copy(inner.GetEliminatedSystemRequirement(id));
    public RequirementItem GetDocumentationRequirement(string id) => Copy(inner.GetDocumentationRequirement(id));
    public EliminatedRequirementItem GetEliminatedDocumentationRequirement(string id) => Copy(inner.GetEliminatedDocumentationRequirement(id));
    public DocContentItem GetDocContent(string id) => Copy(inner.GetDocContent(id));
    public EliminatedDocContentItem GetEliminatedDocContent(string id) => Copy(inner.GetEliminatedDocContent(id));
    public RiskItem GetRisk(string id) => Copy(inner.GetRisk(id));
    public EliminatedRiskItem GetEliminatedRisk(string id) => Copy(inner.GetEliminatedRisk(id));
    public SOUPItem GetSOUP(string id) => Copy(inner.GetSOUP(id));
    public EliminatedSOUPItem GetEliminatedSOUP(string id) => Copy(inner.GetEliminatedSOUP(id));
}
