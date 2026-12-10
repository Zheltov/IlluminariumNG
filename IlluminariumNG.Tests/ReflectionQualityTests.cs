using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class ReflectionQualityTests
{
    private static IEnumerable<TestCaseData> SobolevCases()
    {
        (double Lower, double Upper, double[] Expected)[] cases =
        [
            (0.25, 0.25, [0.2218, 0.1836, 0.1154, 0.0653, 0.0370, 0.0217]),
            (0.50, 0.50, [0.5281, 0.4461, 0.2957, 0.1798, 0.1094, 0.0685]),
            (0.75, 0.75, [1.0260, 0.8912, 0.6362, 0.4269, 0.2879, 0.1987]),
            (0.25, 0.75, [0.2832, 0.2403, 0.1609, 0.0985, 0.0600, 0.0374])
        ];
        foreach (var (lower, upper, expected) in cases)
        {
            yield return new TestCaseData(false, lower, upper, expected).SetArgDisplayNames("Fast", $"{lower:P0}", $"{upper:P0}");
            yield return new TestCaseData(true, lower, upper, expected).SetArgDisplayNames("Accurate", $"{lower:P0}", $"{upper:P0}");
        }
    }

    [TestCaseSource(nameof(SobolevCases))]
    public void PresetMatchesSobolevAtAllControlPoints(bool accurate, double lower, double upper, double[] expected)
    {
        var quality = accurate ? ReflectionQuality.Accurate : ReflectionQuality.Fast;
        ReflectionReferenceTests.VerifySobolev(lower, upper, expected, accurate ? 0.13 : 0.20, PhotonMappingSettings.For(quality));
    }
}
