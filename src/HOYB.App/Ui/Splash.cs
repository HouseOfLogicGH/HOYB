using System.Numerics;
using ImGuiNET;

namespace HOYB.App.Ui;

/// <summary>Startup screen: the famous line, then pick a drive (or type a path) to scan.</summary>
public sealed class Splash
{
    private const string Line = "It's a Unix system... I know this!*";
    private const string Footnote = "* Except actually it isn't.";

    private double _shownFor;
    private string _customPath = "";

    /// <returns>The path to scan, once the user picks one.</returns>
    public string? Draw(double dt, Vector2 viewport)
    {
        _shownFor += dt;
        string? chosen = null;

        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(viewport);
        ImGui.Begin("##splash", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBringToFrontOnFocus);

        float centerX = viewport.X / 2;
        ImGui.SetCursorPosY(viewport.Y * 0.24f);

        var font = ImGui.GetFont();
        var drawList = ImGui.GetWindowDrawList();

        // title: big HOYB with the full name beneath
        const string title = "H O Y B";
        const string subtitle = "Hold Onto Your Bytes";
        float titleY = viewport.Y * 0.17f;
        var titleSize = ImGui.CalcTextSize(title) * 2.6f;
        drawList.AddText(font, font.FontSize * 2.6f,
            new Vector2(centerX - titleSize.X / 2, titleY),
            ImGui.ColorConvertFloat4ToU32(new Vector4(0.35f, 0.95f, 0.55f, 1f)), title);

        float subtitleY = titleY + titleSize.Y + 10;
        var subtitleSize = ImGui.CalcTextSize(subtitle) * 1.3f;
        drawList.AddText(font, font.FontSize * 1.3f,
            new Vector2(centerX - subtitleSize.X / 2, subtitleY),
            ImGui.ColorConvertFloat4ToU32(new Vector4(0.55f, 0.75f, 0.6f, 1f)), subtitle);

        // typewriter line
        int chars = Math.Min(Line.Length, (int)(_shownFor * 22));
        string typed = Line[..chars];
        var lineSize = ImGui.CalcTextSize(Line) * 1.5f;
        drawList.AddText(font, font.FontSize * 1.5f,
            new Vector2(centerX - lineSize.X / 2, subtitleY + subtitleSize.Y + 22),
            ImGui.ColorConvertFloat4ToU32(new Vector4(0.65f, 0.95f, 1f, 1f)),
            typed + (chars < Line.Length && (_shownFor * 3) % 1 > 0.5 ? "_" : ""));

        // drive buttons
        ImGui.SetCursorPosY(viewport.Y * 0.42f);
        if (chars >= Line.Length)
        {
            Center(viewport, "Choose what to scan:");
            ImGui.Spacing();

            var drives = DriveInfo.GetDrives().Where(d => d.IsReady).ToArray();
            const float buttonWidth = 210f;
            int perRow = Math.Max(1, (int)((viewport.X - 40) / (buttonWidth + 12)));
            for (int row = 0; row * perRow < drives.Length; row++)
            {
                var rowDrives = drives.Skip(row * perRow).Take(perRow).ToArray();
                float rowWidth = rowDrives.Length * (buttonWidth + 12) - 12;
                ImGui.SetCursorPosX(Math.Max(20, centerX - rowWidth / 2));
                foreach (var drive in rowDrives)
                {
                    string label = $"{drive.Name}\n{Util.FormatBytes(drive.TotalSize - drive.AvailableFreeSpace)} used\nof {Util.FormatBytes(drive.TotalSize)}";
                    if (ImGui.Button(label, new Vector2(buttonWidth, 76)))
                        chosen = drive.RootDirectory.FullName;
                    ImGui.SameLine();
                }
                ImGui.NewLine();
            }
            ImGui.Spacing();
            ImGui.Spacing();

            ImGui.SetCursorPosX(centerX - 260);
            ImGui.SetNextItemWidth(420);
            ImGui.InputTextWithHint("##path", "...or type a folder path", ref _customPath, 512);
            ImGui.SameLine();
            string trimmed = _customPath.Trim();
            bool valid = trimmed.Length > 0 && Directory.Exists(trimmed);
            if (!valid) ImGui.BeginDisabled();
            if (ImGui.Button("Scan folder")) chosen = trimmed;
            if (!valid) ImGui.EndDisabled();
        }

        // small print at the very bottom — the honest footnote to the famous line
        if (chars >= Line.Length)
        {
            var footSize = ImGui.CalcTextSize(Footnote);
            drawList.AddText(
                new Vector2(centerX - footSize.X / 2, viewport.Y - footSize.Y - 16),
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.5f, 0.5f, 0.55f, 1f)), Footnote);
        }

        ImGui.End();
        return chosen;
    }

    private static void Center(Vector2 viewport, string text)
    {
        ImGui.SetCursorPosX(viewport.X / 2 - ImGui.CalcTextSize(text).X / 2);
        ImGui.TextUnformatted(text);
    }
}
