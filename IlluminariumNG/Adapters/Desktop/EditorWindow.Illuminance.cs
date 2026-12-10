using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using IlluminariumNG.Application;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Grid _mapDetails = new() { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 16, IsVisible = false };
    private readonly StackPanel _mapLegend = new() { Name = "IlluminanceLegend", Spacing = 3, Width = 208 };
    private readonly UniformGrid _mapSwatches = new() { Name = "IlluminanceSwatches", Rows = 1, Height = 10 };
    private readonly TextBlock _mapMidpoint = Label("", 11, Muted);
    private readonly TextBlock _mapMaximum = Label("", 11, Muted);
    private readonly TextBlock _mapReading = Label("", 12, Brushes.White);
    private readonly TextBlock _mapStatistics = Label("", 12, Muted);
    private readonly ComboBox _mapComponent = new()
    {
        Name = "IlluminanceComponent",
        Items = { "Суммарный", "Прямой", "Отражённый" },
        SelectedIndex = 0,
        IsEnabled = false
    };
    private double? _legendMaximum;

    internal IlluminanceMapViewModel IlluminanceMap { get; } = new();
    internal bool InspectsIlluminance => _workMode.ActiveMode == EditorWorkMode.Calculation;

    private Grid BuildMapDetails()
    {
        var ticks = new Grid { ColumnDefinitions = new("*,*,*") };
        ticks.Children.Add(Label("0", 11, Muted));
        _mapMidpoint.HorizontalAlignment = HorizontalAlignment.Center;
        _mapMaximum.HorizontalAlignment = HorizontalAlignment.Right;
        _mapMaximum.Name = "IlluminanceScaleMaximum";
        Grid.SetColumn(_mapMidpoint, 1);
        Grid.SetColumn(_mapMaximum, 2);
        ticks.Children.Add(_mapMidpoint);
        ticks.Children.Add(_mapMaximum);
        _mapLegend.Children.Add(Label("Освещённость, лк", 12, Muted));
        _mapLegend.Children.Add(_mapSwatches);
        _mapLegend.Children.Add(ticks);
        _mapReading.Name = "IlluminanceReading";
        _mapReading.TextWrapping = TextWrapping.Wrap;
        _mapStatistics.Name = "IlluminanceStatistics";
        _mapStatistics.TextWrapping = TextWrapping.Wrap;
        var readings = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _mapReading, _mapStatistics }
        };
        Grid.SetColumn(readings, 1);
        _mapDetails.Children.Add(_mapLegend);
        _mapDetails.Children.Add(readings);
        return _mapDetails;
    }

    private ComboBox BuildMapComponentSelector()
    {
        _mapComponent.SelectionChanged += (_, _) =>
        {
            if (_mapComponent.SelectedIndex < 0 || !IlluminanceMap.SelectComponent((IlluminanceComponent)_mapComponent.SelectedIndex))
                return;

            RefreshMapDetails();
            _plan.InvalidateVisual();
            _orbit.InvalidateVisual();
        };
        return _mapComponent;
    }

    internal void RefreshMapDetails()
    {
        var view = _viewport.SelectedIndex == 1 ? _orbit : _plan;
        _mapComponent.IsEnabled = IlluminanceMap.HasComponents;
        _mapComponent.SelectedIndex = (int)IlluminanceMap.Component;
        var maximum = IlluminanceMap.Maximum;
        var hasMap = maximum.HasValue && IlluminanceMap.Grid is { } grid && view.CanShowIlluminance(grid);
        _mapLegend.IsVisible = hasMap;
        if (hasMap && maximum is { } limit && limit != _legendMaximum)
        {
            _legendMaximum = limit;
            _mapSwatches.Children.Clear();
            var bands = limit > 0 ? IlluminanceMapViewModel.BandCount : 1;
            for (var i = 0; i < bands; i++)
                _mapSwatches.Children.Add(new Border { Background = IlluminancePalette.ForBand(i) });

            _mapMidpoint.IsVisible = _mapMaximum.IsVisible = limit > 0;
            _mapMidpoint.Text = (limit / 2).ToString("G4", CultureInfo.CurrentCulture);
            _mapMaximum.Text = limit.ToString("G4", CultureInfo.CurrentCulture);
        }

        _mapReading.IsVisible = InspectsIlluminance && maximum.HasValue;
        _mapReading.Text = !hasMap
            ? _viewport.SelectedIndex == 0 ? "Вертикальная сетка доступна в 3D." : "Поверните камеру, чтобы увидеть вертикальную сетку."
            : IlluminanceMap.SelectedCell is { } cell
                ? $"{cell.Lux:G6} лк · X {cell.Position.X:G6} м · Y {cell.Position.Y:G6} м · Z {cell.Position.Z:G6} м"
                : "Щёлкните по ячейке, чтобы узнать освещённость.";
        var statistics = IlluminanceMap.Statistics;
        _mapStatistics.IsVisible = InspectsIlluminance && statistics.HasValue;
        if (_mapStatistics.IsVisible && statistics is { } values)
        {
            var uniformity = values.Uniformity?.ToString("G4", CultureInfo.CurrentCulture) ?? "—";
            _mapStatistics.Text = $"Мин. {values.Minimum:G6} лк · Средняя {values.Average:G6} лк · Макс. {values.Maximum:G6} лк · Равномерность {uniformity}";
        }

        _mapDetails.IsVisible = _mapLegend.IsVisible || _mapReading.IsVisible || _mapStatistics.IsVisible;
    }

    internal void SelectIlluminanceCell(IlluminanceCell? cell)
    {
        if (!IlluminanceMap.Select(cell))
            return;

        RefreshMapDetails();
        _plan.InvalidateVisual();
        _orbit.InvalidateVisual();
    }
}
