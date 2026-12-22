using System.Numerics;
using System.Text.Json;
using Avalonia.Controls;
using IlluminariumNG.Application;
using Microsoft.Data.Sqlite;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class EditorWindow
{
    private readonly LuminaireCatalogViewModel _catalog;
    private bool _catalogLoaded;

    private MenuItem CatalogMenuItem()
    {
        var item = new MenuItem { Header = "Каталог…" };
        item.Click += async (_, _) => await RunFileAction(OpenCatalog);
        return item;
    }

    private async Task OpenCatalog()
    {
        if (!_catalogLoaded)
        {
            try
            {
                await _catalog.Load();
                _catalogLoaded = true;
            }
            catch (Exception ex) when (ex is SqliteException or JsonException or InvalidDataException)
            {
                throw new IOException($"Ошибка каталога. {ex.Message}", ex);
            }
        }

        var dialog = new LuminaireCatalogWindow(_catalog);
        var model = await dialog.ShowDialog<CatalogModel?>(this);
        if (model is null)
            return;

        if (_scene.RoomOrNull is null)
        {
            _status.Text = "Сначала постройте помещение.";
            return;
        }

        _workMode.Select(EditorWorkMode.Luminaires);
        ShowPlanForInput();
        _plan.BeginLightPlacement(model);
        _status.Text = $"Укажите точку на плане для модели «{model.Name}».";
    }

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
}
