using System.Globalization;
using Avalonia.Controls;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class EditorWindow
{
    private const string WorkPlaneName = "Рабочая плоскость · 0,8 м";
    private readonly ComboBox _surfaceList = new() { Name = "CalculationSurfaces" };
    private readonly ComboBox _reflectionQuality = new()
    {
        Name = "ReflectionQuality",
        Items = { "Быстрое", "Точное" },
        SelectedIndex = 0
    };
    private readonly TextBox _surfaceName = new() { Name = "SurfaceName" };
    private readonly ComboBox _surfaceOrientation = new()
    {
        Name = "SurfaceOrientation",
        Items = { "Горизонтальная", "Вертикальная" }
    };
    private readonly TextBox[] _surfaceNumbers = new TextBox[7];
    private readonly Button _applySurface = new() { Name = "ApplySurface", Content = "Обновить выбранную" };
    private readonly Button _removeSurface = new() { Name = "RemoveSurface", Content = "Удалить выбранную" };
    private IReadOnlyList<CalculationSurface>? _listedSurfaces;
    private int _shownSurface = -2;
    private bool _updatingSurfaceList;

    public CalculationGrid? ResultGrid => _scene.ResultGrid;
    private string CalculationName => _scene.SelectedSurface < 0
        ? WorkPlaneName : _scene.Surfaces[_scene.SelectedSurface].Name;

    private StackPanel BuildCalculationTools()
    {
        _reflectionQuality.SelectionChanged += (_, _) =>
        {
            if (_reflectionQuality.SelectedIndex < 0)
                return;

            var quality = _reflectionQuality.SelectedIndex == 0 ? ReflectionQuality.Fast : ReflectionQuality.Accurate;
            if (!_scene.SelectReflectionQuality(quality))
                return;

            CancelCalculation();
            _resultStatus = "Качество изменено · запустите расчёт";
            Refresh();
        };

        _surfaceList.SelectionChanged += (_, _) =>
        {
            if (_updatingSurfaceList || _surfaceList.SelectedIndex < 0)
                return;
            _scene.SelectSurface(_surfaceList.SelectedIndex - 1);
            CancelCalculation();
            _resultStatus = CalculationName;
            Refresh();
        };

        var fields = new StackPanel { Spacing = 4 };
        var labels = new[] { "X, м", "Y, м", "Z, м", "Ширина, м", "Длина / высота, м", "Азимут, °", "Шаг сетки, м" };
        var names = new[] { "SurfaceX", "SurfaceY", "SurfaceZ", "SurfaceWidth", "SurfaceLength", "SurfaceAzimuth", "SurfaceStep" };
        for (var i = 0; i < labels.Length; i++)
        {
            var input = new TextBox { Name = names[i], MinWidth = 90 };
            _surfaceNumbers[i] = input;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,100"), ColumnSpacing = 6 };
            var label = Label(labels[i], 12, Muted);
            label.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
            row.Children.Add(label);
            Grid.SetColumn(input, 1);
            row.Children.Add(input);
            fields.Children.Add(row);
        }

        var add = new Button { Name = "AddSurface", Content = "Создать поверхность" };
        add.Click += (_, _) => ApplySurface(null);
        _applySurface.Click += (_, _) => ApplySurface(_scene.SelectedSurface);
        _removeSurface.Click += (_, _) =>
        {
            _scene.RemoveSurface(_scene.SelectedSurface);
            SceneChanged();
        };

        return ToolGroup(Label("Качество отражений", 12, Muted), _reflectionQuality,
            Label("Вклад света", 12, Muted), BuildMapComponentSelector(),
            Label("Поверхности проекта", 14, Muted), _surfaceList,
            Label("Название", 12, Muted), _surfaceName, _surfaceOrientation, fields,
            new WrapPanel { ItemSpacing = 5, LineSpacing = 5, Children = { add, _applySurface, _removeSurface } });
    }

    private void ApplySurface(int? index)
    {
        var values = new double[_surfaceNumbers.Length];
        for (var i = 0; i < values.Length; i++)
        {
            if (double.TryParse(_surfaceNumbers[i].Text, NumberStyles.Float, CultureInfo.CurrentCulture, out values[i]))
                continue;
            _status.Text = "Введите числовое значение.";
            _surfaceNumbers[i].Focus();
            return;
        }

        var surface = new CalculationSurface(_surfaceName.Text?.Trim() ?? "", new(values[0], values[1], values[2]),
            values[3], values[4], _surfaceOrientation.SelectedIndex == 1, values[5], values[6]);
        var revision = _scene.Revision;
        if (!_scene.TrySetSurface(index, surface, out var error))
        {
            _status.Text = error;
            return;
        }

        if (_scene.Revision != revision)
            SceneChanged();
        else
            Refresh();
    }

    private void RefreshSurfaceFields()
    {
        if (_scene.RoomOrNull is null)
        {
            _listedSurfaces = null;
            _shownSurface = -2;
            return;
        }

        var surfaces = _scene.Surfaces;
        var selected = _scene.SelectedSurface;
        if (ReferenceEquals(_listedSurfaces, surfaces) && _shownSurface == selected)
            return;

        _updatingSurfaceList = true;
        if (!ReferenceEquals(_listedSurfaces, surfaces))
            _surfaceList.ItemsSource = surfaces.Select(surface => surface.Name).Prepend(WorkPlaneName).ToArray();
        _surfaceList.SelectedIndex = selected + 1;
        _updatingSurfaceList = false;

        _listedSurfaces = surfaces;
        _shownSurface = selected;
        var surface = selected >= 0 ? surfaces[selected] : new CalculationSurface("Поверхность",
            new(Room.MinX, Room.MinY, Room.WorkHeight), Room.Width, Room.Depth, false, 0, 0.25);
        _surfaceName.Text = surface.Name;
        _surfaceOrientation.SelectedIndex = surface.IsVertical ? 1 : 0;
        double[] values = [surface.Origin.X, surface.Origin.Y, surface.Origin.Z, surface.Width, surface.Length,
            surface.Azimuth, surface.Step];
        for (var i = 0; i < values.Length; i++)
            _surfaceNumbers[i].Text = values[i].ToString(CultureInfo.CurrentCulture);
        _applySurface.IsVisible = _removeSurface.IsVisible = selected >= 0;
    }
}
