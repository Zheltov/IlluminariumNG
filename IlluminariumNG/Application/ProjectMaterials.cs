using System.Collections.Immutable;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal sealed record ProjectMaterials(
    ImmutableArray<SurfaceMaterial> Definitions,
    ImmutableDictionary<Guid, Guid> Assignments)
{
    public static readonly ProjectMaterials Empty = new([], ImmutableDictionary<Guid, Guid>.Empty);

    public Guid? AssignedTo(Guid surface) => Assignments.TryGetValue(surface, out var material) ? material : null;
}
