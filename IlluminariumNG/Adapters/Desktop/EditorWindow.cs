using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class EditorWindow : Window
{
    private static readonly IBrush Muted = Brush.Parse("#9FB2C2");
    private readonly SceneView _plan;
    private readonly SceneView _orbit;
    private readonly TextBlock _status = Label("", 13, Muted);
    private readonly TextBlock _selection = Label("", 13, Muted);
    private readonly MenuItem _undo = new() { Header = "Отменить правку" };
    private readonly Button _calculate = new() { Content = "Рассчитать" };
    private readonly Button _remove = new() { Content = "Удалить" };
    private CancellationTokenSource? _pending;
    private string _resultStatus = "Расчётная плоскость · 0,8 м";
    private readonly TextBox _height = new() { Text = 2.8.ToString(), Width = 72 };

    private readonly EditorScene _scene = new(new Room(8, 6),
    [
        new(new Vector2(2, 2), Photometry.Sample),
        new(new Vector2(6, 2), Photometry.Sample),
        new(new Vector2(4, 4), Photometry.Sample)
    ]);

    private readonly CheckBox _snapGrid = new() { Content = "Сетка 0,25 м", IsChecked = true };
    private readonly CheckBox _snapGeometry = new() { Content = "Точки геометрии", IsChecked = true };

    public bool SnapGrid => _snapGrid.IsChecked == true;
    public bool SnapGeometry => _snapGeometry.IsChecked == true;
    public Room Room => _scene.Room;
    public IReadOnlyList<Luminaire> Lights => _scene.Lights;
    public int Selected { get; private set; } = -1;
    public double[,]? Result => _scene.Result;

    private readonly IProjectFile _projectFile;

    private readonly TabControl _viewport;

    public EditorWindow(IProjectFile projectFile, LuminaireCatalogViewModel catalog)
    {
        _projectFile = projectFile;
        _catalog = catalog;
        UpdateProjectTitle();
        Width = 1200;
        Height = 760;
        MinWidth = 850;
        MinHeight = 560;
        Background = Brush.Parse("#0C131E");

        _plan = new SceneView(this, false);
        _orbit = new SceneView(this, true);
        _viewport = new TabControl
        {
            Items =
            {
                new TabItem
                {
                    Header = "Вид сверху",
                    Content = ViewPanel("Перетащите светильник или выберите инструмент редактора", _plan)
                },
                new TabItem
                {
                    Header = "3D",
                    Content = ViewPanel("Фон — камера · ручки В — высота, А — азимут, Н — наклон, К — крен", _orbit)
                }
            },
            SelectedIndex = 0
        };
        _viewport.SelectionChanged += (_, args) =>
        {
            if (args.Source != _viewport)
                return;

            var previous = _viewport.SelectedIndex == 0 ? _orbit : _plan;
            previous.StopInteraction();
        };

        var draw = new Button { Content = "Новый контур" };
        draw.Click += (_, _) =>
        {
            _viewport.SelectedIndex = 0;
            _plan.BeginOutline(true);
            _status.Text = "Поставьте вершины на плане. Нажмите первую вершину или «Замкнуть».";
        };
        var edit = new Button { Content = "Править вершины" };
        edit.Click += (_, _) =>
        {
            _viewport.SelectedIndex = 0;
            _plan.BeginOutline(false);
            _status.Text = "Перетащите вершину. Двойной щелчок по стене добавляет вершину, правый щелчок по вершине удаляет её.";
        };
        var accept = new Button { Content = "Замкнуть" };
        accept.Click += (_, _) => _plan.AcceptOutline();
        var cancel = new Button { Content = "Выйти из режима" };
        cancel.Click += (_, _) =>
        {
            _plan.CancelOutline();
            _plan.CancelInterior();
            _plan.CancelLightPlacement();
            Refresh();
        };
        var setHeight = new Button { Content = "Задать высоту" };
        setHeight.Click += (_, _) => ApplyOutline(Room.Vertices);
        var outlineToolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var control in new Control[] { draw, edit, accept, cancel, Label("Высота, м", 12, Muted), _height, setHeight })
            outlineToolbar.Children.Add(control);

        var add = new Button { Content = "Добавить" };
        add.Click += (_, _) => AddLight(Photometry.Sample);
        _remove.Click += (_, _) =>
        {
            if (Selected < 0)
                return;
            _scene.RemoveLight(Selected);
            Selected = -1;
            SceneChanged();
        };
        _calculate.Click += async (_, _) => await Calculate();

        var toolbar = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        foreach (var control in new[] { add, _remove, _calculate })
        {
            control.VerticalAlignment = VerticalAlignment.Bottom;
            toolbar.Children.Add(control);
        }

        var editMenu = new MenuItem { Header = "Правка", ItemsSource = new[] { _undo } };
        var menu = new Menu { ItemsSource = new[] { FileMenu(), editMenu } };
        _undo.Click += (_, _) => UndoEdit();
        var header = new StackPanel { Spacing = 8 };
        header.Children.Add(outlineToolbar);
        var snapping = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        snapping.Children.Add(_snapGrid);
        snapping.Children.Add(_snapGeometry);
        _snapGrid.IsCheckedChanged += (_, _) => { _plan.ClearSnapPreview(); _plan.InvalidateVisual(); };
        _snapGeometry.IsCheckedChanged += (_, _) => _plan.ClearSnapPreview();
        header.Children.Add(snapping);
        header.Children.Add(InteriorToolbar());
        header.Children.Add(toolbar);
        header.Children.Add(CatalogToolbar());
        header.Children.Add(PlacementToolbar());
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        Grid.SetColumn(_selection, 1);
        footer.Children.Add(_status);
        footer.Children.Add(_selection);
        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            RowSpacing = 10,
            Margin = new Thickness(16, 6, 16, 12)
        };
        Grid.SetRow(header, 1);
        Grid.SetRow(_viewport, 2);
        Grid.SetRow(footer, 3);
        layout.Children.Add(menu);
        layout.Children.Add(header);
        layout.Children.Add(_viewport);
        layout.Children.Add(footer);
        Content = layout;
        AddHandler(KeyDownEvent, UndoKeyDown, RoutingStrategies.Tunnel);
        Opened += async (_, _) => await RunCatalogAction(async () =>
        {
            await _catalog.Load();
            RefreshCatalog();
        });
        Closing += OnProjectClosing;
        Closed += (_, _) => _pending?.Cancel();
        Refresh();
    }

    public void BeginLightGesture() => _scene.BeginGesture();

    public void EndLightGesture()
    {
        _scene.EndGesture();
        UpdateProjectTitle();
        RefreshUndo();
    }

    public void RefreshUndo() => _undo.IsEnabled = _scene.CanUndo || _plan.HasDraft;

    private void UndoKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _orbit.CancelPlacementDrag())
        {
            e.Handled = true;
            return;
        }
        var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (_fileAction || e.Key != Key.Z || e.KeyModifiers != modifier || e.Source is TextBox)
            return;

        UndoEdit();
        e.Handled = true;
    }

    private void UndoEdit()
    {
        if (_orbit.CancelPlacementDrag())
            return;

        if (_plan.HasDraft)
        {
            _plan.StopInteraction();
            _plan.CancelOutline();
            _plan.CancelInterior();
            _plan.CancelLightPlacement();
            Refresh();
            return;
        }

        _plan.StopInteraction();
        _orbit.StopInteraction();
        var selectedLight = Selected >= 0 ? Lights[Selected] : null;
        var count = Lights.Count;
        if (!_scene.TryUndo())
            return;

        _plan.CancelOutline();
        _height.Text = Room.Height.ToString();
        RefreshInteriorSelection(null);
        if (selectedLight is null || Lights.Count != count ||
            Lights[Selected].Position != selectedLight.Position ||
            Lights[Selected].Distribution != selectedLight.Distribution)
            Selected = -1;
        SceneChanged();
    }

    public void Select(int index)
    {
        if (Selected != index)
            _orbit.CancelPlacementDrag();
        Selected = index;
        Refresh();
    }

    public void MoveSelected(Vector2 position, bool snapToGrid)
    {
        if (Selected >= 0 && _scene.TryMoveLight(Selected, position, snapToGrid))
            SceneChanged();
    }

    public bool ApplyOutline(IEnumerable<RoomPoint> vertices)
    {
        if (!double.TryParse(_height.Text, out var height))
        {
            _status.Text = "Введите высоту в метрах.";
            return false;
        }

        var revision = _scene.Revision;
        if (!_scene.TryApplyOutline(vertices, height, out var error))
        {
            _status.Text = error;
            return false;
        }

        if (revision != _scene.Revision)
            SceneChanged();
        return true;
    }

    private void AddLight(Photometry distribution)
    {
        if (!_scene.TryAddLight(distribution))
        {
            _status.Text = "Координаты помещения слишком точны для размещения светильника.";
            return;
        }

        Selected = Lights.Count - 1;
        SceneChanged();
    }

    private async Task Calculate()
    {
        if (_pending is not null)
        {
            _pending.Cancel();
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _pending = cancellation;
        _calculate.Content = "Отменить";
        _status.Text = "Расчёт освещённости…";
        var revision = _scene.Revision;
        try
        {
            var result = await _scene.CalculateAsync(cancellation.Token);
            if (result is null || revision != _scene.Revision || cancellation.IsCancellationRequested)
                return;

            var average = Illuminance.Mean(result);
            _resultStatus = double.IsNaN(average) ? "Внутри контура нет точек расчётной сетки." : $"Средняя: {average:F0} лк   ·   Шкала 0–350+ лк   ·   Плоскость 0,8 м";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            if (revision == _scene.Revision && cancellation.IsCancellationRequested)
                _resultStatus = "Расчёт отменён";
            _pending = null;
            _calculate.Content = "Рассчитать";
            Refresh();
        }
    }

    private void SceneChanged()
    {
        UpdateProjectTitle();
        _pending?.Cancel();
        _resultStatus = "Сцена изменена · запустите расчёт";
        Refresh();
    }

    private void Refresh()
    {
        _status.Text = _resultStatus;
        RefreshUndo();
        RefreshPlacementFields(_orbit.PlacementPreview);
        _remove.IsEnabled = Selected >= 0;
        _selection.Text = Selected < 0
            ? $"Светильников: {Lights.Count}"
            : $"Светильник {Selected + 1}  ·  X {Lights[Selected].Position.X:F2} м  ·  Y {Lights[Selected].Position.Y:F2} м";
        _plan.InvalidateVisual();
        _orbit.InvalidateVisual();
    }

    private static Border ViewPanel(string hint, SceneView view)
    {
        var heading = Label(hint, 12, Muted);
        heading.Margin = new Thickness(14, 8);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(view, 1);
        layout.Children.Add(heading);
        layout.Children.Add(view);
        return new Border
        {
            Background = Brush.Parse("#162230"),
            BorderBrush = Brush.Parse("#2A3B4B"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = layout
        };
    }

    private static TextBlock Label(string title, double size, IBrush color, FontWeight weight = FontWeight.Normal) =>
        new() { Text = title, FontSize = size, Foreground = color, FontWeight = weight };

}
