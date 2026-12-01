using System.Globalization;
using System.Text.RegularExpressions;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Files;

internal static class IesPhotometryReader
{
    public static (string Name, string Manufacturer, Photometry Distribution) ParseModel(string content, string fileName)
    {
        var distribution = Parse(content);
        var tilt = FindTilt(content);
        var header = content[..tilt.Index];
        var name = ReadLabel(header, "LUMCAT") ?? ReadLabel(header, "LUMINAIRE") ??
            Path.GetFileNameWithoutExtension(fileName);
        return (name, ReadLabel(header, "MANUFAC") ?? string.Empty, distribution);
    }

    private static string? ReadLabel(string header, string label)
    {
        foreach (Match match in Regex.Matches(header, $@"^[ \t]*\[{label}\]([^\r\n]*)",
                     RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            var value = match.Groups[1].Value.Trim();
            if (value.Length > 0)
                return value;
        }

        return null;
    }

    private static Match FindTilt(string content) =>
        Regex.Match(content, @"^\s*TILT\s*=\s*([^\r\n]+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);

    public static Photometry Parse(string content)
    {
        var tilt = FindTilt(content);
        if (!tilt.Success || !tilt.Groups[1].Value.Trim().Equals("NONE", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Поддерживается IES с TILT=NONE.");

        var tokens = content[(tilt.Index + tilt.Length)..].Split(
            [' ', '\t', '\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries);
        var index = 0;
        double ReadNumber()
        {
            if (index == tokens.Length ||
                !double.TryParse(tokens[index++], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
                !double.IsFinite(value))
            {
                throw new FormatException("Некорректные числовые данные IES.");
            }

            return value;
        }

        double[] ReadValues(int count)
        {
            var values = new double[count];
            for (var i = 0; i < count; i++)
                values[i] = ReadNumber();
            return values;
        }

        var header = ReadValues(13);
        var verticalCount = (int)header[3];
        var horizontalCount = (int)header[4];
        if (header[5] is not (1 or 2 or 3) || verticalCount is < 2 or > 10000 || horizontalCount is < 1 or > 10000 ||
            header[3] != verticalCount || header[4] != horizontalCount || header[2] < 0 ||
            (long)verticalCount * horizontalCount + verticalCount + horizontalCount > tokens.Length - index)
        {
            throw new FormatException("Некорректная таблица IES или неизвестный тип фотометрии.");
        }

        var vertical = ReadValues(verticalCount);
        var horizontal = ReadValues(horizontalCount);
        var type = (PhotometricType)header[5];
        if (!Photometry.HasValidAngles(type, vertical, horizontal))
            throw new FormatException($"Некорректные углы в таблице IES типа {type}.");

        var candela = new double[horizontalCount][];
        for (var i = 0; i < horizontalCount; i++)
        {
            candela[i] = ReadValues(verticalCount);
            for (var j = 0; j < verticalCount; j++)
            {
                candela[i][j] *= header[2];
                if (!double.IsFinite(candela[i][j]) || candela[i][j] < 0)
                    throw new FormatException("Некорректная сила света в IES.");
            }
        }

        return new Photometry(vertical, horizontal, candela, type);
    }
}
