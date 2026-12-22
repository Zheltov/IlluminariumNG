using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using IlluminariumNG.Application;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class EditorWindow
{
    private readonly IPlanUnderlayReader? _underlayReader;
    private readonly TextBox _underlayX = new() { Name = "UnderlayX", Width = 70, Text = "0" };
    private readonly TextBox _underlayY = new() { Name = "UnderlayY", Width = 70, Text = "0" };
    private readonly TextBox _underlayRotation = new() { Name = "UnderlayRotation", Width = 70, Text = "0" };
    private readonly CheckBox _underlayVisible = new() { Name = "UnderlayVisible", Content = "Показывать", IsChecked = true };
    private bool _refreshingUnderlay;

    private StackPanel UnderlayToolbar()
    {
        var load = new Button { Content = "Загрузить DXF…", IsEnabled = _underlayReader is not null };
        load.Click += async (_, _) => await RunFileAction(LoadUnderlay);
        var remove = new Button { Content = "Удалить подложку" };
        remove.Click += (_, _) => ApplyUnderlay(null);
        var fit = new Button { Content = "Вписать подложку" };
        fit.Click += (_, _) =>
        {
            ShowPlanForInput();
            _plan.FitUnderlay();
        };
        var apply = new Button { Content = "Применить положение" };
        apply.Click += (_, _) =>
        {
            if (_scene.Underlay is not { } underlay)
                return;
            if (!double.TryParse(_underlayX.Text, out var x) || !double.TryParse(_underlayY.Text, out var y) ||
                !double.TryParse(_underlayRotation.Text, out var angle) ||
                !double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(angle))
            {
                _status.Text = "Введите конечные значения положения подложки.";
                return;
            }

            ApplyUnderlay(underlay with { OffsetX = x, OffsetY = y, Rotation = angle });
        };
        _underlayVisible.IsCheckedChanged += (_, _) =>
        {
            if (!_refreshingUnderlay && _scene.Underlay is { } underlay)
                ApplyUnderlay(underlay with { Visible = _underlayVisible.IsChecked == true });
        };
        return new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Label("Подложка DXF", 14, Avalonia.Media.Brushes.White),
                new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { load, fit, remove } },
                _underlayVisible,
                new WrapPanel { ItemSpacing = 6, Children = { Label("X, м", 12, Muted), _underlayX,
                    Label("Y, м", 12, Muted), _underlayY, Label("Угол, °", 12, Muted), _underlayRotation } },
                apply
            }
        };
    }

    private void ApplyUnderlay(PlanUnderlay? underlay)
    {
        if (!_scene.SetUnderlay(underlay))
            return;
        RefreshUnderlayFields();
        UpdateProjectTitle();
        Refresh();
    }

    private void RefreshUnderlayFields()
    {
        _refreshingUnderlay = true;
        var underlay = _scene.Underlay;
        _underlayX.Text = (underlay?.OffsetX ?? 0).ToString(CultureInfo.CurrentCulture);
        _underlayY.Text = (underlay?.OffsetY ?? 0).ToString(CultureInfo.CurrentCulture);
        _underlayRotation.Text = (underlay?.Rotation ?? 0).ToString(CultureInfo.CurrentCulture);
        _underlayVisible.IsChecked = underlay?.Visible ?? true;
        _refreshingUnderlay = false;
    }

    private async Task LoadUnderlay()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите чертёж DXF",
            FileTypeFilter = [new FilePickerFileType("Чертёж DXF") { Patterns = ["*.dxf"] }]
        });
        if (files.Count == 0 || _underlayReader is null)
            return;
        await using var stream = await files[0].OpenReadAsync();
        await LoadUnderlayStream(stream);
    }

    internal async Task LoadUnderlayStream(Stream stream)
    {
        if (_underlayReader is null)
            throw new InvalidOperationException("Импорт DXF недоступен.");
        var drawing = await _underlayReader.ReadAsync(stream);
        var unit = await ChooseUnderlayUnits(drawing);
        if (unit is null)
            return;
        _plan.StopInteraction();
        _orbit.StopInteraction();
        CancelPlanTool();
        _scene.ImportUnderlay(PlanUnderlay.FromDrawing(drawing, unit.Value));
        Selected = -1;
        SelectMaterialSurface(null);
        RefreshInteriorSelection(null);
        RefreshUnderlayFields();
        SceneChanged();
        ShowPlanForInput();
        _plan.FitUnderlay();
        _status.Text = "Подложка загружена. Выберите «Новый контур», чтобы построить помещение.";
    }

    internal Task<UnderlayUnits?> ChooseUnderlayUnits(UnderlayDrawing drawing)
    {
        var selector = new ComboBox
        {
            ItemsSource = new[] { "Миллиметры", "Сантиметры", "Метры" },
            SelectedIndex = drawing.SuggestedUnits is { } unit ? (int)unit : -1,
            MinWidth = 180
        };
        var warning = drawing.Warnings.Length == 0 ? "" :
            $"Некоторые элементы или данные пропущены ({drawing.Warnings.Length}):\n" +
            string.Join("\n", drawing.Warnings.Take(8));
        var accept = new Button { Content = "Загрузить" };
        var cancel = new Button { Content = "Отмена", IsCancel = true };
        var dialog = new Window
        {
            Title = "Единицы чертежа",
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 10,
                Children =
            {
                new TextBlock { Text = "Подтвердите единицы. Загрузка очистит сцену; действие можно отменить.",
                    MaxWidth = 500, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, selector,
                new TextBlock { Text = warning, MaxWidth = 500, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { accept, cancel } }
            }
            }
        };
        accept.IsEnabled = selector.SelectedIndex >= 0;
        selector.SelectionChanged += (_, _) => accept.IsEnabled = selector.SelectedIndex >= 0;
        accept.Click += (_, _) => dialog.Close((UnderlayUnits?)selector.SelectedIndex);
        cancel.Click += (_, _) => dialog.Close(null);
        return dialog.ShowDialog<UnderlayUnits?>(this);
    }
}
