namespace IlluminariumNG.Domain;

internal readonly record struct LuminairePlacement(double? Height, double Azimuth, double Tilt, double Roll)
{
    public double HeightIn(Room room) => Height ?? room.Height;

    public string? Validate(double ceiling)
    {
        if (Height is { } height && (!double.IsFinite(height) || height <= 0 || height > ceiling))
            return "Высота светильника должна быть больше нуля и не выше потолка.";
        if (!double.IsFinite(Azimuth) || !double.IsFinite(Roll) || !double.IsFinite(Tilt) || Tilt is < 0 or > 180)
            return "Введите конечные углы. Наклон должен быть от 0° до 180°.";
        return null;
    }

    public LuminairePlacement Normalize() => this with { Azimuth = Wrap(Azimuth), Roll = Wrap(Roll) };

    private static double Wrap(double angle)
    {
        var remainder = angle % 360;
        if (remainder < 0)
            remainder += 360;
        return remainder == 360 ? 0 : remainder;
    }
}

// Columns of the local-to-room rotation, expressed in room coordinates.
internal readonly struct LuminaireRotation
{
    public (double X, double Y, double Z) Across { get; }
    private (double X, double Y, double Z) Side { get; }
    public (double X, double Y, double Z) Axis { get; }

    public LuminaireRotation(LuminairePlacement placement)
    {
        const double radians = Math.PI / 180;
        var (sinAzimuth, cosAzimuth) = Math.SinCos(placement.Azimuth * radians);
        var (sinTilt, cosTilt) = Math.SinCos(placement.Tilt * radians);
        var (sinRoll, cosRoll) = Math.SinCos(placement.Roll * radians);
        var tiltedAxisX = cosAzimuth * cosTilt;
        var tiltedAxisY = sinAzimuth * cosTilt;
        var tiltedAxisZ = sinTilt;
        var (rotatedYAxisX, rotatedYAxisY) = (-sinAzimuth, cosAzimuth);

        Across = (cosRoll * tiltedAxisX - sinRoll * rotatedYAxisX,
            cosRoll * tiltedAxisY - sinRoll * rotatedYAxisY, cosRoll * tiltedAxisZ);
        Side = (sinRoll * tiltedAxisX + cosRoll * rotatedYAxisX,
            sinRoll * tiltedAxisY + cosRoll * rotatedYAxisY, sinRoll * tiltedAxisZ);
        Axis = (cosAzimuth * sinTilt, sinAzimuth * sinTilt, -cosTilt);
    }

    public (double Gamma, double Azimuth) LocalAngles(double x, double y, double z, double distance)
    {
        var down = Math.Clamp((x * Axis.X + y * Axis.Y + z * Axis.Z) / distance, -1, 1);
        var localX = x * Across.X + y * Across.Y + z * Across.Z;
        var localY = x * Side.X + y * Side.Y + z * Side.Z;
        const double degrees = 180 / Math.PI;
        var azimuth = (Math.Atan2(localY, localX) * degrees + 360) % 360;
        return (Math.Acos(down) * degrees, azimuth);
    }

    public ScenePoint WorldDirection(ScenePoint direction) => new(
        Across.X * direction.X + Side.X * direction.Y + Axis.X * direction.Z,
        Across.Y * direction.X + Side.Y * direction.Y + Axis.Y * direction.Z,
        Across.Z * direction.X + Side.Z * direction.Y + Axis.Z * direction.Z);
}
