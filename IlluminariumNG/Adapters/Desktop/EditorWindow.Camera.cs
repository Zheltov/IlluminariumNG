using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace IlluminariumNG.Adapters.Desktop;

internal enum CameraTool { Select, Orbit, Pan }

internal sealed partial class EditorWindow
{
    private readonly ToggleButton _selectCameraTool = new() { Content = "Выбор", IsChecked = true };
    private readonly ToggleButton _orbitCameraTool = new() { Content = "Орбита", IsEnabled = false };
    private readonly ToggleButton _panCameraTool = new() { Content = "Панорама" };

    internal CameraTool ActiveCameraTool { get; private set; }
    private SceneView ActiveSceneView => _viewport.SelectedIndex == 1 ? _orbit : _plan;

    private DockPanel BuildScenePanel()
    {
        _selectCameraTool.Click += (_, _) => SetCameraTool(CameraTool.Select);
        _orbitCameraTool.Click += (_, _) => SetCameraTool(CameraTool.Orbit);
        _panCameraTool.Click += (_, _) => SetCameraTool(CameraTool.Pan);
        var fit = new Button { Content = "Вписать сцену" };
        fit.Click += (_, _) => ActiveSceneView.FitScene();
        var toolbar = new WrapPanel
        {
            ItemSpacing = 6,
            LineSpacing = 6,
            Margin = new Thickness(0, 0, 0, 4),
            Children = { _selectCameraTool, _orbitCameraTool, _panCameraTool, fit }
        };
        DockPanel.SetDock(toolbar, Dock.Top);
        return new DockPanel { Children = { toolbar, _viewport } };
    }

    private void SetCameraTool(CameraTool tool)
    {
        var in3D = _viewport.SelectedIndex == 1;
        if (!in3D && tool == CameraTool.Orbit)
            tool = CameraTool.Select;

        if (tool != ActiveCameraTool)
        {
            ActiveSceneView.StopInteraction();
            ActiveSceneView.ClearSnapPreview();
            ActiveCameraTool = tool;
        }

        _selectCameraTool.IsChecked = tool == CameraTool.Select;
        _orbitCameraTool.IsChecked = tool == CameraTool.Orbit;
        _orbitCameraTool.IsEnabled = in3D;
        _panCameraTool.IsChecked = tool == CameraTool.Pan;
    }

    private void ShowPlanForInput()
    {
        _viewport.SelectedIndex = 0;
        SetCameraTool(CameraTool.Select);
    }
}
