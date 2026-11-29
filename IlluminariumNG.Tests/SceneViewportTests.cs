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
                Assert.That(tabs.Select(tab => tab.Header), Is.EqualTo(new[] { "Вид сверху", "3D" }));
                Assert.That(viewport.SelectedIndex, Is.Zero);

                SceneView ActiveView() => viewport.GetVisualDescendants().OfType<SceneView>().Single();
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

                void RunTool(string label) => window.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                var plan = ActiveView();
                var light = window.Lights[0];
                Assert.That(plan.Bounds.Width, Is.GreaterThan(window.Bounds.Width / 2));
                Click(plan.TranslatePoint(plan.Marker(light), window)!.Value);
                Assert.That(window.Selected, Is.Zero);
                var unzoomed = plan.Marker(light);
                window.MouseWheel(plan.TranslatePoint(unzoomed, window)!.Value, new Vector(0, 1), RawInputModifiers.None);
                var zoomed = plan.Marker(light);
                Assert.That(zoomed, Is.Not.EqualTo(unzoomed));

                SelectTab(1);
                Assert.That(window.Selected, Is.Zero);
                var orbit = ActiveView();
                Assert.That(orbit, Is.Not.SameAs(plan));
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

                while (window.Lights.Count > 0)
                {
                    window.Select(0);
                    RunTool("Удалить");
                }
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

                foreach (var tool in new[] { "Править вершины", "Проём", "Перегородка", "Препятствие" })
                {
                    SelectTab(1);
                    RunTool(tool);
                    window.UpdateLayout();
                    Assert.That(ActiveView(), Is.SameAs(plan), tool);
                }
                return true;
            }
            finally
            {
                window.Hide();
            }
        }, timeout.Token);
    }
}
