using System.Numerics;
using HOYB.Core;
using ImGuiNET;

namespace HOYB.App.Ui;

public static class Hud
{
    public static void Draw(App app, Vector2 viewport)
    {
        DrawStatus(app);
        DrawSelectedPanel(app, viewport);
        DrawHelp(viewport);
    }

    private static void DrawStatus(App app)
    {
        ImGui.SetNextWindowPos(new Vector2(12, 12), ImGuiCond.Always);
        ImGui.Begin("##status", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove);

        // "Drives" returns to the splash to pick a different drive
        if (ImGui.SmallButton("< Drives"))
            app.BackToDrivePicker();
        ImGui.SameLine();
        ImGui.TextDisabled("|");
        ImGui.SameLine();

        // breadcrumb: scan root → focus
        var chain = new List<FsNode>();
        for (var n = app.FocusNode; n is not null; n = n.Parent)
            chain.Add(n);
        chain.Reverse();
        for (int i = 0; i < chain.Count; i++)
        {
            if (i > 0) { ImGui.SameLine(); ImGui.TextDisabled(">"); ImGui.SameLine(); }
            string label = string.IsNullOrEmpty(chain[i].Name) ? chain[i].FullPath : chain[i].Name;
            if (ImGui.SmallButton($"{label}##bc{i}") && i < chain.Count - 1)
                app.RequestReRoot(chain[i]);
        }

        if (app.Progress is { } p)
        {
            if (app.Scanning)
            {
                string spinner = "|/-\\"[(int)(app.Elapsed * 8) % 4].ToString();
                ImGui.TextColored(new Vector4(1f, 0.75f, 0.2f, 1f),
                    $"{spinner} scanning...  {p.Directories:N0} dirs  {p.Files:N0} files  {Util.FormatBytes(p.Bytes)}");
                ImGui.TextDisabled(Truncate(p.CurrentPath, 70));
            }
            else
            {
                ImGui.TextColored(new Vector4(0.4f, 0.95f, 0.55f, 1f),
                    $"{p.Directories:N0} dirs  {p.Files:N0} files  {Util.FormatBytes(p.Bytes)} on disk");
            }
        }
        ImGui.End();
    }

    private static void DrawSelectedPanel(App app, Vector2 viewport)
    {
        if (app.SelectedTarget is not { } sel) return;

        ImGui.SetNextWindowPos(new Vector2(viewport.X - 372, 12), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(360, 0));
        ImGui.Begin("##selected", ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoTitleBar);

        // close button (also: Esc, or click empty space)
        float closeX = ImGui.GetWindowWidth() - 30;
        ImGui.SetCursorPosX(closeX);
        if (ImGui.SmallButton("X##deselect"))
        {
            app.ClearSelection();
            ImGui.End();
            return;
        }

        if (sel.IsAggregate)
        {
            ImGui.TextWrapped($"{Util.FormatBytes(sel.SizeBytes)} spread across the smaller files of {sel.Dir.Node.Name}");
            ImGui.TextDisabled("(double-click the platform to zoom in)");
        }
        else if (sel.File is null && sel.Dir.IsAggregateDirs)
        {
            ImGui.TextColored(new Vector4(0.65f, 0.95f, 1f, 1f),
                $"{sel.Dir.CollapsedDirs.Count} hidden folders — {Util.FormatBytes(sel.Dir.Node.TotalSize)}");
            ImGui.Separator();
            ImGui.BeginChild("##collapsed", new Vector2(0, 260));
            foreach (var dir in sel.Dir.CollapsedDirs)
            {
                if (ImGui.Selectable($"{dir.Name} — {Util.FormatBytes(dir.TotalSize)}##{dir.FullPath}"))
                    app.RequestReRoot(dir);
            }
            ImGui.EndChild();
            ImGui.TextDisabled("(click a folder to zoom in)");
        }
        else
        {
            FsNode node = sel.File ?? sel.Dir.Node;
            ImGui.TextColored(new Vector4(0.65f, 0.95f, 1f, 1f), node.Name);
            ImGui.Separator();
            ImGui.TextWrapped(node.FullPath);

            if (node.IsDirectory)
            {
                ImGui.TextColored(new Vector4(0.4f, 0.95f, 0.55f, 1f),
                    $"Space used by files here: {Util.FormatBytes(node.TotalSize)}");
                ImGui.Text($"Contains {node.FileCount:N0} files");
                ImGui.TextDisabled("Double-click to enter · Backspace to go up");
            }
            else
            {
                ImGui.TextColored(new Vector4(0.4f, 0.95f, 0.55f, 1f),
                    $"Size on disk: {Util.FormatBytes(node.SizeOnDisk)}");
                if (node.Parent is { } parent)
                    ImGui.TextDisabled($"in {parent.Name}");
            }

            if (node.Kind == FsNodeKind.Symlink)
                ImGui.TextColored(new Vector4(0.15f, 0.85f, 0.30f, 1f), "Symbolic link");
            if (node.AccessDenied)
                ImGui.TextColored(new Vector4(1f, 0.3f, 0.25f, 1f), "Access denied — contents unknown");

            ImGui.Spacing();
            if (ImGui.Button("Open")) app.RequestOpen(node);
            ImGui.SameLine();
            if (ImGui.Button(OperatingSystem.IsWindows() ? "Reveal in Explorer" : "Reveal")) app.RequestReveal(node);
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.5f, 0.12f, 0.1f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.7f, 0.16f, 0.12f, 1f));
            if (ImGui.Button("Delete")) app.RequestDelete(node);
            ImGui.PopStyleColor(2);
        }
        ImGui.End();
    }

    private static void DrawHelp(Vector2 viewport)
    {
        ImGui.SetNextWindowPos(new Vector2(12, viewport.Y - 12), ImGuiCond.Always, new Vector2(0, 1));
        ImGui.SetNextWindowBgAlpha(0.55f);
        ImGui.Begin("Controls", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoFocusOnAppearing);
        ImGui.TextDisabled("WASD + Q/E fly   RMB-drag look   wheel: zoom");
        ImGui.TextDisabled("click: select + travel   double-click: enter folder");
        ImGui.TextDisabled("Esc: deselect   Backspace: up   Home: root");
        ImGui.TextDisabled("L: linear/log height   F: frame all   F1: about   F2: settings");
        ImGui.TextDisabled("[< Drives]: change drive");
        ImGui.End();
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : "..." + s[^(max - 3)..];
}
