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

public class OcclusionEditorTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task InFlightCalculationUsesItsSnapshotAndReleasesVisibility(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        using var factory = new BlockingFactory();
        var scene = new EditorScene(new Room(8, 6), [new Luminaire(new(2, 2), Photometry.Sample)], factory);
        var initial = new Partition(new(1, 3), new(7, 3), 2);
        Assert.That(scene.TrySetElement(null, initial, out _), Is.True);
        var first = scene.CalculateAsync(cancellation.Token);
        try
        {
            await factory.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (cancel)
                cancellation.Cancel();
            else
                Assert.That(scene.TrySetElement(0, initial with { Height = 1 }, out _), Is.True);
        }
        finally
        {
            factory.Resume.Set();
        }

        if (cancel)
            Assert.That(async () => await first, Throws.InstanceOf<OperationCanceledException>());
        else
            Assert.That(await first, Is.Null);
        Assert.That(scene.Result, Is.Null);
        Assert.That(factory.LastVisibility!.Disposed, Is.True);
        Assert.That(factory.LastElements!.Single(), Is.EqualTo(initial));

        Assert.That(await scene.CalculateAsync(default), Is.Not.Null);
        Assert.That(factory.LastElements!.Single(), Is.EqualTo(scene.Elements.Single()));
        Assert.That(factory.LastVisibility!.Disposed, Is.True);
    }

    [Test]
    public async Task EditorReportsEmbreeFailureAndRestoresCalculateButton()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(HeadlessEditorApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await session.Dispatch(async () =>
        {
            var directory = Directory.CreateTempSubdirectory();
            var window = new EditorWindow(new JsonProjectFile(),
                new LuminaireCatalogViewModel(new SqliteLuminaireCatalog(Path.Combine(directory.FullName, "catalog.db"))),
                new MissingFactory());
            window.Show();
            try
            {
                var button = window.GetVisualDescendants().OfType<Button>()
                    .Single(element => Equals(element.Content, "Рассчитать"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (!Equals(button.Content, "Рассчитать"))
                    await Task.Delay(5, timeout.Token);

                Assert.That(window.Result, Is.Null);
                Assert.That(window.GetVisualDescendants().OfType<TextBlock>()
                    .Any(text => text.Text == MissingFactory.Message), Is.True);
                return true;
            }
            finally
            {
                window.Hide();
                directory.Delete(true);
            }
        }, timeout.Token);
    }

    private sealed class MissingFactory : IRayVisibilityFactory
    {
        internal const string Message = "Embree недоступен.";

        public IRayVisibility Create(Room room, IReadOnlyList<InteriorElement> elements,
        CancellationToken cancellation = default) =>
            throw new RayVisibilityException(Message);
    }

    private sealed class BlockingFactory : IRayVisibilityFactory, IDisposable
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Resume { get; } = new();
        public IReadOnlyList<InteriorElement>? LastElements { get; private set; }
        public TestVisibility? LastVisibility { get; private set; }

        public IRayVisibility Create(Room room, IReadOnlyList<InteriorElement> elements,
        CancellationToken cancellation = default)
        {
            LastElements = elements;
            Started.TrySetResult();
            if (!Resume.Wait(TimeSpan.FromSeconds(5), cancellation))
                throw new TimeoutException();
            return LastVisibility = new();
        }

        public void Dispose() => Resume.Dispose();
    }

    private sealed class TestVisibility : IRayVisibility
    {
        public bool Disposed { get; private set; }
        public bool IsBlocked(ScenePoint source, ScenePoint target) => false;
        public void Dispose() => Disposed = true;
    }
}
