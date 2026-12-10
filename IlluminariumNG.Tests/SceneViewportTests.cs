using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using IlluminariumNG.Adapters.Desktop;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Application;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class SceneViewportTests
{
    private static readonly string[] ViewHeaders = ["Вид сверху", "3D"];
    private static readonly string[] ModeNames = ["Геометрия", "Светильники", "Расчёт", "Материалы"];
    private static readonly string[] GeometryTools = ["Править вершины", "Проём", "Перегородка", "Препятствие"];

    internal static void ClickMode(Window window, ListBox selector, int index)
    {
        var item = (ListBoxItem)selector.Items[index]!;
        var point = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.UpdateLayout();
        Assert.That(selector.SelectedIndex, Is.EqualTo(index));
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

                var viewport = layout.Children.OfType<TabControl>().Single();
                var tabs = viewport.Items.Cast<TabItem>().ToArray();
                Assert.That(tabs.Select(tab => tab.Header), Is.EqualTo(ViewHeaders));
                Assert.That(viewport.SelectedIndex, Is.Zero);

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
                Assert.That(toolsPane.Bounds.Right, Is.LessThan(viewport.Bounds.Left));
                Assert.That(toolsPane.Bounds.Bottom, Is.EqualTo(viewport.Bounds.Bottom).Within(1));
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
                window.MouseDown(marker, MouseButton.Left);
                window.UpdateLayout();
                Assert.That(pane.IsVisible, Is.False);
                Assert.That(plan.Bounds.Width, Is.EqualTo(fullWidth));
                window.MouseMove(destination, RawInputModifiers.LeftMouseButton);
                window.MouseUp(destination, MouseButton.Left);
                window.UpdateLayout();
                Assert.That(window.Lights[0].Position.X, Is.GreaterThan(light.Position.X));
                Assert.That(window.Lights[0].Position.Y, Is.EqualTo(light.Position.Y));
                Assert.That(pane.IsVisible, Is.True);
                Assert.That(pane.Bounds.Left, Is.GreaterThan(viewport.Bounds.Right));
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
                    SelectTab(1);
                    RunTool(tool);
                    window.UpdateLayout();
                    Assert.That(ActiveView(), Is.SameAs(plan), tool);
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
}
