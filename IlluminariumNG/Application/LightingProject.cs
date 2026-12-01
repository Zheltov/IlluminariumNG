using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal sealed record LightingProject(Room Room, Luminaire[] Lights)
{
    public IReadOnlyList<CalculationSurface> Surfaces { get; init; } = [];
    public IReadOnlyList<InteriorElement> Elements { get; init; } = Array.Empty<InteriorElement>();
    public ProjectMaterials Materials { get; init; } = ProjectMaterials.Empty;
}
