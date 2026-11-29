using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class EditorWindow
{
    private readonly WrapPanel _placementFields = new() { ItemSpacing = 8, LineSpacing = 4, IsEnabled = false };
    private readonly CheckBox _atCeiling = new() { Content = "У потолка" };
    private readonly TextBox _lightHeight = new() { Name = "LuminaireHeight", Width = 70 };
    private readonly TextBox _azimuth = new() { Width = 65 };
    private readonly TextBox _tilt = new() { Width = 65 };
    private readonly TextBox _roll = new() { Name = "LuminaireRoll", Width = 65 };
    private (int Index, LuminairePlacement Placement, double Height)? _shownPlacement;

    private Control PlacementToolbar()
    {
        _atCeiling.IsCheckedChanged += (_, _) => _lightHeight.IsEnabled = _atCeiling.IsChecked != true;
        var apply = new Button { Content = "Применить" };
        apply.Click += (_, _) => ApplyPlacementFields();
        foreach (var control in new Control[] { _atCeiling, Label("Высота, м", 12, Muted), _lightHeight,
                     Label("Азимут, °", 12, Muted), _azimuth, Label("Наклон, °", 12, Muted), _tilt,
                     Label("Крен, °", 12, Muted), _roll, apply })
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            _placementFields.Children.Add(control);
        }

        return _placementFields;
    }

    internal static bool TryReadPlacement(bool atCeiling, string? height, string? azimuth, string? tilt,
        string? roll, out LuminairePlacement placement)
    {
        placement = default;
        if (!double.TryParse(azimuth, out var a) || !double.TryParse(tilt, out var t) ||
            !double.TryParse(roll, out var r))
            return false;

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

        if (!TryReadPlacement(_atCeiling.IsChecked == true, _lightHeight.Text, _azimuth.Text,
                _tilt.Text, _roll.Text, out var placement))
        {
            _status.Text = "Введите числовые значения высоты и углов.";
            return;
        }

        ApplyLightPlacement(placement);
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

    public void RefreshPlacementFields(LuminairePlacement? preview = null, bool force = false)
    {
        _placementFields.IsEnabled = Selected >= 0;
        if (Selected < 0)
        {
            if (_shownPlacement is not null)
            {
                _shownPlacement = null;
                _atCeiling.IsChecked = false;
                _lightHeight.Text = _azimuth.Text = _tilt.Text = _roll.Text = "";
            }
            return;
        }

        var placement = preview ?? Lights[Selected].Placement;
        var height = placement.HeightIn(Room);
        var shown = (Selected, placement, height);
        if (!force && _shownPlacement == shown)
            return;

        _shownPlacement = shown;
        _atCeiling.IsChecked = placement.Height is null;
        _lightHeight.IsEnabled = placement.Height is not null;
        _lightHeight.Text = height.ToString(CultureInfo.CurrentCulture);
        _azimuth.Text = placement.Azimuth.ToString(CultureInfo.CurrentCulture);
        _tilt.Text = placement.Tilt.ToString(CultureInfo.CurrentCulture);
        _roll.Text = placement.Roll.ToString(CultureInfo.CurrentCulture);
    }
}
