using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace TouristAuto.Routes;

/// <summary>A window opened from a menu or a command: always ends up visible, even when it was open but folded to its
/// title bar or behind another one.</summary>
public abstract class ShowableWindow(string name) : Window(name)
{
    private bool _unfold;

    public void Show()
    {
        if (IsOpen)
        {
            BringToFront();
        }

        IsOpen = true;
        _unfold = true;
    }

    public override void PreDraw()
    {
        base.PreDraw();
        // For one frame only: the player can fold it again.
        Collapsed = _unfold ? false : null;
        CollapsedCondition = _unfold ? ImGuiCond.Always : ImGuiCond.None;
        _unfold = false;
    }
}
