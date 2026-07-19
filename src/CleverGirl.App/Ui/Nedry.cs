using System.Numerics;
using ImGuiNET;

namespace CleverGirl.App.Ui;

/// <summary>"Ah ah ah! You didn't say the magic word!" — shown on permission-denied operations.</summary>
public static class Nedry
{
    private static bool _pending;
    private static bool _open;
    private static string _reason = "";

    public static void Show(string reason)
    {
        _pending = true;
        _reason = reason;
    }

    public static void Draw(double elapsed, Vector2 viewport)
    {
        if (_pending)
        {
            _pending = false;
            _open = true;
            ImGui.OpenPopup("##nedry");
        }
        if (!_open) return;

        ImGui.SetNextWindowPos(viewport / 2, ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        if (!ImGui.BeginPopupModal("##nedry", ref _open,
                ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoTitleBar))
            return;

        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();

        // wagging finger: palm + rocking finger, vintage-Nedry-gif energy
        var basePoint = origin + new Vector2(150, 110);
        float angle = MathF.Sin((float)elapsed * 2f * MathF.PI * 1.4f) * 0.45f;
        var dir = new Vector2(MathF.Sin(angle), -MathF.Cos(angle));
        var normal = new Vector2(-dir.Y, dir.X);
        var tip = basePoint + dir * 62;
        uint skin = ImGui.ColorConvertFloat4ToU32(new Vector4(0.96f, 0.80f, 0.62f, 1f));
        drawList.AddCircleFilled(basePoint + new Vector2(0, 14), 24, skin);
        drawList.AddQuadFilled(
            basePoint - normal * 7, basePoint + normal * 7,
            tip + normal * 7, tip - normal * 7, skin);
        drawList.AddCircleFilled(tip, 7, skin);
        ImGui.Dummy(new Vector2(300, 160));

        var font = ImGui.GetFont();
        CenteredBigText(drawList, font, origin, 300, 170, 2.0f, "Ah ah ah!", new Vector4(1f, 0.85f, 0.2f, 1f));
        CenteredBigText(drawList, font, origin, 300, 200, 1.2f, "You didn't say the magic word!", new Vector4(1f, 1f, 1f, 1f));
        ImGui.Dummy(new Vector2(300, 64));

        if (_reason.Length > 0)
        {
            float width = ImGui.CalcTextSize(_reason).X;
            ImGui.SetCursorPosX(Math.Max(8, (300 - width) / 2 + 8));
            ImGui.TextDisabled(_reason);
        }

        ImGui.Spacing();
        ImGui.SetCursorPosX(150 - 40);
        if (ImGui.Button("Please", new Vector2(80, 0)))
        {
            _open = false;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    private static void CenteredBigText(ImDrawListPtr drawList, ImFontPtr font, Vector2 origin, float width, float y, float scale, string text, Vector4 color)
    {
        var size = ImGui.CalcTextSize(text) * scale;
        drawList.AddText(font, font.FontSize * scale,
            origin + new Vector2((width - size.X) / 2, y),
            ImGui.ColorConvertFloat4ToU32(color), text);
    }
}
