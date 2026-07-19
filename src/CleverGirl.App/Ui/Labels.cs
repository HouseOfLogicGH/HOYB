using System.Numerics;
using ImGuiNET;

namespace CleverGirl.App.Ui;

/// <summary>In-world billboard text drawn via the ImGui foreground draw list.</summary>
public static class Labels
{
    private const float DirLabelRange = 170f;
    private const float FileLabelRange = 45f;
    private const int MaxLabelsPerFrame = 250;

    public static void Draw(Scene scene, Camera camera, Vector2 viewportPx)
    {
        var viewProj = camera.View * camera.Projection(viewportPx.X / Math.Max(1f, viewportPx.Y));
        var drawList = ImGui.GetBackgroundDrawList(); // world labels stay under windows and modals

        int drawn = 0;
        foreach (var label in scene.Labels)
        {
            if (drawn >= MaxLabelsPerFrame) break;
            float dist = Vector3.Distance(camera.Position, label.WorldPos);
            float range = label.IsDir ? DirLabelRange : FileLabelRange;
            if (dist > range) continue;

            var clip = Vector4.Transform(new Vector4(label.WorldPos, 1f), viewProj);
            if (clip.W <= 0.01f) continue;
            var screen = new Vector2(
                (clip.X / clip.W * 0.5f + 0.5f) * viewportPx.X,
                (0.5f - clip.Y / clip.W * 0.5f) * viewportPx.Y);

            float alpha = Math.Clamp(1.5f - dist / (range * 0.75f), 0f, 1f);
            if (alpha <= 0.02f) continue;

            var textSize = ImGui.CalcTextSize(label.Text);
            var pos = screen - new Vector2(textSize.X / 2, textSize.Y / 2);

            uint shadow = ImGui.ColorConvertFloat4ToU32(new Vector4(0, 0, 0, 0.7f * alpha));
            uint color = label.IsDir
                ? ImGui.ColorConvertFloat4ToU32(new Vector4(0.65f, 0.95f, 1f, alpha))
                : ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.85f * alpha));

            drawList.AddText(pos + new Vector2(1, 1), shadow, label.Text);
            drawList.AddText(pos, color, label.Text);
            drawn++;
        }
    }
}
