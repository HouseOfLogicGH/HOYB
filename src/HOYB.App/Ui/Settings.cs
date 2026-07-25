using System.Numerics;
using ImGuiNET;

namespace HOYB.App.Ui;

public static class Settings
{
    private static bool _open;

    public static void Toggle() => _open = !_open;

    public static void Draw(AppConfig config, Vector2 viewport)
    {
        if (!_open) return;

        ImGui.SetNextWindowPos(viewport / 2, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(320, 0));
        if (ImGui.Begin("Settings", ref _open, ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse))
        {
            bool invertX = config.InvertLookX;
            if (ImGui.Checkbox("Invert horizontal look (X)", ref invertX))
            {
                config.InvertLookX = invertX;
                config.Save();
            }

            bool invertY = config.InvertLookY;
            if (ImGui.Checkbox("Invert vertical look (Y)", ref invertY))
            {
                config.InvertLookY = invertY;
                config.Save();
            }
        }
        ImGui.End();
    }
}
