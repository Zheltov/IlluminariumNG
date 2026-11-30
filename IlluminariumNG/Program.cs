using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using IlluminariumNG.Adapters.Desktop;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Adapters.Embree;
using IlluminariumNG.Application;

namespace IlluminariumNG;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
}

public sealed class App : Avalonia.Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var directory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var catalog = new SqliteLuminaireCatalog(Path.Combine(directory, "IlluminariumNG", "catalog.db"));
            desktop.MainWindow = new EditorWindow(new JsonProjectFile(), new LuminaireCatalogViewModel(catalog),
                new EmbreeVisibilityFactory());
        }

        base.OnFrameworkInitializationCompleted();
    }
}
