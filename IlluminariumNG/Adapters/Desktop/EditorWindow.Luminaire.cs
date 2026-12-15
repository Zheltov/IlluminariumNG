using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using Vector2 = System.Numerics.Vector2;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Border _placementPane;
    private readonly TextBlock _placementTitle = Label("", 15, Brushes.White, FontWeight.SemiBold);
    private bool _lightGestureActive;
    private readonly CheckBox _atCeiling = new() { Content = "У потолка" };
    private readonly CheckBox _showPhotometry = new() { Name = "ShowPhotometry", Content = "Показать КСС" };
    private readonly PhotometryWireframeCache _wireframes = new();
    internal PhotometryWireframe? SelectedWireframe { get; private set; }
    private readonly TextBox _lightHeight = new() { Name = "LuminaireHeight" };
    private readonly TextBox _lightX = new() { Name = "LuminaireX" };
    private readonly TextBox _lightY = new() { Name = "LuminaireY" };
    private readonly TextBox _azimuth = new();
    private readonly TextBox _tilt = new() { Name = "LuminaireTilt" };
    private readonly TextBox _roll = new() { Name = "LuminaireRoll" };
    private (int Index, Vector2 Position, LuminairePlacement Placement, double Height)? _shownPlacement;

    private Border BuildPlacementPane()
    {
        _atCeiling.IsCheckedChanged += (_, _) => _lightHeight.IsEnabled = _atCeiling.IsChecked != true;
        _showPhotometry.IsCheckedChanged += (_, _) =>
        {
            PrepareWireframe();
            _orbit.InvalidateVisual();
        };
        var apply = new Button { Content = "Применить" };
        apply.Click += (_, _) => ApplyPlacementFields();

        var fields = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,86"),
            ColumnSpacing = 8,
            RowSpacing = 6
        };
        foreach (var (label, input) in new[]
        {
            ("X, м", _lightX), ("Y, м", _lightY), ("Высота, м", _lightHeight), ("Азимут, °", _azimuth), ("Наклон, °", _tilt), ("Крен, °", _roll)
        })
        {
            var row = fields.RowDefinitions.Count;
            fields.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var caption = Label(label, 12, Muted);
            caption.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(caption, row);
            Grid.SetRow(input, row);
            Grid.SetColumn(input, 1);
            fields.Children.Add(caption);
            fields.Children.Add(input);
        }

        return new Border
        {
            Name = "LuminairePropertiesPane",
            IsVisible = false,
            Width = 216,
            Margin = new Thickness(12, 0, 0, 0),
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(8),
            Background = Brush.Parse("#162230"),
            BorderBrush = Brush.Parse("#2A3B4B"),
            BorderThickness = new Thickness(1),
            Child = new ScrollViewer
            {
                Content = new StackPanel { Spacing = 12, Children = { _placementTitle, _atCeiling, fields, apply, _showPhotometry } }
            }
        };
    }

    internal static bool TryReadPlacement(bool atCeiling, string? height, string? azimuth, string? tilt,
        string? roll, out LuminairePlacement placement)
    {
        placement = default;
        if (!double.TryParse(azimuth, out var a) || !double.TryParse(tilt, out var t) ||
            !double.TryParse(roll, out var r))
        {
            return false;
        }

        double? fixedHeight = null;
        if (!atCeiling)
        {
            if (!double.TryParse(height, out var h))
                return false;
            fixedHeight = h;
        }

        placement = new(fixedHeight, a, t, r);
        return true;
    }

    private void ApplyPlacementFields()
    {
        if (Selected < 0)
            return;

        if (!float.TryParse(_lightX.Text, out var x) || !float.TryParse(_lightY.Text, out var y) ||
            !TryReadPlacement(_atCeiling.IsChecked == true, _lightHeight.Text, _azimuth.Text,
                _tilt.Text, _roll.Text, out var placement))
        {
            _status.Text = "Введите числовые значения координат, высоты и углов.";
            return;
        }

        if (_scene.TrySetLightProperties(Selected, new Vector2(x, y), placement, out var error))
            SceneChanged();
        else if (error is not null)
            _status.Text = error;
        else
            RefreshPlacementFields(force: true);
    }

    public void ApplyLightPlacement(LuminairePlacement placement)
    {
        if (Selected < 0)
            return;

        if (_scene.TrySetLightPlacement(Selected, placement, out var error))
            SceneChanged();
        else if (error is not null)
            _status.Text = error;
        else
            RefreshPlacementFields(force: true);
    }

    public void RefreshPlacementFields(LuminairePlacement? preview = null, bool force = false, Vector2? positionPreview = null)
    {
        PrepareWireframe();
        if (!_lightGestureActive)
            _placementPane.IsVisible = EditsLuminaires && Selected >= 0;

        _placementTitle.Text = Selected < 0 ? "" : $"Светильник {Selected + 1}";
        if (Selected < 0)
        {
            if (_shownPlacement is not null)
            {
                _shownPlacement = null;
                _atCeiling.IsChecked = false;
                _lightX.Text = _lightY.Text = _lightHeight.Text = _azimuth.Text = _tilt.Text = _roll.Text = "";
            }

            return;
        }

        var placement = preview ?? Lights[Selected].Placement;
        var height = placement.HeightIn(Room);
        var position = positionPreview ?? Lights[Selected].Position;
        var shown = (Selected, position, placement, height);
        if (!force && _shownPlacement == shown)
            return;

        _shownPlacement = shown;
        _lightX.Text = position.X.ToString(CultureInfo.CurrentCulture);
        _lightY.Text = position.Y.ToString(CultureInfo.CurrentCulture);
        _atCeiling.IsChecked = placement.Height is null;
        _lightHeight.IsEnabled = placement.Height is not null;
        _lightHeight.Text = height.ToString(CultureInfo.CurrentCulture);
        _azimuth.Text = placement.Azimuth.ToString(CultureInfo.CurrentCulture);
        _tilt.Text = placement.Tilt.ToString(CultureInfo.CurrentCulture);
        _roll.Text = placement.Roll.ToString(CultureInfo.CurrentCulture);
    }

    private void PrepareWireframe() => SelectedWireframe = _showPhotometry.IsChecked == true && EditsLuminaires && Selected >= 0
        ? _wireframes.Get(Lights[Selected].Distribution)
        : null;
}
