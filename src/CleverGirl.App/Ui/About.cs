using System.Numerics;
using ImGuiNET;

namespace CleverGirl.App.Ui;

public static class About
{
    private static bool _open;

    public static void Toggle() => _open = !_open;

    public static void Draw(string glRenderer, Vector2 viewport)
    {
        if (!_open) return;

        ImGui.SetNextWindowPos(viewport / 2, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(420, 0));
        if (ImGui.Begin("About Hold Onto Your Bytes", ref _open, ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse))
        {
            ImGui.TextColored(new Vector4(0.35f, 0.95f, 0.55f, 1f), "Hold Onto Your Bytes (HOYB) 1.0");
            ImGui.TextWrapped("A 3D file manager in the style of fsn, the file system navigator from Jurassic Park.");
            ImGui.Spacing();
            ImGui.TextWrapped("Tower height = size on disk. Platforms are directories, wires are the paths between them.");
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextDisabled($"Renderer: {glRenderer}");
            ImGui.Spacing();
            ImGui.TextColored(new Vector4(0.95f, 0.85f, 0.4f, 1f), "\"We spared no expense.\"");
        }
        ImGui.End();
    }
}
