using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal sealed class LuminaireCatalogViewModel(ILuminaireCatalogStore store)
{
    private IReadOnlyList<CatalogModel> _models = [];

    public string Search { get; set; } = "";
    public CatalogModel? Selected { get; set; }

    public IReadOnlyList<CatalogModel> Matches()
    {
        var query = Search.Trim();
        return _models.Where(model => model.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            model.Manufacturer.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    public async Task Load() => _models = await Task.Run(store.Load);

    public async Task Import(string name, string manufacturer, Photometry distribution)
    {
        var model = new CatalogModel(Guid.NewGuid(), name, manufacturer, distribution);
        await Task.Run(() => store.Add(model));
        _models = [.. _models, model];
        Search = "";
        Selected = model;
    }
}
