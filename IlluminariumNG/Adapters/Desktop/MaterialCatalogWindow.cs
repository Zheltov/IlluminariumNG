using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed class MaterialCatalogWindow : Window
{
    public MaterialCatalogWindow(MaterialCatalogViewModel catalog, bool selecting)
    {
        Title = "Каталог материалов";
        Width = 540;
        Height = 430;
        MinWidth = 360;
        MinHeight = 250;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var search = new TextBox { Name = "MaterialCatalogSearch", PlaceholderText = "Название материала" };
        var list = new ListBox
        {
            Name = "MaterialCatalogEntries",
            Focusable = true,
            ItemTemplate = new FuncDataTemplate<CatalogMaterial>((entry, _) => new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = entry?.Name, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = entry is null ? null : FormatRgb(entry.Reflectance), Opacity = 0.75 }
                }
            })
        };
        var empty = new TextBlock { Text = "Материалы не найдены." };
        var pick = new Button { Name = "ImportCatalogMaterial", Content = "Выбрать", IsEnabled = false, IsDefault = true };
        var create = new Button { Name = "CreateCatalogMaterial", Content = "Создать материал…" };
        var close = new Button { Content = "Закрыть", IsCancel = true };
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { selecting ? pick : create, close } };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), RowSpacing = 10, Margin = new Thickness(16) };
        Grid.SetRow(list, 1);
        Grid.SetRow(empty, 2);
        Grid.SetRow(commands, 3);
        layout.Children.Add(search);
        layout.Children.Add(list);
        layout.Children.Add(empty);
        layout.Children.Add(commands);
        Content = layout;

        void Refresh()
        {
            var selected = list.SelectedItem;
            var matches = catalog.Matches(search.Text ?? "");
            list.ItemsSource = matches;
            list.SelectedItem = selected;
            empty.IsVisible = matches.Count == 0;
        }

        search.TextChanged += (_, _) => Refresh();
        list.SelectionChanged += (_, _) => pick.IsEnabled = list.SelectedItem is CatalogMaterial;
        pick.Click += (_, _) =>
        {
            if (list.SelectedItem is CatalogMaterial entry)
                Close(entry);
        };
        create.Click += async (_, _) =>
        {
            var material = await CreateMaterial(catalog);
            if (material is null)
                return;
            search.Text = "";
            Refresh();
            list.SelectedItem = material;
        };
        close.Click += (_, _) => Close();
        Refresh();
    }

    private async Task<CatalogMaterial?> CreateMaterial(MaterialCatalogViewModel catalog)
    {
        var content = new StackPanel { Margin = new Thickness(20), Spacing = 8, Width = 290 };
        TextBox Field(string controlName, string label, string value)
        {
            var input = new TextBox { Name = controlName, Text = value };
            content.Children.Add(new TextBlock { Text = label });
            content.Children.Add(input);
            return input;
        }

        var name = Field("MaterialName", "Название", "");
        var red = Field("MaterialR", "R (0–1)", "0");
        var green = Field("MaterialG", "G (0–1)", "0");
        var blue = Field("MaterialB", "B (0–1)", "0");
        var feedback = new TextBlock { Name = "MaterialError", TextWrapping = TextWrapping.Wrap };
        var save = new Button { Name = "SaveMaterial", Content = "Сохранить", IsDefault = true };
        var cancel = new Button { Content = "Отмена", IsCancel = true };
        content.Children.Add(feedback);
        content.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { save, cancel } });
        var dialog = new Window
        {
            Title = "Новый материал",
            Content = content,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        dialog.Closing += (_, args) => args.Cancel = !content.IsEnabled;
        cancel.Click += (_, _) => dialog.Close();
        save.Click += async (_, _) =>
        {
            static double Read(TextBox input)
            {
                return double.TryParse(input.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
                    ? value : double.NaN;
            }

            var title = name.Text?.Trim();
            if (string.IsNullOrEmpty(title))
            {
                feedback.Text = "Укажите название материала.";
                return;
            }

            var rgb = new RgbReflectance(Read(red), Read(green), Read(blue));
            if (!rgb.IsValid)
            {
                feedback.Text = "Коэффициенты R, G и B должны быть числами от 0 до 1.";
                return;
            }

            var material = new CatalogMaterial(title, rgb);
            content.IsEnabled = false;
            try
            {
                await catalog.Save(material);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                feedback.Text = error.Message;
                return;
            }
            finally
            {
                content.IsEnabled = true;
            }

            dialog.Close(material);
        };
        return await dialog.ShowDialog<CatalogMaterial?>(this);
    }

    internal static string FormatRgb(RgbReflectance rgb) => $"R {rgb.R} · G {rgb.G} · B {rgb.B}";
}
