using Avalonia;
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
    private static readonly string[] GeometryTools = ["Править вершины", "Проём", "Перегородка", "Препятствие"];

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

                var mode = window.GetVisualDescendants().OfType<TabControl>().Single(tab => tab.Name == "WorkMode");
                Assert.That(((TabItem)mode.SelectedItem!).Header, Is.EqualTo("Геометрия"));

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
                Assert.That(((TabItem)mode.SelectedItem!).Content, Is.TypeOf<ScrollViewer>());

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
                var lightsTab = (TabItem)mode.Items[1]!;
                Click(lightsTab.TranslatePoint(new Point(lightsTab.Bounds.Width / 2, lightsTab.Bounds.Height / 2), window)!.Value);
                window.UpdateLayout();
                Assert.That(((TabItem)mode.SelectedItem!).Header, Is.EqualTo("Светильники"));
                Assert.That(FindTool("Новый контур"), Is.Null);
                Assert.That(Tool("Добавить…").IsEffectivelyVisible, Is.True);
                Assert.That(Tool("Рассчитать").IsEffectivelyVisible, Is.True);
                var pane = layout.Children.OfType<Border>().Single(border => border.Name == "LuminairePropertiesPane");
                var fullWidth = plan.Bounds.Width;
                Assert.That(pane.IsVisible, Is.False);
                var marker = plan.TranslatePoint(plan.Marker(light), window)!.Value;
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
