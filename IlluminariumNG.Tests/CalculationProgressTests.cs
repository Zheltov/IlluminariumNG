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

public class CalculationProgressTests
{
    [Test]
    public void ReportsEachPercentageOnceIncludingOutsideCells()
    {
        var room = new Room(8, 6);
        var grid = CalculationGrid.WorkPlane(room) with { Origin = new(-4, 0, Room.WorkHeight) };
        var values = new List<int>();
        var result = Illuminance.Calculate(room, [], grid, default, progress: new InlineProgress(values.Add));
        Assert.That(values, Is.EqualTo(Enumerable.Range(0, 101)));
        Assert.That(result[0, 0], Is.NaN);
    }

    [Test]
    public void CancellationStopsProgressBeforeCompletion()
    {
        using var cancellation = new CancellationTokenSource();
        var room = new Room(8, 6);
        var values = new List<int>();
        var progress = new InlineProgress(value =>
        {
            values.Add(value);
            if (value == 35)
                cancellation.Cancel();
        });
        Assert.That(() => Illuminance.Calculate(room, [], CalculationGrid.WorkPlane(room), cancellation.Token, progress: progress),
            Throws.TypeOf<OperationCanceledException>());
        Assert.That(values, Is.EqualTo(Enumerable.Range(0, 36)));
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task EditorCanCancelAtEitherPhaseAndKeepOnlyTheCurrentMap(bool duringPreparation, bool editScene)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var factory = new PausingFactory();
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "catalog.db"))), factory);
            window.Show();
            try
            {
                var button = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Рассчитать"));
                var bar = window.GetVisualDescendants().OfType<ProgressBar>().Single(b => b.Name == "CalculationProgress");
                var phase = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "CalculationPhase");
                void Click(Button control)
                {
                    control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }

                async Task WaitFor(Func<bool> condition)
                {
                    while (!condition())
                        await Task.Delay(5, timeout.Token);
                }

                Click(button);
                await WaitFor(() => window.Result is not null && Equals(button.Content, "Рассчитать"));
                var previous = window.Result;
                IlluminanceCell? selected = null;
                if (!editScene)
                {
                    window.GetVisualDescendants().OfType<ListBox>().Single(list => list.Name == "WorkMode").SelectedIndex = 2;
                    window.UpdateLayout();
                    window.GetVisualDescendants().OfType<ComboBox>().Single(box => box.Name == "IlluminanceComponent").SelectedIndex = 1;
                    var plan = MaterialSurfaceSelectionTests.ActiveView(window);
                    var center = window.ResultGrid!.At(0.5, 0.5);
                    MaterialSurfaceSelectionTests.ClickAt(window, plan, plan.Project(center.X, center.Y));
                    selected = window.IlluminanceMap.SelectedCell;
                    Assert.That(selected, Is.Not.Null);
                }

                factory.Pause = duringPreparation ? Phase.Preparing : Phase.Calculating;
                Click(button);
                Assert.That(bar.IsVisible, Is.True);
                Assert.That(bar.IsIndeterminate, Is.True);
                Assert.That(phase.Text, Is.EqualTo("Подготовка сцены…"));

                if (!duringPreparation)
                    await WaitFor(() => !bar.IsIndeterminate && bar.Value > 0);

                if (!duringPreparation)
                {
                    var viewport = ((Grid)window.Content!).GetVisualDescendants().OfType<TabControl>().Single();
                    viewport.SelectedIndex = 1;
                    Assert.That(viewport.SelectedIndex, Is.EqualTo(1));
                }

                if (editScene)
                {
                    window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "RoomHeight").Text = "3";
                    Click(window.GetVisualDescendants().OfType<Button>()
                        .Single(b => Equals(b.Content, "Задать высоту")));
                }
                else
                {
                    Click(button);
                }

                Assert.That(phase.Text, Is.EqualTo("Отмена…"));
                Assert.That(button.IsEnabled, Is.False);
                await WaitFor(() => Equals(button.Content, "Рассчитать"));
                Assert.That(bar.IsVisible, Is.False);
                Assert.That(window.Result, Is.SameAs(editScene ? null : previous));
                Assert.That(window.IlluminanceMap.SelectedCell, Is.EqualTo(selected));
                Assert.That(window.IlluminanceMap.Component,
                    Is.EqualTo(editScene ? IlluminanceComponent.Total : IlluminanceComponent.Direct));
                Assert.That(phase.Text, Is.Empty);
                var status = editScene ? "Сцена изменена · запустите расчёт" : "Расчёт отменён";
                Assert.That(window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == status), Is.True);

                factory.Pause = Phase.None;
                Click(button);
                await WaitFor(() => window.Result is not null && !ReferenceEquals(window.Result, previous));
                Assert.That(bar.IsVisible, Is.False);
                Assert.That(window.IlluminanceMap.SelectedCell, Is.Null);
                Assert.That(window.IlluminanceMap.Component, Is.EqualTo(IlluminanceComponent.Total));
                return true;
            }
            finally
            {
                window.Hide();
                directory.Delete(true);
            }
        }, timeout.Token);
    }

    private sealed class InlineProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    [Test]
    public async Task SwitchingWorkModesKeepsTheRunningCalculationAndPreviousMap()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(async () =>
        {
            var factory = new PausingFactory();
            var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var window = new EditorWindow(new JsonProjectFile(), new(new LuminaireManipulatorTests.EmptyCatalog()), factory);
            window.Show();
            try
            {
                var button = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Рассчитать"));
                var bar = window.GetVisualDescendants().OfType<ProgressBar>().Single(b => b.Name == "CalculationProgress");
                var selector = window.GetVisualDescendants().OfType<ListBox>().Single(list => list.Name == "WorkMode");
                SceneViewportTests.ClickMode(window, selector, 2);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (window.Result is null)
                    await Task.Delay(5, timeout.Token);
                var previous = window.Result;
                var component = window.GetVisualDescendants().OfType<ComboBox>().Single(box => box.Name == "IlluminanceComponent");
                component.SelectedIndex = 1;

                factory.Resume = resume;
                factory.Pause = Phase.Preparing;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await factory.PreparationPaused.Task.WaitAsync(timeout.Token);
                SceneViewportTests.ClickMode(window, selector, 0);
                Assert.That(bar.IsVisible, Is.True);
                Assert.That(button.Content, Is.EqualTo("Отменить расчёт"));
                Assert.That(button.IsEnabled, Is.True);
                SceneViewportTests.ClickMode(window, selector, 2);
                Assert.That(window.Result, Is.SameAs(previous));
                Assert.That(component.SelectedIndex, Is.EqualTo(1));

                resume.TrySetResult();
                while (ReferenceEquals(window.Result, previous) || bar.IsVisible)
                    await Task.Delay(5, timeout.Token);
                Assert.That(window.Result, Is.Not.Null);
                Assert.That(component.SelectedIndex, Is.Zero);
                return true;
            }
            finally
            {
                resume.TrySetResult();
                window.Hide();
            }
        }, timeout.Token);
    }

    private enum Phase { None, Preparing, Calculating }

    private sealed class PausingFactory : IRayVisibilityFactory
    {
        public Phase Pause { get; set; }
        public TaskCompletionSource? Resume { get; set; }
        public TaskCompletionSource PreparationPaused { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IRayVisibility Create(Room room, IReadOnlyList<InteriorElement> elements,
            CancellationToken cancellation = default)
        {
            if (Pause == Phase.Preparing)
            {
                if (Resume is { } resume)
                {
                    PreparationPaused.TrySetResult();
                    resume.Task.Wait(cancellation);
                }
                else
                {
                    WaitForCancellation(cancellation);
                }
            }

            return new PausingVisibility(Pause == Phase.Calculating, cancellation);
        }
    }

    private sealed class PausingVisibility(bool pause, CancellationToken cancellation) : IRayVisibility
    {
        private int _rays;

        public bool IsBlocked(ScenePoint source, ScenePoint target)
        {
            if (pause && ++_rays == 200)
                WaitForCancellation(cancellation);
            return false;
        }

        public void Dispose() { }
    }

    private static void WaitForCancellation(CancellationToken cancellation)
    {
        if (!cancellation.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)))
            throw new TimeoutException();
        cancellation.ThrowIfCancellationRequested();
    }
}
