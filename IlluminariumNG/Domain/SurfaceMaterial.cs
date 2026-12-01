namespace IlluminariumNG.Domain;

internal readonly record struct RgbReflectance(double R, double G, double B)
{
    public bool IsValid => IsChannelValid(R) && IsChannelValid(G) && IsChannelValid(B);

    private static bool IsChannelValid(double value) => value is >= 0 and <= 1;
}

internal sealed record SurfaceMaterial(Guid Id, string Name, RgbReflectance Reflectance)
{
    public string? Validate()
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name))
            return "Укажите имя материала.";
        return Reflectance.IsValid ? null : "Коэффициенты R, G и B должны быть числами от 0 до 1.";
    }
}

internal static class PhysicalSurfaces
{
    public static readonly Guid Floor = new("00000000-0000-0000-0000-000000000001");
    public static readonly Guid Ceiling = new("00000000-0000-0000-0000-000000000002");

    public static IEnumerable<Guid> Ids(Room room, IEnumerable<InteriorElement> elements) =>
        new[] { Floor, Ceiling }.Concat(room.WallIds).Concat(elements.OfType<MaterialElement>().Select(element => element.SurfaceId));
}
