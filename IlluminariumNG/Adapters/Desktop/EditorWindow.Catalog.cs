using System.Numerics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using Microsoft.Data.Sqlite;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class EditorWindow
{
    private readonly LuminaireCatalogViewModel _catalog;
    private readonly TextBox _catalogSearch = new() { PlaceholderText = "Название или производитель", Width = 225 };
    private readonly ComboBox _catalogModels = new()
    {
        PlaceholderText = "Модель из каталога",
        Width = 240,
        ItemTemplate = new FuncDataTemplate<CatalogModel>((model, _) => new TextBlock { Text = model?.DisplayName })
    };

    private readonly Button _placeModel = new() { Content = "Разместить на плане", IsEnabled = false };

    public void PlaceCatalogModel(CatalogModel model, Vector2 position)
    {
        if (!_scene.TryAddLight(model.Distribution, position))
        {
            _status.Text = "Выберите точку внутри помещения.";
            return;
        }

        _plan.CancelLightPlacement();
        SelectInterior(null);
        Selected = Lights.Count - 1;
        SceneChanged();
    }

    private Control CatalogToolbar()
    {
        var import = new Button { Content = "Импорт IES…" };
        import.Click += async (_, _) => await RunCatalogAction(ImportPhotometry);
        _catalogSearch.TextChanged += (_, _) =>
        {
            var search = _catalogSearch.Text ?? "";
            if (_catalog.Search == search)
                return;
            _catalog.Search = search;
            RefreshCatalog();
        };
        _catalogModels.SelectionChanged += (_, _) =>
        {
            _catalog.Selected = _catalogModels.SelectedItem as CatalogModel;
            _placeModel.IsEnabled = _catalog.Selected is not null;
        };
        _placeModel.Click += (_, _) =>
        {
            if (_catalog.Selected is not { } model)
                return;

            _viewport.SelectedIndex = 0;
            _plan.BeginLightPlacement(model);
            _status.Text = $"Укажите точку на плане для модели «{model.Name}».";
        };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { import, _catalogSearch, _catalogModels, _placeModel }
        };
    }

    private void RefreshCatalog()
    {
        var selected = _catalog.Selected;
        _catalogModels.ItemsSource = _catalog.Matches();
        _catalogModels.SelectedItem = selected;
    }

    private Task RunCatalogAction(Func<Task> action) => RunFileAction(async () =>
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is SqliteException or JsonException or InvalidDataException)
        {
            throw new IOException($"Ошибка каталога. {ex.Message}", ex);
        }
    });

    private async Task ImportPhotometry()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Импорт фотометрии в каталог",
            FileTypeFilter = [new FilePickerFileType("Фотометрия IES") { Patterns = ["*.ies", "*.IES"] }]
        });
        if (files.Count == 0)
            return;

        await using var stream = await files[0].OpenReadAsync();
        using var reader = new StreamReader(stream);
        var content = await reader.ReadToEndAsync();
        var fileName = files[0].Name;
        var model = await Task.Run(() => IesPhotometryReader.ParseModel(content, fileName));
        await _catalog.Import(model.Name, model.Manufacturer, model.Distribution);
        _catalogSearch.Text = "";
        RefreshCatalog();
        _status.Text = $"В каталог добавлена модель «{model.Name}».";
    }
}
