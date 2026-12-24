using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Memoza.App.Services;

public static class DesktopShellContextMenuService
{
    private const string ExtKeyPath = @"Software\Classes\.memoza";
    private const string ShellNewKeyPath = ExtKeyPath + @"\ShellNew";
    private const string ProgIdKeyPath = @"Software\Classes\Memoza.Note";
    private const string ProgIdIconKeyPath = ProgIdKeyPath + @"\DefaultIcon";
    private const string ProgIdShellOpenCmdKeyPath = ProgIdKeyPath + @"\shell\open\command";

    private const string BgShellKeyPath = @"Software\Classes\Directory\Background\shell\MemozaNewNote";
    private const string BgShellCmdKeyPath = BgShellKeyPath + @"\command";

    private const string DesktopShellKeyPath = @"Software\Classes\DesktopBackground\shell\MemozaNewNote";
    private const string DesktopShellCmdKeyPath = DesktopShellKeyPath + @"\command";

    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    public static POINT GetCurrentCursorPosition()
        => GetCursorPos(out var pt) ? pt : new POINT { X = 180, Y = 140 };

    public static void EnsureRegistered(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return;

        try
        {
            using (var extKey = Registry.CurrentUser.CreateSubKey(ExtKeyPath, writable: true))
            {
                extKey?.SetValue(string.Empty, "Memoza.Note", RegistryValueKind.String);
                extKey?.SetValue("FriendlyTypeName", "Создать стикер", RegistryValueKind.String);
            }

            using (var shellNewKey = Registry.CurrentUser.CreateSubKey(ShellNewKeyPath, writable: true))
            {
                shellNewKey?.SetValue("NullFile", string.Empty, RegistryValueKind.String);
                shellNewKey?.SetValue("ItemName", "Создать стикер", RegistryValueKind.String);
            }

            using (var progKey = Registry.CurrentUser.CreateSubKey(ProgIdKeyPath, writable: true))
            {
                progKey?.SetValue(string.Empty, "Создать стикер", RegistryValueKind.String);
                progKey?.SetValue("FriendlyTypeName", "Создать стикер", RegistryValueKind.String);
            }

            using (var iconKey = Registry.CurrentUser.CreateSubKey(ProgIdIconKeyPath, writable: true))
            {
                iconKey?.SetValue(string.Empty, $"{exePath},0", RegistryValueKind.String);
            }

            using (var cmdKey = Registry.CurrentUser.CreateSubKey(ProgIdShellOpenCmdKeyPath, writable: true))
            {
                cmdKey?.SetValue(string.Empty, $"\"{exePath}\" --new-note \"%1\"", RegistryValueKind.String);
            }

            using (var dtKey = Registry.CurrentUser.CreateSubKey(DesktopShellKeyPath, writable: true))
            {
                dtKey?.SetValue("MUIVerb", "Создать стикер", RegistryValueKind.String);
                dtKey?.SetValue("Icon", $"{exePath},0", RegistryValueKind.String);
                dtKey?.SetValue("Position", "Top", RegistryValueKind.String);
            }

            using (var dtCmd = Registry.CurrentUser.CreateSubKey(DesktopShellCmdKeyPath, writable: true))
            {
                dtCmd?.SetValue(string.Empty, $"\"{exePath}\" --new-note", RegistryValueKind.String);
            }

            using (var bgKey = Registry.CurrentUser.CreateSubKey(BgShellKeyPath, writable: true))
            {
                bgKey?.SetValue("MUIVerb", "Создать стикер", RegistryValueKind.String);
                bgKey?.SetValue("Icon", $"{exePath},0", RegistryValueKind.String);
                bgKey?.SetValue("Position", "Top", RegistryValueKind.String);
            }

            using (var bgCmd = Registry.CurrentUser.CreateSubKey(BgShellCmdKeyPath, writable: true))
            {
                bgCmd?.SetValue(string.Empty, $"\"{exePath}\" --new-note", RegistryValueKind.String);
            }

            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
        }
    }
}
