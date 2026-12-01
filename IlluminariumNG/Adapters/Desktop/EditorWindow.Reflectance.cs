using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class EditorWindow
{
    private async Task EditRoomReflectance()
    {
        var content = new StackPanel { Margin = new Thickness(20), Spacing = 8, Width = 300 };
        var dialog = new Window
        {
            Title = "Коэффициенты отражения помещения",
            Content = content,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false
        };

        TextBox Field(string name, string label, DiffuseReflectance coefficient)
        {
            var input = new TextBox { Name = name, Text = coefficient.Value.ToString(CultureInfo.CurrentCulture) };
            content.Children.Add(new TextBlock { Text = label });
            content.Children.Add(input);
            return input;
        }

        var coefficients = Room.Reflectance;
        var floor = Field("FloorReflectance", "Пол", coefficients.Floor);
        var ceiling = Field("CeilingReflectance", "Потолок", coefficients.Ceiling);
        var walls = Field("WallsReflectance", "Все стены", coefficients.Walls);
        var feedback = new TextBlock { Text = "Введите значения от 0 до 1.", TextWrapping = TextWrapping.Wrap };
        var apply = new Button { Content = "Применить", IsDefault = true };
        var cancel = new Button { Content = "Отмена", IsCancel = true };
        content.Children.Add(feedback);
        content.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Children = { apply, cancel }
        });
        cancel.Click += (_, _) => dialog.Close();
        apply.Click += (_, _) =>
        {
            try
            {
                if (_scene.SetRoomReflectance(new(ReadReflectance(floor), ReadReflectance(ceiling), ReadReflectance(walls))))
                    SceneChanged();
                dialog.Close();
            }
            catch (FormatException error)
            {
                feedback.Text = error.Message;
            }
        };
        await dialog.ShowDialog(this);
    }

    private static DiffuseReflectance ReadReflectance(TextBox input)
    {
        if (!double.TryParse(input.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ||
            !DiffuseReflectance.IsValid(value))
            throw new FormatException("Коэффициент отражения должен быть числом от 0 до 1.");
        return new(value);
    }
}
