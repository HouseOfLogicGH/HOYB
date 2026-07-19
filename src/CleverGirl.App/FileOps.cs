using System.ComponentModel;
using System.Diagnostics;

namespace CleverGirl.App;

public static class FileOps
{
    public static OpResult Open(string path, out string? error)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            else
                Process.Start("xdg-open", path);
            error = null;
            return OpResult.Ok;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 5)
        {
            error = e.Message;
            return OpResult.PermissionDenied;
        }
        catch (Exception e)
        {
            error = e.Message;
            return OpResult.Failed;
        }
    }

    public static OpResult Reveal(string path, out string? error)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start("explorer.exe", $"/select,\"{path}\"");
            else
                Process.Start("xdg-open", Path.GetDirectoryName(path) ?? "/");
            error = null;
            return OpResult.Ok;
        }
        catch (Exception e)
        {
            error = e.Message;
            return OpResult.Failed;
        }
    }
}
