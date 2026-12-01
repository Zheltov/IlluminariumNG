namespace IlluminariumNG.Domain;

internal readonly record struct DiffuseReflectance
{
    public DiffuseReflectance(double value)
    {
        if (!IsValid(value))
            throw new ArgumentOutOfRangeException(nameof(value), "Коэффициент отражения должен быть числом от 0 до 1.");
        Value = value;
    }

    public double Value { get; }

    public static bool IsValid(double value) => value is >= 0 and <= 1;
}

internal readonly record struct RoomReflectance(DiffuseReflectance Floor, DiffuseReflectance Ceiling, DiffuseReflectance Walls);
