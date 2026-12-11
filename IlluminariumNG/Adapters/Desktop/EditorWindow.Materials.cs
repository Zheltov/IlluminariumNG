using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using IlluminariumNG.Application;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class EditorWindow
{
    private readonly MaterialsViewModel _materials;
    private readonly MaterialCatalogViewModel? _materialCatalog;
    private readonly ComboBox _materialSurfaces = new() { Name = "MaterialSurfaces", PlaceholderText = "Выберите поверхность" };
    private readonly ComboBox _materialAssignment = new() { Name = "MaterialAssignment", IsEnabled = false };
    private readonly Button _pickMaterial = new() { Name = "OpenMaterialCatalog", Content = "Выбрать из каталога…", IsEnabled = false };
    private readonly Button _assignMaterial = new() { Name = "AssignMaterial", Content = "Назначить", IsEnabled = false };
    private readonly TextBox _materialSearch = new() { Name = "MaterialSamplesSearch", PlaceholderText = "Поиск материала" };
    private readonly ListBox _materialSamples = new() { Name = "MaterialSamples", Height = 180, Focusable = true };
    private readonly TextBlock _materialCatalogError = new() { Name = "MaterialCatalogError", TextWrapping = TextWrapping.Wrap };
    private int _materialLoadGeneration;
    private int _materialDragGeneration;
    private MaterialDrag? _activeMaterialDrag;
    private PointerPressedEventArgs? _samplePress;
    private CatalogMaterial? _pressedSample;
    private Point _samplePressPoint;
    internal static readonly DataFormat<MaterialDrag> MaterialDragFormat = DataFormat.CreateInProcessFormat<MaterialDrag>("IlluminariumNG.Material");
    internal sealed record MaterialDrag(EditorWindow Owner, int Generation, CatalogMaterial Sample, string Token);
    internal Func<PointerPressedEventArgs, IDataTransfer, Task<DragDropEffects>> StartMaterialDrag { get; set; } =
        (args, data) => DragDrop.DoDragDropAsync(args, data, DragDropEffects.Copy);
    private bool _refreshingMaterials;

    internal bool EditsMaterials => _workMode.ActiveMode == EditorWorkMode.Materials;
    internal Guid? SelectedMaterialSurface => EditsMaterials ? _materials.SelectedSurface : null;

    private StackPanel BuildMaterialTools()
    {
        _pickMaterial.IsVisible = _materialCatalog is not null;
        _materialSamples.ItemTemplate = new FuncDataTemplate<CatalogMaterial>((entry, _) => SampleView(entry));
        _materialSamples.AddHandler(PointerMovedEvent, MaterialSampleMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        _materialSamples.AddHandler(PointerReleasedEvent, (_, _) => _samplePress = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        _materialSearch.TextChanged += (_, _) => RefreshMaterialSamples();
        _pickMaterial.Click += async (_, _) => await RunFileAction(PickCatalogMaterial);

        _materialSurfaces.SelectionChanged += (_, _) =>
        {
            if (_refreshingMaterials)
                return;
            SelectMaterialSurface((_materialSurfaces.SelectedItem as SurfaceChoice)?.Id);
        };
        _materialAssignment.SelectionChanged += (_, _) =>
            _assignMaterial.IsEnabled = _materials.SelectedSurface is not null &&
                _materialAssignment.SelectedItem is MaterialChoice choice && choice.Id != _materials.AssignedMaterial;
        _assignMaterial.Click += (_, _) =>
        {
            if (_materialAssignment.SelectedItem is not MaterialChoice choice)
                return;
            var revision = _scene.Revision;
            if (!_materials.TryAssign(choice.Id, out var error))
                _status.Text = error;
            else if (revision != _scene.Revision)
                SceneChanged();
        };

        _materialSurfaces.HorizontalAlignment = _materialAssignment.HorizontalAlignment = HorizontalAlignment.Stretch;

        return ToolGroup(Label("Поверхность", 14, Brushes.White, FontWeight.SemiBold),
            _materialSurfaces, _materialAssignment, _pickMaterial, _assignMaterial,
            Label("Каталог", 14, Brushes.White, FontWeight.SemiBold), _materialSearch, _materialSamples, _materialCatalogError);
    }

    private StackPanel SampleView(CatalogMaterial? entry)
    {
        var view = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = entry?.Name },
                new TextBlock { Text = entry is null ? null : MaterialCatalogWindow.FormatRgb(entry.Reflectance), Opacity = 0.75 }
            }
        };
        view.PointerPressed += (_, args) =>
        {
            if (entry is null || !args.GetCurrentPoint(view).Properties.IsLeftButtonPressed)
                return;
            _samplePress = args;
            _pressedSample = entry;
            _samplePressPoint = args.GetPosition(_materialSamples);
        };
        return view;
    }

    private async void MaterialSampleMoved(object? sender, PointerEventArgs args)
    {
        if (_pressedSample is not { } entry || _samplePress is not { } initial ||
            !args.GetCurrentPoint(_materialSamples).Properties.IsLeftButtonPressed ||
            Point.Distance(_samplePressPoint, args.GetPosition(_materialSamples)) < 4)
        {
            return;
        }

        _samplePress = null;
        var drag = CreateMaterialDrag(entry);
        var data = new DataTransfer();
        var item = DataTransferItem.Create(MaterialDragFormat, drag);
        item.Set(DataFormat.Text, drag.Token);
        data.Add(item);
        _activeMaterialDrag = drag;
        try
        {
            await StartMaterialDrag(initial, data);
        }
        finally
        {
            if (ReferenceEquals(_activeMaterialDrag, drag))
                _activeMaterialDrag = null;
            _orbit.ClearMaterialDragTarget();
        }
    }

    internal MaterialDrag CreateMaterialDrag(CatalogMaterial sample) => new(this, _materialDragGeneration, sample, Guid.NewGuid().ToString());

    internal MaterialDrag? ResolveMaterialDrag(IDataTransfer data) => data.TryGetValue(MaterialDragFormat) ??
        (_activeMaterialDrag is { } active && data.TryGetText() == active.Token ? active : null);

    internal bool AcceptsMaterialDrag(MaterialDrag? drag) => drag is not null &&
        ReferenceEquals(drag.Owner, this) && drag.Generation == _materialDragGeneration && EditsMaterials && _viewport.SelectedIndex == 1;

    internal bool DropMaterial(MaterialDrag? drag, Guid? target)
    {
        if (!AcceptsMaterialDrag(drag) || target is not { } surface)
            return false;
        var revision = _scene.Revision;
        if (!_materials.TryImportAndAssign(surface, drag!.Sample, out var error))
        {
            _status.Text = error;
            return false;
        }

        if (revision != _scene.Revision)
            SceneChanged();
        SelectMaterialSurface(surface);
        return true;
    }

    private void CancelMaterialDrag()
    {
        _materialDragGeneration++;
        _orbit.ClearMaterialDragTarget();
    }

    private void RefreshMaterialSamples() =>
        _materialSamples.ItemsSource = _materialCatalog?.Matches(_materialSearch.Text ?? "") ?? [];

    private async Task LoadMaterialSamples()
    {
        if (_materialCatalog is not { } catalog)
            return;
        var generation = ++_materialLoadGeneration;
        try
        {
            await catalog.Load();
            if (generation == _materialLoadGeneration && EditsMaterials)
            {
                _materialCatalogError.Text = "";
                RefreshMaterialSamples();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException)
        {
            if (generation == _materialLoadGeneration && EditsMaterials)
                _materialCatalogError.Text = error.Message;
        }
    }

    internal void SelectMaterialSurface(Guid? surface)
    {
        var choice = _materialSurfaces.Items.OfType<SurfaceChoice>().FirstOrDefault(item => item.Id == surface);
        if (_materials.SelectedSurface == choice?.Id)
            return;

        _materials.SelectSurface(choice?.Id);
        _materialSurfaces.SelectedItem = choice;
        SynchronizeMaterialAssignment();
        _orbit.InvalidateVisual();
    }

    private void RefreshMaterials()
    {
        _refreshingMaterials = true;
        try
        {
            var repeatedNames = _materials.Materials.GroupBy(material => material.Name)
                .Where(group => group.Skip(1).Any()).Select(group => group.Key).ToHashSet();
            var choices = _materials.Materials.Select(material => new MaterialChoice(material.Id,
                repeatedNames.Contains(material.Name)
                    ? $"{material.Name} · {MaterialCatalogWindow.FormatRgb(material.Reflectance)}"
                    : material.Name)).ToArray();
            var names = choices.ToDictionary(choice => choice.Id!.Value, choice => choice.Label);
            var surfaces = _materials.Surfaces().Select(surface => new SurfaceChoice(surface.Id, surface.Name,
                surface.Material is { } id ? names[id] : "Без материала")).ToArray();

            _materialAssignment.ItemsSource = new[] { new MaterialChoice(null, "Без материала") }.Concat(choices).ToArray();
            _materialSurfaces.ItemsSource = surfaces;
            var selected = surfaces.FirstOrDefault(surface => surface.Id == _materials.SelectedSurface);
            _materials.SelectSurface(selected?.Id);
            _materialSurfaces.SelectedItem = selected;
            SynchronizeMaterialAssignment();
        }
        finally
        {
            _refreshingMaterials = false;
        }
    }

    private async Task PickCatalogMaterial()
    {
        if (_materialCatalog is not { } catalog || _materials.SelectedSurface is null)
            return;
        await catalog.Load();
        var entry = await new MaterialCatalogWindow(catalog, selecting: true).ShowDialog<CatalogMaterial?>(this);
        if (entry is null)
            return;

        var revision = _scene.Revision;
        if (!_materials.TryImport(entry, out var id, out var error))
        {
            _status.Text = error;
            return;
        }

        if (_scene.Revision != revision)
            SceneChanged();
        _materialAssignment.SelectedItem = _materialAssignment.Items.OfType<MaterialChoice>()
            .Single(choice => choice.Id == id);
    }

    private MenuItem MaterialCatalogMenuItem()
    {
        var item = new MenuItem { Name = "ManageMaterialCatalog", Header = "Каталог материалов…" };
        item.Click += async (_, _) => await RunFileAction(async () =>
        {
            if (_materialCatalog is not { } catalog)
                return;
            await catalog.Load();
            await new MaterialCatalogWindow(catalog, selecting: false).ShowDialog(this);
            if (EditsMaterials)
                await LoadMaterialSamples();
        });
        return item;
    }

    private void SynchronizeMaterialAssignment()
    {
        _pickMaterial.IsEnabled = _materialAssignment.IsEnabled = _materials.SelectedSurface is not null;
        _materialAssignment.SelectedItem = _materialAssignment.IsEnabled
            ? _materialAssignment.Items.OfType<MaterialChoice>().FirstOrDefault(choice => choice.Id == _materials.AssignedMaterial)
            : null;
        _assignMaterial.IsEnabled = false;
    }

    private sealed record MaterialChoice(Guid? Id, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record SurfaceChoice(Guid Id, string Name, string Material)
    {
        public override string ToString() => $"{Name} · {Material}";
    }
}
