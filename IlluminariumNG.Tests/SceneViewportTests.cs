using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using IlluminariumNG.Adapters.Desktop;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class SceneViewportTests
{
    private static readonly string[] ViewHeaders = ["Вид сверху", "3D"];
    private static readonly string[] ModeNames = ["Геометрия", "Светильники", "Расчёт", "Материалы"];
    private static readonly string[] GeometryTools = ["Новый контур", "Править вершины", "Проём", "Перегородка", "Препятствие"];
    internal static readonly double HorizonDrag = -Math.Atan2(0.52, 0.8) / 0.013;
    private static readonly int[] ViewIndices = [0, 1];

    internal static void ClickMode(Window window, ListBox selector, int index)
    {
        var item = (ListBoxItem)selector.Items[index]!;
        var point = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.UpdateLayout();
        Assert.That(selector.SelectedIndex, Is.EqualTo(index));
    }

    internal static ToggleButton CameraButton(Window window, string label) =>
        window.GetVisualDescendants().OfType<ToggleButton>().Single(button => Equals(button.Content, label));

    internal static void ChooseCameraTool(Window window, string label)
    {
        var button = CameraButton(window, label);
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Assert.That(button.IsChecked, Is.True);
    }

    [Test]
    public async Task SwitchingViewportKeepsSelectionCamerasAndDraft()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(async () =>
        {
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
            window.Show();
            try
            {
                var layout = (Grid)window.Content!;
                while (!layout.IsEnabled)
                    await Task.Delay(5, timeout.Token);

                var viewport = layout.GetVisualDescendants().OfType<TabControl>().Single();
                var tabs = viewport.Items.Cast<TabItem>().ToArray();
                Assert.That(tabs.Select(tab => tab.Header), Is.EqualTo(ViewHeaders));
                Assert.That(viewport.SelectedIndex, Is.Zero);
                Assert.That(CameraButton(window, "Выбор").IsChecked, Is.True);
                Assert.That(CameraButton(window, "Орбита").IsEnabled, Is.False);
                ChooseCameraTool(window, "Панорама");
                SelectTab(1);
                Assert.That(CameraButton(window, "Орбита").IsEnabled, Is.True);
                Assert.That(CameraButton(window, "Панорама").IsChecked, Is.True);
                SelectTab(0);
                Assert.That(CameraButton(window, "Панорама").IsChecked, Is.True);
                Assert.That(CameraButton(window, "Выбор").IsChecked, Is.False);
                ChooseCameraTool(window, "Выбор");

                SceneView ActiveView()
                {
                    return viewport.GetVisualDescendants().OfType<SceneView>().Single();
                }

                void Click(Point point)
                {
                    window.MouseDown(point, MouseButton.Left);
                    window.MouseUp(point, MouseButton.Left);
                }

                void SelectTab(int index)
                {
                    var tab = tabs[index];
                    Click(tab.TranslatePoint(new Point(tab.Bounds.Width / 2, tab.Bounds.Height / 2), window)!.Value);
                    window.UpdateLayout();
                    Assert.That(viewport.SelectedIndex, Is.EqualTo(index));
                }

                var mode = window.GetVisualDescendants().OfType<ListBox>().Single(list => list.Name == "WorkMode");
                var command = window.GetPlatformSettings()!.HotkeyConfiguration.CommandModifiers;
                var toggle = command.HasFlag(KeyModifiers.Meta) ? RawInputModifiers.Meta : RawInputModifiers.Control;
                Assert.That(AutomationProperties.GetName((ListBoxItem)mode.SelectedItem!), Is.EqualTo("Геометрия"));
                Assert.That(mode.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName),
                    Is.EqualTo(ModeNames));

                void Press(Key key, PhysicalKey physicalKey, RawInputModifiers modifiers = RawInputModifiers.None)
                {
                    window.KeyPress(key, modifiers, physicalKey, null);
                    window.KeyRelease(key, modifiers, physicalKey, null);
                    window.UpdateLayout();
                }

                var firstTool = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, "Новый контур"));
                Assert.That(firstTool.Focus(), Is.True);
                Press(Key.Tab, PhysicalKey.Tab, RawInputModifiers.Shift);
                Assert.That(mode.IsKeyboardFocusWithin, Is.True);
                Press(Key.Tab, PhysicalKey.Tab, RawInputModifiers.Shift);
                Assert.That(mode.IsKeyboardFocusWithin, Is.False);
                Press(Key.Tab, PhysicalKey.Tab);
                Assert.That(mode.IsKeyboardFocusWithin, Is.True);
                Press(Key.Up, PhysicalKey.ArrowUp);
                Assert.That(mode.SelectedIndex, Is.Zero);
                Press(Key.Down, PhysicalKey.ArrowDown);
                Assert.That(mode.SelectedIndex, Is.EqualTo(1));
                Assert.That(mode.IsKeyboardFocusWithin, Is.True);
                Press(Key.Tab, PhysicalKey.Tab);
                Assert.That(window.FocusManager?.GetFocusedElement(), Is.SameAs(window.GetVisualDescendants()
                    .OfType<Button>().Single(button => Equals(button.Content, "Добавить…"))));
                Press(Key.Tab, PhysicalKey.Tab, RawInputModifiers.Shift);
                Assert.That(mode.IsKeyboardFocusWithin, Is.True);
                Press(Key.Down, PhysicalKey.ArrowDown);
                Press(Key.Down, PhysicalKey.ArrowDown);
                Press(Key.Down, PhysicalKey.ArrowDown);
                Assert.That(mode.SelectedIndex, Is.EqualTo(3));
                Assert.That(mode.IsKeyboardFocusWithin, Is.True);
                Press(Key.Up, PhysicalKey.ArrowUp);
                Assert.That(mode.SelectedIndex, Is.EqualTo(2));
                mode.SelectedIndex = 0;
                window.UpdateLayout();

                Button? FindTool(string label)
                {
                    return window.GetVisualDescendants().OfType<Button>()
                    .SingleOrDefault(button => Equals(button.Content, label));
                }

                Button Tool(string label)
                {
                    return FindTool(label)!;
                }

                var toolsPane = layout.Children.OfType<Border>().Single(border => border.Name == "ToolsPane");
                var scenePanel = layout.Children.OfType<DockPanel>().Single(panel => panel.Children.Contains(viewport));
                Assert.That(toolsPane.Bounds.Right, Is.LessThan(scenePanel.Bounds.Left));
                Assert.That(toolsPane.Bounds.Bottom, Is.EqualTo(scenePanel.Bounds.Bottom).Within(1));
                Assert.That(toolsPane.GetVisualDescendants().OfType<ScrollViewer>().Any(scroll => scroll.Name == "WorkModeTools"), Is.True);

                void RunTool(string label)
                {
                    Tool(label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }

                var plan = ActiveView();
                var light = window.Lights[0];
                Assert.That(plan.Bounds.Width, Is.GreaterThan(window.Bounds.Width / 2));
                Assert.That(Tool("Новый контур").IsEffectivelyVisible, Is.True);
                Assert.That(FindTool("Добавить…"), Is.Null);
                var geometryMarker = plan.TranslatePoint(plan.Marker(light), window)!.Value;
                var dragEnd = geometryMarker + new Vector(45, 15);
                window.MouseDown(geometryMarker, MouseButton.Left);
                window.MouseMove(dragEnd, RawInputModifiers.LeftMouseButton);
                window.MouseUp(dragEnd, MouseButton.Left);
                Assert.That(window.Selected, Is.EqualTo(-1));
                Assert.That(window.Lights[0], Is.SameAs(light));
                var lightsTab = (ListBoxItem)mode.Items[1]!;
                Click(lightsTab.TranslatePoint(new Point(lightsTab.Bounds.Width / 2, lightsTab.Bounds.Height / 2), window)!.Value);
                window.UpdateLayout();
                Assert.That(AutomationProperties.GetName((ListBoxItem)mode.SelectedItem!), Is.EqualTo("Светильники"));
                Assert.That(FindTool("Новый контур"), Is.Null);
                Assert.That(Tool("Добавить…").IsEffectivelyVisible, Is.True);
                Assert.That(Tool("Рассчитать").IsEffectivelyVisible, Is.True);
                var pane = layout.Children.OfType<Border>().Single(border => border.Name == "LuminairePropertiesPane");
                var fullWidth = plan.Bounds.Width;
                Assert.That(pane.IsVisible, Is.False);
                var marker = plan.TranslatePoint(plan.Marker(light), window)!.Value;
                var originalPosition = light.Position;
                var destination = marker + new Vector(45, 0);
                var spanBeforeGesture = Point.Distance(plan.Project(0, 0), plan.Project(window.Room.Width, 0));
                window.MouseDown(marker, MouseButton.Left);
                window.MouseWheel(marker, new Vector(0, 1), RawInputModifiers.LeftMouseButton);
                Assert.That(Point.Distance(plan.Project(0, 0), plan.Project(window.Room.Width, 0)),
                    Is.EqualTo(spanBeforeGesture).Within(0.01));
                window.UpdateLayout();
                Assert.That(pane.IsVisible, Is.False);
                Assert.That(plan.Bounds.Width, Is.EqualTo(fullWidth));
                window.MouseMove(destination, RawInputModifiers.LeftMouseButton);
                window.MouseUp(destination, MouseButton.Left);
                window.UpdateLayout();
                Assert.That(window.Lights[0].Position.X, Is.GreaterThan(light.Position.X));
                Assert.That(window.Lights[0].Position.Y, Is.EqualTo(light.Position.Y));
                Assert.That(pane.IsVisible, Is.True);
                Assert.That(pane.Bounds.Left, Is.GreaterThan(scenePanel.Bounds.Right));
                Assert.That(pane.GetVisualDescendants().OfType<TextBlock>()
                    .Any(text => text.Text == "Светильник 1"), Is.True);
                Assert.That(plan.Bounds.Width, Is.LessThan(fullWidth));
                light = window.Lights[0];
                Assert.That(window.Selected, Is.Zero);
                ClickMode(window, mode, 1);
                var lightMode = (ListBoxItem)mode.SelectedItem!;
                var lightModePoint = lightMode.TranslatePoint(new Point(20, lightMode.Bounds.Height / 2), window)!.Value;
                window.MouseDown(lightModePoint, MouseButton.Left, toggle);
                window.MouseUp(lightModePoint, MouseButton.Left, toggle);
                Assert.That(mode.SelectedItems, Has.Count.EqualTo(1));
                Assert.That(mode.SelectedItem, Is.SameAs(lightMode));
                Assert.That(window.Selected, Is.Zero);
                Assert.That(pane.IsVisible, Is.True);

                marker = plan.TranslatePoint(plan.Marker(light), window)!.Value;
                window.MouseDown(marker, MouseButton.Left);
                window.MouseMove(marker + new Vector(35, 0), RawInputModifiers.LeftMouseButton);
                var positionBeforeModeChange = window.Lights[0].Position;
                Assert.That(positionBeforeModeChange, Is.Not.EqualTo(light.Position));
                mode.SelectedIndex = 0;
                window.MouseUp(marker + new Vector(65, 0), MouseButton.Left);
                Assert.That(window.Selected, Is.EqualTo(-1));
                Assert.That(window.Lights[0].Position, Is.EqualTo(positionBeforeModeChange));
                var editMenu = (MenuItem)layout.Children.OfType<Menu>().Single().Items[1]!;
                var undoMove = editMenu.Items.OfType<MenuItem>().Single();
                undoMove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(window.Lights[0].Position, Is.EqualTo(light.Position));
                undoMove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(window.Lights[0].Position, Is.EqualTo(originalPosition));
                Assert.That(undoMove.IsEnabled, Is.False);
                light = window.Lights[0];
                ClickMode(window, mode, 1);
                Click(plan.TranslatePoint(plan.Marker(light), window)!.Value);
                var unzoomed = plan.Marker(light);
                window.MouseWheel(plan.TranslatePoint(unzoomed, window)!.Value, new Vector(0, 1), RawInputModifiers.None);
                var zoomed = plan.Marker(light);
                Assert.That(zoomed, Is.Not.EqualTo(unzoomed));

                SelectTab(1);
                Assert.That(window.Selected, Is.Zero);
                var orbit = ActiveView();
                Assert.That(orbit, Is.Not.SameAs(plan));
                Assert.That(pane.IsVisible, Is.True);
                ChooseCameraTool(window, "Орбита");
                var beforeRotation = orbit.Marker(light);
                var start = orbit.TranslatePoint(new Point(20, 35), window)!.Value;
                var finish = start + new Vector(90, 0);
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(finish, RawInputModifiers.LeftMouseButton);
                window.MouseUp(finish, MouseButton.Left);
                var rotated = orbit.Marker(light);
                Assert.That(rotated, Is.Not.EqualTo(beforeRotation));
                window.MouseWheel(orbit.TranslatePoint(rotated, window)!.Value, new Vector(0, -1), RawInputModifiers.None);
                var orbitZoomed = orbit.Marker(light);
                Assert.That(orbitZoomed, Is.Not.EqualTo(rotated));

                SelectTab(0);
                Assert.That(ActiveView(), Is.SameAs(plan));
                Assert.That(CameraButton(window, "Выбор").IsChecked, Is.True);
                Assert.That(plan.Marker(light), Is.EqualTo(zoomed));
                SelectTab(1);
                Assert.That(ActiveView(), Is.SameAs(orbit));
                Assert.That(orbit.Marker(light), Is.EqualTo(orbitZoomed));
                Assert.That(window.Selected, Is.Zero);

                SelectTab(0);
                Click(plan.TranslatePoint(new Point(12, 12), window)!.Value);
                window.UpdateLayout();
                Assert.That(pane.IsVisible, Is.False);
                Assert.That(plan.Bounds.Width, Is.EqualTo(fullWidth));

                SelectTab(1);
                Click(orbit.TranslatePoint(orbit.Marker(light), window)!.Value);
                window.UpdateLayout();
                Assert.That(window.Selected, Is.Zero);
                Assert.That(pane.IsVisible, Is.True);
                RunTool("Удалить");
                Assert.That(pane.IsVisible, Is.False);

                while (window.Lights.Count > 0)
                {
                    window.Select(0);
                    RunTool("Удалить");
                }

                mode.SelectedIndex = 0;
                window.UpdateLayout();
                Assert.That(viewport.SelectedIndex, Is.EqualTo(1));
                Assert.That(window.Selected, Is.EqualTo(-1));
                RunTool("Новый контур");
                Assert.That(plan.HasDraft, Is.True);
                mode.SelectedIndex = 1;
                mode.SelectedIndex = 0;
                Assert.That(plan.HasDraft, Is.False);
                var menu = layout.Children.OfType<Menu>().Single();
                var undo = ((MenuItem)menu.Items[1]!).Items.Cast<MenuItem>().Single();
                Assert.That(undo.IsEnabled, Is.True, "Committed deletions stay in history");
                RunTool("Новый контур");
                window.UpdateLayout();
                Assert.That(ActiveView(), Is.SameAs(plan));
                var center = plan.TranslatePoint(new Point(plan.Bounds.Width / 2, plan.Bounds.Height / 2), window)!.Value;
                Click(center + new Vector(-95, -65));
                ChooseCameraTool(window, "Панорама");
                var reference = plan.Project(window.Room.MinX, window.Room.MinY);
                window.MouseDown(center + new Vector(-95, -65), MouseButton.Left);
                window.MouseMove(center + new Vector(-70, -50), RawInputModifiers.LeftMouseButton);
                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                window.MouseMove(center + new Vector(40, 40), RawInputModifiers.LeftMouseButton);
                window.MouseUp(center + new Vector(40, 40), MouseButton.Left);
                SelectTab(0);
                Assert.That(Point.Distance(plan.Project(window.Room.MinX, window.Room.MinY), reference + new Vector(25, 15)),
                    Is.LessThan(0.01));
                Assert.That(plan.HasDraft, Is.True);
                ChooseCameraTool(window, "Выбор");
                var activeMode = (ListBoxItem)mode.SelectedItem!;
                var activePoint = activeMode.TranslatePoint(new Point(20, activeMode.Bounds.Height / 2), window)!.Value;
                var projectedCorner = plan.Project(window.Room.MinX, window.Room.MinY);
                Click(activePoint);
                window.MouseDown(activePoint, MouseButton.Left, toggle);
                window.MouseUp(activePoint, MouseButton.Left, toggle);
                Assert.That(mode.SelectedItems, Has.Count.EqualTo(1));
                Assert.That(mode.SelectedItem, Is.SameAs(activeMode));
                Assert.That(plan.HasDraft, Is.True);
                Assert.That(ActiveView(), Is.SameAs(plan));
                Assert.That(plan.Project(window.Room.MinX, window.Room.MinY), Is.EqualTo(projectedCorner));
                Assert.That(undo.IsEnabled, Is.True);
                Click(center + new Vector(95, -65));
                SelectTab(1);
                SelectTab(0);
                Click(center + new Vector(0, 65));
                RunTool("Замкнуть");
                Assert.That(window.Room.Vertices, Has.Count.EqualTo(3));
                Assert.That(plan.HasDraft, Is.False);

                foreach (var tool in GeometryTools)
                {
                    foreach (var viewIndex in ViewIndices)
                    {
                        SelectTab(viewIndex);
                        ChooseCameraTool(window, "Панорама");
                        RunTool(tool);
                        window.UpdateLayout();
                        Assert.That(ActiveView(), Is.SameAs(plan), tool);
                        Assert.That(CameraButton(window, "Выбор").IsChecked, Is.True, tool);
                    }
                }

                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                window.UpdateLayout();
                Assert.That(ActiveView().Bounds.Width, Is.GreaterThan(400));
                Assert.That(ActiveView().Bounds.Height, Is.GreaterThan(250));
                return true;
            }
            finally
            {
                window.Hide();
            }
        }, timeout.Token);
    }

    [Test]
    public async Task FitRequestedBeforeLayoutRunsWhenSceneReceivesItsSize()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(() =>
        {
            var editor = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
            var room = new Room(2, 12);
            editor.ShowProject(new(room, []));
            var scene = new SceneView(editor, false);
            Assert.That(scene.Bounds.Size, Is.EqualTo(default(Size)));
            scene.FitScene();
            var preview = new Window { Width = 420, Height = 300, Content = scene };
            preview.Show();
            try
            {
                preview.UpdateLayout();
                var bottom = scene.Project(0, room.Depth);
                Assert.That(scene.Bounds.Height - bottom.Y, Is.EqualTo(15).Within(1));
                Assert.That(scene.Project(0, 0).Y, Is.EqualTo(15).Within(1));
                return true;
            }
            finally
            {
                preview.Hide();
            }
        }, timeout.Token);
    }

    [TestCase(0)]
    [TestCase(1)]
    public async Task NavigationPreservesProjectAndFitsActiveView(int viewIndex)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(async () =>
        {
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new LuminaireManipulatorTests.EmptyCatalog()));
            var room = new Room([new(0, 0), new(28, 0), new(28, 4), new(0, 4)], 9);
            var light = window.Lights[0] with { Position = new System.Numerics.Vector2(65, 2) };
            window.ShowProject(new(room, [light]));
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.Show();
            try
            {
                while (!((Grid)window.Content!).IsEnabled)
                    await Task.Delay(5, timeout.Token);

                var viewport = window.GetVisualDescendants().OfType<TabControl>().Single();
                var selector = window.GetVisualDescendants().OfType<ListBox>().Single(list => list.Name == "WorkMode");
                ClickMode(window, selector, 1);
                window.Select(0);
                viewport.SelectedIndex = 1 - viewIndex;
                window.UpdateLayout();
                var inactive = MaterialSurfaceSelectionTests.ActiveView(window);
                var inactiveMarker = inactive.Marker(light);
                viewport.SelectedIndex = viewIndex;
                window.UpdateLayout();
                var view = MaterialSurfaceSelectionTests.ActiveView(window);
                var start = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), window)!.Value;
                var panned = new Vector(-38, 24);

                void Move(Vector delta)
                {
                    window.MouseMove(start + delta, RawInputModifiers.LeftMouseButton);
                }

                void Drag(Vector delta)
                {
                    window.MouseDown(start, MouseButton.Left);
                    Move(delta);
                    window.MouseUp(start + delta, MouseButton.Left);
                }

                void Magnify(double delta)
                {
                    using var pointer = new Pointer(10, PointerType.Mouse, true);
                    view.RaiseEvent(new PointerDeltaEventArgs(InputElement.PointerTouchPadGestureMagnifyEvent,
                        view, pointer, window, start, 0, new PointerPointProperties(), KeyModifiers.None,
                        new Vector(delta, delta)));
                }

                void Wheel(double delta)
                {
                    window.MouseWheel(start, new Vector(0, delta), RawInputModifiers.None);
                }

                double Span()
                {
                    return Point.Distance(view.Project(0, 0), view.Project(room.Width, 0));
                }

                if (viewIndex == 1)
                {
                    ChooseCameraTool(window, "Орбита");
                    var column = view.Project(0, 0, 1) - view.Project(0, 0);
                    Drag(new Vector(31, 0));
                    Assert.That((view.Project(0, 0, 1) - view.Project(0, 0)).Y, Is.EqualTo(column.Y).Within(0.01));
                    var across = view.Project(6, 3).X - view.Project(0, 0).X;
                    Drag(new Vector(0, 150));
                    Assert.That(view.Project(6, 3).X - view.Project(0, 0).X, Is.EqualTo(across).Within(0.01));
                    Assert.That((view.Project(0, 0, 1) - view.Project(0, 0)).Y, Is.GreaterThan(column.Y));
                    var upper = view.Project(6, 3);
                    Drag(new Vector(0, 150));
                    Assert.That(view.Project(6, 3), Is.EqualTo(upper));
                    Drag(new Vector(0, -300));
                    var lower = view.Project(6, 3);
                    Drag(new Vector(0, -300));
                    Assert.That(view.Project(6, 3), Is.EqualTo(lower));
                    Assert.That(lower, Is.Not.EqualTo(upper));
                }

                ChooseCameraTool(window, "Панорама");
                var before = view.Marker(light);
                var initialSpan = Span();
                window.MouseDown(start, MouseButton.Left);
                Move(panned);
                Assert.That(Point.Distance(view.Marker(light), before + panned), Is.LessThan(0.01));
                Wheel(5);
                Magnify(0.5);
                Assert.That(Span(), Is.EqualTo(initialSpan).Within(0.01));
                view.StopInteraction();
                Move(-panned);
                window.MouseUp(start - panned, MouseButton.Left);
                Assert.That(Point.Distance(view.Marker(light), before + panned), Is.LessThan(0.01));
                Drag(-panned);
                Assert.That(Point.Distance(view.Marker(light), before), Is.LessThan(0.01));

                Wheel(1);
                Assert.That(Span(), Is.GreaterThan(initialSpan));
                Wheel(-1);
                Assert.That(Span(), Is.EqualTo(initialSpan).Within(0.01));
                Magnify(0.2);
                Assert.That(Span(), Is.EqualTo(initialSpan * 1.2).Within(0.01));
                Magnify(-0.2);
                Assert.That(Span(), Is.EqualTo(initialSpan * 0.96).Within(0.01));
                Wheel(1000);
                Magnify(10);
                Assert.That(Span(), Is.EqualTo(initialSpan * 2.5).Within(0.01));
                Wheel(-1000);
                Magnify(-0.5);
                Assert.That(Span(), Is.EqualTo(initialSpan * 0.55).Within(0.01));

                Drag(new Vector(600, -160));
                Assert.That(new Rect(view.Bounds.Size).Contains(view.Marker(light)), Is.False);
                window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Вписать сцену"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                foreach (var point in room.Vertices.SelectMany(vertex => new[]
                    { view.Project(vertex.X, vertex.Y), view.Project(vertex.X, vertex.Y, room.Height) }))
                {
                    Assert.That(new Rect(view.Bounds.Size).Deflate(13).Contains(point), Is.True);
                }

                var marker = view.Marker(light);
                Assert.That(new Rect(view.Bounds.Size).Deflate(23).Contains(marker), Is.True);
                if (viewIndex == 0)
                {
                    var left = view.Project(0, 0).X - 1;
                    Assert.That((left + marker.X + 10) / 2, Is.EqualTo(view.Bounds.Width / 2).Within(1));
                }

                var fittedSpan = Span();
                Assert.That(fittedSpan, Is.LessThan(initialSpan * 0.55));
                Wheel(1);
                Assert.That(Span(), Is.EqualTo(fittedSpan * 1.15).Within(0.01));
                Assert.That(window.ActiveCameraTool, Is.EqualTo(CameraTool.Pan));
                Assert.That(window.Selected, Is.Zero);
                Assert.That(window.Lights[0], Is.EqualTo(light));
                Assert.That(window.Room, Is.SameAs(room));
                var menu = window.GetVisualDescendants().OfType<Menu>().Single();
                Assert.That(((MenuItem)menu.Items[1]!).Items.OfType<MenuItem>().Single().IsEnabled, Is.False);
                viewport.SelectedIndex = 1 - viewIndex;
                window.UpdateLayout();
                Assert.That(inactive.Marker(light), Is.EqualTo(inactiveMarker));
                return true;
            }
            finally
            {
                window.Hide();
            }
        }, timeout.Token);
    }
}
