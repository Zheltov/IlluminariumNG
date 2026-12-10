using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless;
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

                var mode = Control<TabControl>("WorkMode");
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
                var viewport = window.GetVisualDescendants().OfType<TabControl>().Single(tab => tab != mode);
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
