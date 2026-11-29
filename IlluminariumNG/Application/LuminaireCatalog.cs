using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal sealed record CatalogModel(Guid Id, string Name, string Manufacturer, Photometry Distribution)
{
    public string DisplayName => Manufacturer.Length == 0 ? Name : $"{Name} · {Manufacturer}";
}

internal interface ILuminaireCatalogStore
{
    IReadOnlyList<CatalogModel> Load();
    void Add(CatalogModel model);
}
