using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using Microsoft.Data.Sqlite;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed class LuminaireCatalogWindow : Window
{
    private readonly LuminaireCatalogViewModel _catalog;
    private readonly TextBox _search = new() { PlaceholderText = "Название или производитель" };
    private readonly ListBox _models = new()
    {
        ItemTemplate = new FuncDataTemplate<CatalogModel>((model, _) => new TextBlock { Text = model?.DisplayName })
    };
    private readonly Button _place = new() { Content = "Разместить на плане", IsEnabled = false };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private bool _importing;

    public LuminaireCatalogWindow(LuminaireCatalogViewModel catalog)
    {
        _catalog = catalog;
        Title = "Каталог светильников";
        Width = 540;
        Height = 460;
        MinWidth = 400;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var import = new Button { Content = "Импорт IES…" };
        var close = new Button { Content = "Закрыть", IsCancel = true };
        var commands = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { import, _place, close } };
        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"),
            RowSpacing = 10,
            Margin = new Thickness(16)
        };
        Grid.SetRow(_models, 1);
        Grid.SetRow(_status, 2);
        Grid.SetRow(commands, 3);
        layout.Children.Add(_search);
        layout.Children.Add(_models);
        layout.Children.Add(_status);
        layout.Children.Add(commands);
        Content = layout;

        _search.Text = _catalog.Search;
        _search.TextChanged += (_, _) =>
        {
            var query = _search.Text ?? "";
            if (query == _catalog.Search)
                return;

            _catalog.Search = query;
            RefreshModels();
        };
        _models.SelectionChanged += (_, _) =>
        {
            _catalog.Selected = _models.SelectedItem as CatalogModel;
            _place.IsEnabled = _catalog.Selected is not null;
        };
        _place.Click += (_, _) =>
        {
            if (!_importing && _catalog.Selected is { } model)
                Close(model);
        };
        close.Click += (_, _) => Close();
        Closing += (_, args) => args.Cancel = _importing;
        import.Click += async (_, _) => await PickPhotometry();
        RefreshModels();
    }

    private void RefreshModels()
    {
        var selected = _catalog.Selected;
        var matches = _catalog.Matches();
        _models.ItemsSource = matches;
        _models.SelectedItem = selected;
        _status.Text = matches.Count == 0 ? "Модели не найдены." : "";
        _status.IsVisible = _status.Text.Length > 0;
    }

    private async Task PickPhotometry()
    {
        if (_importing)
            return;

        _importing = true;
        var layout = (Control)Content!;
        layout.IsEnabled = false;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Импорт фотометрии в каталог",
                FileTypeFilter = [new FilePickerFileType("Фотометрия IES") { Patterns = ["*.ies", "*.IES"] }]
            });
            if (files.Count == 0)
                return;

            _status.Text = "Импорт фотометрии…";
            _status.IsVisible = true;
            await using var stream = await files[0].OpenReadAsync();
            await ImportPhotometry(stream, files[0].Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
            or SqliteException or JsonException or InvalidDataException)
        {
            _status.Text = $"Ошибка импорта. {ex.Message}";
            _status.IsVisible = true;
        }
        finally
        {
            layout.IsEnabled = true;
            _importing = false;
        }
    }

    internal async Task ImportPhotometry(Stream stream, string fileName)
    {
        using var reader = new StreamReader(stream, leaveOpen: true);
        var content = await reader.ReadToEndAsync();
        var model = await Task.Run(() => IesPhotometryReader.ParseModel(content, fileName));
        await _catalog.Import(model.Name, model.Manufacturer, model.Distribution);
        _search.Text = _catalog.Search;
        RefreshModels();
        _status.Text = $"Добавлена модель «{model.Name}».";
        _status.IsVisible = true;
    }
}
