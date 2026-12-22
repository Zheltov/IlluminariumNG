using System.Globalization;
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
    private readonly ProgressBar _calculationProgress = new()
    {
        Name = "CalculationProgress",
        Width = 100,
        Minimum = 0,
        Maximum = 100,
        IsVisible = false
    };
    private readonly TextBlock _calculationPhase = Label("", 12, Muted);
    private readonly Button _calculate = new() { Content = "Рассчитать" };
    private readonly Button _remove = new() { Content = "Удалить" };
    private CancellationTokenSource? _pending;
    private string _resultStatus = WorkPlaneName;
    private readonly TextBox _height = new() { Name = "RoomHeight", Text = 2.8.ToString(CultureInfo.CurrentCulture), Width = 72 };

    private readonly EditorScene _scene;
    private readonly List<Control> _roomDependentControls = [];

    private readonly CheckBox _snapGrid = new() { Content = "Сетка 0,25 м", IsChecked = true };
    private readonly CheckBox _snapGeometry = new() { Content = "Точки геометрии", IsChecked = true };

    public bool SnapGrid => _snapGrid.IsChecked == true;
    public bool SnapGeometry => _snapGeometry.IsChecked == true;
    public Room Room => _scene.Room;
    internal Room? RoomOrNull => _scene.RoomOrNull;
    public IReadOnlyList<Luminaire> Lights => _scene.Lights;
    public int Selected { get; private set; } = -1;
    public double[,]? Result => _scene.Result;

    private readonly IProjectFile _projectFile;

    private readonly TabControl _viewport;
    private readonly EditorWorkModeViewModel _workMode = new();

    internal bool EditsGeometry => _workMode.ActiveMode == EditorWorkMode.Geometry;
    internal PlanUnderlay? Underlay => _scene.Underlay;
    internal bool EditsLuminaires => _workMode.ActiveMode == EditorWorkMode.Luminaires;

    public EditorWindow(IProjectFile projectFile, LuminaireCatalogViewModel catalog, IRayVisibilityFactory? visibilityFactory = null,
        MaterialCatalogViewModel? materialCatalog = null, IPlanUnderlayReader? underlayReader = null)
    {
        _scene = new EditorScene(new Room(8, 6),
        [
            new(new Vector2(2, 2), Photometry.Sample),
            new(new Vector2(6, 2), Photometry.Sample),
            new(new Vector2(4, 4), Photometry.Sample)
        ], visibilityFactory);
        _materials = new MaterialsViewModel(_scene);
        _materialCatalog = materialCatalog;
        _projectFile = projectFile;
        _underlayReader = underlayReader;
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
                    Content = _plan
                },
                new TabItem
                {
                    Header = "3D",
                    Content = _orbit
                }
            },
            SelectedIndex = 0
        };
        _viewport.SelectionChanged += (_, args) =>
        {
            if (args.Source != _viewport)
                return;

            var previous = _viewport.SelectedIndex == 0 ? _orbit : _plan;
            CancelMaterialDrag();
            previous.StopInteraction();
            SetCameraTool(ActiveCameraTool);
            RefreshMapDetails();
        };

        var draw = new Button { Content = "Новый контур" };
        draw.Click += (_, _) =>
        {
            ShowPlanForInput();
            _plan.BeginOutline(true);
            _status.Text = "Поставьте вершины на плане. Нажмите первую вершину или «Замкнуть».";
        };
        var edit = new Button { Content = "Править вершины" };
        edit.Click += (_, _) =>
        {
            ShowPlanForInput();
            _plan.BeginOutline(false);
            _status.Text = "Перетащите вершину. Двойной щелчок по стене добавляет вершину, правый щелчок по вершине удаляет её.";
        };
        var accept = new Button { Content = "Замкнуть" };
        accept.Click += (_, _) => _plan.AcceptOutline();
        var cancel = new Button { Content = "Отменить инструмент" };
        cancel.Click += (_, _) =>
        {
            CancelPlanTool();
            Refresh();
        };
        var setHeight = new Button { Content = "Задать высоту" };
        setHeight.Click += (_, _) => ApplyOutline(Room.Vertices);
        var outlineToolbar = new WrapPanel
        {
            ItemSpacing = 6,
            LineSpacing = 6,
            Children = { draw, edit, accept }
        };
        var roomHeight = new WrapPanel
        {
            ItemSpacing = 6,
            LineSpacing = 6,
            Children = { Label("Высота, м", 12, Muted), _height, setHeight }
        };
        var add = new Button { Content = "Добавить…" };
        add.Click += async (_, _) => await RunFileAction(OpenCatalog);
        _remove.Click += (_, _) =>
        {
            if (Selected < 0)
                return;
            _scene.RemoveLight(Selected);
            Selected = -1;
            SceneChanged();
        };
        _calculate.Click += async (_, _) => await Calculate();

        var editMenu = new MenuItem { Header = "Правка", ItemsSource = new[] { _undo } };
        var menuItems = new List<MenuItem> { FileMenu(), editMenu, CatalogMenuItem() };
        if (_materialCatalog is not null)
            menuItems.Add(MaterialCatalogMenuItem());
        var menu = new Menu { ItemsSource = menuItems };
        _undo.Click += (_, _) => UndoEdit();

        var commonTools = new StackPanel
        {
            Spacing = 4,
            Children = { _snapGrid, _snapGeometry, cancel }
        };
        _snapGrid.IsCheckedChanged += (_, _) =>
        {
            _plan.ClearSnapPreview();
            _plan.InvalidateVisual();
        };
        _snapGeometry.IsCheckedChanged += (_, _) => _plan.ClearSnapPreview();

        var interiorToolbar = InteriorToolbar();
        var luminaireTools = ToolGroup(Label("Расстановка", 14, Brushes.White, FontWeight.SemiBold),
            new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { add, _remove } });
        var calculationModeTools = BuildCalculationTools();
        var materialTools = BuildMaterialTools();
        _roomDependentControls.AddRange([edit, setHeight, interiorToolbar, luminaireTools, calculationModeTools, materialTools]);
        var modeTools = new Dictionary<EditorWorkMode, Control>
        {
            [EditorWorkMode.Geometry] = ToolGroup(
                Label("Контур помещения", 14, Brushes.White, FontWeight.SemiBold),
                outlineToolbar, roomHeight,
                Label("Элементы помещения", 14, Brushes.White, FontWeight.SemiBold),
                interiorToolbar, UnderlayToolbar()),
            [EditorWorkMode.Luminaires] = luminaireTools,
            [EditorWorkMode.Calculation] = calculationModeTools,
            [EditorWorkMode.Materials] = materialTools
        };
        _placementPane = BuildPlacementPane();

        var modeSelector = BuildWorkModeSelector();
        var modeScroll = new ScrollViewer { Name = "WorkModeTools", Content = modeTools[_workMode.ActiveMode] };
        _workMode.ModeChanged += () =>
        {
            CancelMaterialDrag();
            _plan.StopInteraction();
            _orbit.StopInteraction();
            ShowWorkMode(modeSelector);
            modeScroll.Content = modeTools[_workMode.ActiveMode];
            modeScroll.Offset = default;
            cancel.IsVisible = EditsGeometry || EditsLuminaires;
            if (!InspectsIlluminance)
                SelectIlluminanceCell(null);
            CancelPlanTool();
            SelectInterior(null);
            Select(-1);
            if (EditsMaterials)
            {
                RefreshMaterials();
                _ = LoadMaterialSamples();
            }
            else
            {
                _materialLoadGeneration++;
                SelectMaterialSurface(null);
            }

            _orbit.InvalidateVisual();
        };

        var toolsLayout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8 };
        Grid.SetRow(modeScroll, 1);
        Grid.SetRow(commonTools, 2);
        toolsLayout.Children.Add(modeSelector);
        toolsLayout.Children.Add(modeScroll);
        toolsLayout.Children.Add(commonTools);
        var toolsPane = new Border
        {
            Name = "ToolsPane",
            Margin = new Thickness(0, 0, 12, 0),
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(8),
            Background = Brush.Parse("#162230"),
            BorderBrush = Brush.Parse("#2A3B4B"),
            BorderThickness = new Thickness(1),
            Child = toolsLayout
        };

        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        Grid.SetColumn(_selection, 1);
        footer.Children.Add(_status);
        footer.Children.Add(_selection);
        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"),
            ColumnDefinitions = new ColumnDefinitions("312,*,Auto"),
            RowSpacing = 8,
            Margin = new Thickness(16, 6, 16, 12)
        };
        Grid.SetColumnSpan(menu, 3);
        Grid.SetRow(toolsPane, 1);
        Grid.SetRowSpan(toolsPane, 2);
        _calculationPhase.Name = "CalculationPhase";
        _calculationPhase.VerticalAlignment = VerticalAlignment.Center;
        var calculationTools = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { _calculationPhase, _calculationProgress, _calculate }
        };
        Grid.SetRow(calculationTools, 1);
        Grid.SetColumn(calculationTools, 1);
        var scenePanel = BuildScenePanel();
        Grid.SetRow(scenePanel, 2);
        Grid.SetColumn(scenePanel, 1);
        var mapDetails = BuildMapDetails();
        Grid.SetRow(mapDetails, 3);
        Grid.SetColumn(mapDetails, 1);
        Grid.SetRow(footer, 4);
        Grid.SetRow(_placementPane, 1);
        Grid.SetRowSpan(_placementPane, 2);
        Grid.SetColumn(_placementPane, 2);
        layout.Children.Add(menu);
        Grid.SetColumnSpan(footer, 3);
        layout.Children.Add(toolsPane);
        layout.Children.Add(calculationTools);
        layout.Children.Add(scenePanel);
        layout.Children.Add(_placementPane);
        layout.Children.Add(mapDetails);
        layout.Children.Add(footer);
        Content = layout;
        AddHandler(KeyDownEvent, UndoKeyDown, RoutingStrategies.Tunnel);
        Closing += OnProjectClosing;
        Closed += (_, _) => _pending?.Cancel();
        Refresh();
    }

    public void BeginLightGesture()
    {
        _lightGestureActive = true;
        _scene.BeginGesture();
    }

    public void EndLightGesture()
    {
        _scene.EndGesture();
        _lightGestureActive = false;
        RefreshPlacementFields();
        UpdateProjectTitle();
        RefreshUndo();
        RefreshSurfaceFields();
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

    private void CancelPlanTool()
    {
        _plan.CancelOutline();
        _plan.CancelInterior();
        _plan.CancelLightPlacement();
    }

    private void UndoEdit()
    {
        if (_orbit.CancelPlacementDrag())
            return;

        if (_plan.HasDraft)
        {
            _plan.StopInteraction();
            CancelPlanTool();
            Refresh();
            return;
        }

        _plan.StopInteraction();
        _orbit.StopInteraction();
        var selectedLight = Selected >= 0 ? Lights[Selected] : null;
        var count = Lights.Count;
        var origin = _plan.Project(0, 0);
        var scale = _plan.PlanScale;
        if (!_scene.TryUndo())
            return;

        _plan.PreservePlanView(origin, scale);

        _plan.CancelOutline();
        _height.Text = (_scene.RoomOrNull?.Height ?? Room.MountHeight).ToString(CultureInfo.CurrentCulture);
        RefreshUnderlayFields();
        RefreshInteriorSelection(null);
        if (selectedLight is null || Lights.Count != count ||
            Lights[Selected].Position != selectedLight.Position ||
            Lights[Selected].Distribution != selectedLight.Distribution)
        {
            Selected = -1;
        }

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

    public bool ApplyOutline(IEnumerable<RoomPoint> vertices, OutlineVertexChange? change = null)
    {
        if (!double.TryParse(_height.Text, out var height))
        {
            _status.Text = "Введите высоту в метрах.";
            return false;
        }

        var revision = _scene.Revision;
        var origin = _plan.Project(0, 0);
        var scale = _plan.PlanScale;
        if (!_scene.TryApplyOutline(vertices, height, out var error, change))
        {
            _status.Text = error;
            return false;
        }

        if (revision != _scene.Revision)
        {
            _plan.PreservePlanView(origin, scale);
            SceneChanged();
        }

        return true;
    }

    private async Task Calculate()
    {
        if (_pending is not null)
        {
            CancelCalculation();
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _pending = cancellation;
        _calculate.Content = "Отменить расчёт";
        _calculationPhase.Text = "Подготовка сцены…";
        _calculationProgress.IsIndeterminate = true;
        _calculationProgress.Value = 0;
        _calculationProgress.IsVisible = true;
        var revision = _scene.Revision;
        var progress = new Progress<int>(percent =>
        {
            if (_pending != cancellation || cancellation.IsCancellationRequested || revision != _scene.Revision)
                return;

            _calculationProgress.IsIndeterminate = false;
            _calculationProgress.Value = percent;
            _calculationPhase.Text = $"Расчёт · {percent}%";
        });
        try
        {
            var result = await _scene.CalculateAsync(cancellation.Token, progress);
            if (result is null || revision != _scene.Revision || cancellation.IsCancellationRequested)
                return;

            IlluminanceMap.Show(_scene.ResultGrid, _scene.CalculationResult);
            _resultStatus = IlluminanceMap.HasComponents ? CalculationName : "Внутри контура нет точек расчётной сетки.";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (RayVisibilityException error)
        {
            if (revision == _scene.Revision)
                _resultStatus = error.Message;
        }
        finally
        {
            if (revision == _scene.Revision && cancellation.IsCancellationRequested)
                _resultStatus = "Расчёт отменён";
            _pending = null;
            _calculate.Content = "Рассчитать";
            _calculate.IsEnabled = true;
            _calculationPhase.Text = "";
            _calculationProgress.IsVisible = false;
            _calculationProgress.IsIndeterminate = false;
            Refresh();
        }
    }

    private void CancelCalculation()
    {
        if (_pending is not { IsCancellationRequested: false } cancellation)
            return;

        cancellation.Cancel();
        _calculate.IsEnabled = false;
        _calculationPhase.Text = "Отмена…";
    }

    private void SceneChanged()
    {
        UpdateProjectTitle();
        CancelCalculation();
        _resultStatus = "Сцена изменена · запустите расчёт";
        if (EditsMaterials)
            RefreshMaterials();
        Refresh();
    }

    private void Refresh()
    {
        foreach (var control in _roomDependentControls)
            control.IsEnabled = _scene.RoomOrNull is not null;
        _calculate.IsEnabled = _scene.RoomOrNull is not null && (_pending is null || !_pending.IsCancellationRequested);
        IlluminanceMap.Show(_scene.ResultGrid, _scene.CalculationResult);
        RefreshMapDetails();
        _status.Text = _resultStatus;
        RefreshUndo();
        RefreshSurfaceFields();
        RefreshPlacementFields(_orbit.PlacementPreview);
        _remove.IsEnabled = Selected >= 0;
        _selection.Text = Selected < 0
            ? $"Светильников: {Lights.Count}"
            : $"Светильник {Selected + 1}  ·  X {Lights[Selected].Position.X:F2} м  ·  Y {Lights[Selected].Position.Y:F2} м";
        _plan.InvalidateVisual();
        _orbit.InvalidateVisual();
    }

    private static StackPanel ToolGroup(params Control[] controls)
    {
        var tools = new StackPanel { Spacing = 10, Margin = new Thickness(0, 8, 8, 8) };
        foreach (var control in controls)
            tools.Children.Add(control);

        return tools;
    }

    private static TextBlock Label(string title, double size, IBrush color, FontWeight weight = FontWeight.Normal) =>
        new() { Text = title, FontSize = size, Foreground = color, FontWeight = weight };

}
