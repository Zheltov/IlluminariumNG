namespace IlluminariumNG.Application;

internal enum EditorWorkMode { Geometry, Luminaires, Calculation, Materials }

internal sealed class EditorWorkModeViewModel
{
    public EditorWorkMode ActiveMode { get; private set; } = EditorWorkMode.Geometry;
    public event Action? ModeChanged;

    public void Select(EditorWorkMode mode)
    {
        if (!Enum.IsDefined(mode) || ActiveMode == mode)
            return;

        ActiveMode = mode;
        ModeChanged?.Invoke();
    }
}
