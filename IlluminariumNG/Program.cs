using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using IlluminariumNG.Adapters.Desktop;
using IlluminariumNG.Adapters.Embree;
using IlluminariumNG.Adapters.Files;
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
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IlluminariumNG");
            var catalog = new SqliteLuminaireCatalog(Path.Combine(directory, "catalog.db"));
            var materialCatalog = new SqliteMaterialCatalog(Path.Combine(directory, "materials.db"));
            desktop.MainWindow = new EditorWindow(new JsonProjectFile(), new LuminaireCatalogViewModel(catalog),
                new EmbreeVisibilityFactory(), new MaterialCatalogViewModel(materialCatalog), new DxfPlanUnderlayReader());
        }

        base.OnFrameworkInitializationCompleted();
    }
}
