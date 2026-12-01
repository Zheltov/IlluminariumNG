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

public class EditorMenuTests
{
    private static readonly string[] MenuHeaders = ["Файл", "Правка", "Каталог…"];
    private static readonly string[] FileMenuHeaders = ["Открыть…", "Сохранить", "Сохранить как…"];

    [Test]
    public async Task TopMenuProvidesProjectCommandsAndRespectsKeyboardUndo()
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
                var layout = (Grid)window.Content!;
                async Task WaitForEditor()
                {
                    while (!layout.IsEnabled)
                        await Task.Delay(5, timeout.Token);
                }

                await WaitForEditor();
                var menu = layout.Children.OfType<Menu>().Single();
                var groups = menu.Items.Cast<MenuItem>().ToArray();
                Assert.That(groups.Select(item => item.Header), Is.EqualTo(MenuHeaders));
                Assert.That(Grid.GetRow(menu), Is.Zero);
                var file = groups[0].Items.Cast<MenuItem>().ToArray();
                Assert.That(file.Select(item => item.Header),
                    Is.EqualTo(FileMenuHeaders));
                var undo = groups[1].Items.Cast<MenuItem>().Single();
                Assert.That(undo.Header, Is.EqualTo("Отменить правку"));
                Assert.That(undo.IsEnabled, Is.False);
                Assert.That(layout.RowDefinitions[2].Height.IsStar, Is.True);
                Assert.That(layout.Children.Single(child => Grid.GetRow(child) == 2)
                    .GetVisualDescendants().OfType<SceneView>().Count(), Is.EqualTo(1));

                var setHeight = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, "Задать высоту"));
                var input = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.IsEffectivelyVisible);
                var originalHeight = window.Room.Height;
                input.Text = "3";
                setHeight.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(undo.IsEnabled, Is.True);
                var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
                void PressUndo(InputElement target)
                {
                    target.RaiseEvent(new KeyEventArgs
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.Z,
                        KeyModifiers = modifier
                    });
                }

                PressUndo(input);
                Assert.That(window.Room.Height, Is.EqualTo(3));
                PressUndo(window);
                Assert.That(window.Room.Height, Is.EqualTo(originalHeight));
                Assert.That(undo.IsEnabled, Is.False);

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
