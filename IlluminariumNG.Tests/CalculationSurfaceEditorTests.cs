using System.Globalization;
using Avalonia;
using Avalonia.Controls;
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

public class CalculationSurfaceEditorTests
{
    [Test]
    public async Task EditorCreatesEditsAndCalculatesBothSurfaceOrientations()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "catalog.db"))));
            window.Show();
            try
            {
                T Control<T>(string name) where T : Control
                {
                    return window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
                }

                void Click(Button button)
                {
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }

                void Field(string name, double value)
                {
                    Control<TextBox>(name).Text = value.ToString(CultureInfo.CurrentCulture);
                }

                async Task Calculate()
                {
                    Click(window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Рассчитать")));
                    while (window.Result is null)
                        await Task.Delay(5, timeout.Token);
                }

                var mode = Control<ListBox>("WorkMode");
                var cancelTool = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, "Отменить инструмент"));
                Assert.That(cancelTool.IsEffectivelyVisible, Is.True);
                mode.SelectedIndex = 2;
                window.UpdateLayout();
                Assert.That(cancelTool.IsEffectivelyVisible, Is.False);
                var list = Control<ComboBox>("CalculationSurfaces");
                var quality = Control<ComboBox>("ReflectionQuality");
                var orientation = Control<ComboBox>("SurfaceOrientation");
                var name = Control<TextBox>("SurfaceName");
                var add = Control<Button>("AddSurface");
                var apply = Control<Button>("ApplySurface");

                Assert.That(list.SelectedIndex, Is.Zero);
                Assert.That(quality.Items.Count, Is.EqualTo(2));
                Assert.That(quality.Items[0], Is.EqualTo("Быстрое"));
                Assert.That(quality.Items[1], Is.EqualTo("Точное"));
                Assert.That(quality.SelectedIndex, Is.Zero);
                var remove = Control<Button>("RemoveSurface");
                Assert.That(add.Content, Is.EqualTo("Создать поверхность"));
                Assert.That(apply.IsVisible, Is.False);
                Assert.That(remove.IsVisible, Is.False);
                name.Text = "Стол";
                Field("SurfaceX", 1);
                Field("SurfaceY", 1);
                Field("SurfaceWidth", 2);
                Field("SurfaceLength", 1);
                Field("SurfaceStep", 0.5);
                Click(add);
                Assert.That(list.SelectedIndex, Is.EqualTo(1));
                Assert.That(apply.IsVisible, Is.True);
                Assert.That(remove.IsVisible, Is.True);
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                while (window.ClientSize.Width > window.MinWidth || window.ClientSize.Height > window.MinHeight)
                    await Task.Delay(5, timeout.Token);
                window.UpdateLayout();
                var tools = Control<ScrollViewer>("WorkModeTools");
                var selectorOrigin = mode.TranslatePoint(default, window);
                var scene = MaterialSurfaceSelectionTests.ActiveView(window);
                var sceneBounds = scene.Bounds;
                var snapGrid = window.GetVisualDescendants().OfType<CheckBox>()
                    .Single(check => Equals(check.Content, "Сетка 0,25 м"));
                var snapOrigin = snapGrid.TranslatePoint(default, window);
                var scrollPoint = tools.TranslatePoint(new Point(20, 20), window)!.Value;
                window.MouseWheel(scrollPoint, new Vector(0, -20), RawInputModifiers.None);
                window.UpdateLayout();
                Assert.That(tools.Offset.Y, Is.GreaterThan(0));
                var removeCenter = remove.TranslatePoint(new Point(remove.Bounds.Width / 2, remove.Bounds.Height / 2), tools);
                Assert.That(new Rect(tools.Bounds.Size).Contains(removeCenter!.Value), Is.True);
                Assert.That(remove.IsEnabled, Is.True);
                Assert.That(mode.TranslatePoint(default, window), Is.EqualTo(selectorOrigin));
                Assert.That(scene.Bounds, Is.EqualTo(sceneBounds));
                Assert.That(snapGrid.TranslatePoint(default, window), Is.EqualTo(snapOrigin));
                var removePoint = tools.TranslatePoint(removeCenter.Value, window)!.Value;
                window.MouseDown(removePoint, MouseButton.Left);
                window.MouseUp(removePoint, MouseButton.Left);
                Assert.That(list.Items, Has.Count.EqualTo(1));
                var editMenu = (MenuItem)window.GetVisualDescendants().OfType<Menu>().Single().Items[1]!;
                var undo = editMenu.Items.OfType<MenuItem>().Single();
                undo.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(list.Items, Has.Count.EqualTo(2));
                SceneViewportTests.ClickMode(window, mode, 0);
                Assert.That(cancelTool.IsEffectivelyVisible, Is.True);
                SceneViewportTests.ClickMode(window, mode, 2);
                Assert.That(tools.Offset.Y, Is.Zero);
                Assert.That(quality.TranslatePoint(default, tools)!.Value.Y, Is.InRange(0, tools.Bounds.Height));
                await Calculate();
                Assert.That(window.ResultGrid!.IsVertical, Is.False);
                Assert.That(window.ResultGrid.Columns, Is.EqualTo(4));
                Assert.That(window.ResultGrid.Origin.Z, Is.EqualTo(Room.WorkHeight));
                quality.SelectedIndex = 1;
                Assert.That(window.Result, Is.Null);
                await Calculate();

                name.Text = "Стена";
                orientation.SelectedIndex = 1;
                Field("SurfaceY", 3);
                Field("SurfaceZ", 0);
                Field("SurfaceStep", 0);
                Click(add);
                Assert.That(list.Items.Count, Is.EqualTo(2));
                Assert.That(window.ResultGrid!.IsVertical, Is.False);

                Field("SurfaceStep", 0.4);
                Click(add);
                Assert.That(list.Items.Count, Is.EqualTo(3));
                Assert.That(window.Result, Is.Null);
                var viewport = window.GetVisualDescendants().OfType<TabControl>().Single();
                viewport.SelectedIndex = 1;
                window.UpdateLayout();
                await Calculate();
                Assert.That(window.ResultGrid!.IsVertical, Is.True);
                Assert.That(window.ResultGrid.Rows, Is.EqualTo(3));
                Assert.That(window.ResultGrid.At(0, 3).Z, Is.EqualTo(1));

                Field("SurfaceLength", 2);
                Click(apply);
                Assert.That(window.Result, Is.Null);
                await Calculate();
                Assert.That(window.ResultGrid!.Rows, Is.EqualTo(5));

                list.SelectedIndex = 1;
                Assert.That(window.Result, Is.Null);
                Assert.That(name.Text, Is.EqualTo("Стол"));
                mode.SelectedIndex = 1;
                Assert.That(cancelTool.IsEffectivelyVisible, Is.True);
                return true;
            }
            finally
            {
                window.Hide();
                directory.Delete(true);
            }
        }, timeout.Token);
    }
}
