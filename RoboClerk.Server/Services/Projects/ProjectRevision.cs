using RoboClerk.Server.Models;
using System.Security.Cryptography;

namespace RoboClerk.Server.Services.Projects;

/// <summary>Mutable only while the owning project's lease is held.</summary>
internal sealed class ProjectRevision
{
    private readonly string generation = RandomNumberGenerator.GetHexString(32);
    private long values;
    private long data;
    public string Current => $"{generation}-{values}-{data}";
    public string DataRevision => $"{generation}-{data}";
    public DateTime? DataRefreshedAt { get; private set; }
    public bool OutOfSync { get; set; }

    public void ValuesChanged() => values++;
    public void DataChanged() => data++;

    public void DataLoaded()
    {
        // Lazy activation of the initial data belongs to the original revision.
        DataRefreshedAt = DateTime.UtcNow;
    }

    public void Require(string? expected)
    {
        if (expected != Current)
            throw new RenderConflictException("Project inputs changed. Reload the project information and retry.", Current);
    }
}
