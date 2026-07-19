using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CleverGirl.App;

public enum OpResult { Ok, PermissionDenied, Failed }

public static class Trash
{
    /// <summary>Recycle Bin / freedesktop Trash — never a permanent delete.</summary>
    public static OpResult MoveToTrash(string path, out string? error)
    {
        error = null;
        return OperatingSystem.IsWindows() ? TrashWindows(path, ref error) : TrashLinux(path, ref error);
    }

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCTW
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCTW op);

    private static OpResult TrashWindows(string path, ref string? error)
    {
        var op = new SHFILEOPSTRUCTW
        {
            wFunc = FO_DELETE,
            pFrom = path + "\0", // marshaling adds the second terminator
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
        };
        int result = SHFileOperationW(ref op);
        if (result == 0 && op.fAnyOperationsAborted == 0) return OpResult.Ok;

        // 5 = ERROR_ACCESS_DENIED, 0x78 = DE_ACCESSDENIEDSRC, 0x86 = DE_SRC_IS_CDROM
        if (result is 5 or 0x78 or 0x86) return OpResult.PermissionDenied;
        error = result == 0 ? "operation aborted" : $"shell error 0x{result:X}";
        return OpResult.Failed;
    }

    private static OpResult TrashLinux(string path, ref string? error)
    {
        try
        {
            var gio = Process.Start(new ProcessStartInfo("gio", $"trash \"{path}\"")
            {
                RedirectStandardError = true,
            });
            if (gio is not null)
            {
                string stderr = gio.StandardError.ReadToEnd();
                gio.WaitForExit();
                if (gio.ExitCode == 0) return OpResult.Ok;
                if (stderr.Contains("Permission denied", StringComparison.OrdinalIgnoreCase))
                    return OpResult.PermissionDenied;
            }
        }
        catch
        {
            // gio not installed — fall through to the manual trash spec
        }

        try
        {
            string trash = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "..", "share", "Trash");
            string files = Path.Combine(trash, "files");
            string info = Path.Combine(trash, "info");
            Directory.CreateDirectory(files);
            Directory.CreateDirectory(info);

            string name = Path.GetFileName(path);
            string target = Path.Combine(files, name);
            for (int i = 2; File.Exists(target) || Directory.Exists(target); i++)
                target = Path.Combine(files, $"{name}.{i}");

            File.WriteAllText(Path.Combine(info, Path.GetFileName(target) + ".trashinfo"),
                $"[Trash Info]\nPath={Uri.EscapeDataString(path).Replace("%2F", "/")}\nDeletionDate={DateTime.Now:yyyy-MM-ddTHH:mm:ss}\n");
            if (Directory.Exists(path)) Directory.Move(path, target);
            else File.Move(path, target);
            return OpResult.Ok;
        }
        catch (UnauthorizedAccessException)
        {
            return OpResult.PermissionDenied;
        }
        catch (Exception e)
        {
            error = e.Message;
            return OpResult.Failed;
        }
    }
}
