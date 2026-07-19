using System.Numerics;
using ImGuiNET;

namespace CleverGirl.App.Ui;

/// <summary>Bottom-center transient messages ("Hold onto your butts.").</summary>
public static class Toasts
{
    private sealed record Toast(string Text, Vector4 Color, double Duration)
    {
        public double Age;
    }

    private static readonly List<Toast> Active = new();

    public static void Add(string text, Vector4? color = null, double duration = 4.0) =>
        Active.Add(new Toast(text, color ?? new Vector4(0.9f, 0.95f, 1f, 1f), duration));

    public static void Draw(double dt, Vector2 viewport)
    {
        var drawList = ImGui.GetForegroundDrawList();
        float y = viewport.Y - 90;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            var toast = Active[i];
            toast.Age += dt;
            if (toast.Age >= toast.Duration)
            {
                Active.RemoveAt(i);
                continue;
            }

            float alpha = (float)Math.Clamp(Math.Min(toast.Age / 0.25, (toast.Duration - toast.Age) / 0.6), 0, 1);
            var textSize = ImGui.CalcTextSize(toast.Text) * 1.6f;
            var center = new Vector2(viewport.X / 2, y);
            var pad = new Vector2(18, 10);
            var tl = center - textSize / 2 - pad;
            var br = center + textSize / 2 + pad;

            drawList.AddRectFilled(tl, br, ImGui.ColorConvertFloat4ToU32(new Vector4(0.02f, 0.05f, 0.08f, 0.85f * alpha)), 8f);
            drawList.AddRect(tl, br, ImGui.ColorConvertFloat4ToU32(new Vector4(toast.Color.X, toast.Color.Y, toast.Color.Z, 0.6f * alpha)), 8f);
            var font = ImGui.GetFont();
            drawList.AddText(font, font.FontSize * 1.6f, center - textSize / 2,
                ImGui.ColorConvertFloat4ToU32(toast.Color with { W = alpha }), toast.Text);

            y -= textSize.Y + 34;
        }
    }
}
