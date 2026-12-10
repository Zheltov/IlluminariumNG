using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using IlluminariumNG.Application;

namespace IlluminariumNG.Adapters.Desktop;

internal sealed partial class EditorWindow
{
    private ListBox BuildWorkModeSelector()
    {
        var selector = new ListBox
        {
            Name = "WorkMode",
            SelectionMode = SelectionMode.AlwaysSelected,
            Background = Brushes.Transparent,
            Items =
            {
                WorkModeItem(EditorWorkMode.Geometry, "Геометрия", "M2,3 L14,3 14,13 8,13 8,8 2,8 Z"),
                WorkModeItem(EditorWorkMode.Luminaires, "Светильники", "M4,7 L6,3 10,3 12,7 Z M5,10 L4,13 M8,10 L8,14 M11,10 L12,13"),
                WorkModeItem(EditorWorkMode.Calculation, "Расчёт", "M3,13 L3,9 M8,13 L8,6 M13,13 L13,3"),
                WorkModeItem(EditorWorkMode.Materials, "Материалы", "M2,6 L8,3 14,6 8,9 Z M2,9 L8,12 14,9 M2,12 L8,15 14,12")
            }
        };
        ShowWorkMode(selector);

        void KeepActiveItemSelected(object? sender, PointerEventArgs args)
        {
            var update = args.GetCurrentPoint(selector).Properties.PointerUpdateKind;
            if (update is not (PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.LeftButtonReleased))
                return;

            var command = selector.GetPlatformSettings()?.HotkeyConfiguration.CommandModifiers ?? KeyModifiers.None;
            if (command != KeyModifiers.None && (args.KeyModifiers & command) == command &&
                args.Source is Visual source && source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } item &&
                item.IsSelected)
            {
                args.Handled = true;
            }
        }

        selector.AddHandler(PointerPressedEvent, KeepActiveItemSelected, RoutingStrategies.Tunnel);
        selector.AddHandler(PointerReleasedEvent, KeepActiveItemSelected, RoutingStrategies.Tunnel);
        KeyboardNavigation.SetTabNavigation(selector, KeyboardNavigationMode.Once);
        selector.AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key is not (Key.Up or Key.Down) || args.KeyModifiers != KeyModifiers.None)
                return;

            var nextIndex = selector.SelectedIndex + (args.Key == Key.Up ? -1 : 1);
            if (nextIndex >= 0 && nextIndex < selector.ItemCount)
            {
                selector.SelectedIndex = nextIndex;
                ((ListBoxItem)selector.Items[nextIndex]!).Focus();
            }

            args.Handled = true;
        }, RoutingStrategies.Tunnel);
        selector.Styles.Add(new Style(select => select.OfType<ListBoxItem>().Class(":selected")
            .Descendant().OfType<Border>().Class("work-mode-marker"))
        {
            Setters = { new Setter(Border.BackgroundProperty, Brush.Parse("#72E5CB")) }
        });
        selector.SelectionChanged += (_, args) =>
        {
            if (args.Source == selector && selector.SelectedItem is ListBoxItem { Tag: EditorWorkMode mode })
                _workMode.Select(mode);
        };
        return selector;
    }

    private void ShowWorkMode(ListBox selector) =>
        selector.SelectedItem = selector.Items.OfType<ListBoxItem>()
            .Single(item => Equals(item.Tag, _workMode.ActiveMode));

    private static ListBoxItem WorkModeItem(EditorWorkMode mode, string name, string icon)
    {
        var marker = new Border { Width = 3, CornerRadius = new CornerRadius(2), Classes = { "work-mode-marker" } };
        var path = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(icon),
            Stroke = Muted,
            StrokeThickness = 1.4,
            Width = 16,
            Height = 16,
            VerticalAlignment = VerticalAlignment.Center
        };
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 9,
            Children = { marker, path, Label(name, 14, Brushes.White) }
        };
        var item = new ListBoxItem { Tag = mode, Content = row, Padding = new Thickness(4, 4) };
        AutomationProperties.SetName(item, name);
        return item;
    }
}
