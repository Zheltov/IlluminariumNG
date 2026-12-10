using System.Collections.Immutable;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal sealed record ProjectMaterials(
    ImmutableArray<SurfaceMaterial> Definitions,
    ImmutableDictionary<Guid, Guid> Assignments)
{
    public static readonly ProjectMaterials Empty = new([], []);

    public Guid? AssignedTo(Guid surface) => Assignments.TryGetValue(surface, out var material) ? material : null;

    public Dictionary<Guid, RgbReflectance> ReflectanceBySurface()
    {
        var values = Definitions.ToDictionary(material => material.Id, material => material.Reflectance);
        var result = new Dictionary<Guid, RgbReflectance>();
        foreach (var (surface, material) in Assignments)
        {
            if (values.TryGetValue(material, out var reflectance) && reflectance != default)
                result.Add(surface, reflectance);
        }

        return result;
    }
}
