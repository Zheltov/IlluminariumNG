using System.Runtime.CompilerServices;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal sealed class PhotometryWireframeCache
{
    private readonly ConditionalWeakTable<Photometry, PhotometryWireframe> _cache = [];

    public PhotometryWireframe Get(Photometry photometry) => _cache.GetValue(photometry, PhotometryWireframe.Create);
}
