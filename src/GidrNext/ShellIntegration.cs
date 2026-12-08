using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GidrNext;

// Registration is explicit (the sidebar button or --register-shell), per user, without elevation.
internal static class ShellIntegration
{
    private const string ProgId = "Stvor.Project";

    public static void Register()
    {
        var executable = Environment.ProcessPath ?? throw new IOException("Не удалось определить путь к программе.");
        if (!string.Equals(System.Diagnostics.FileVersionInfo.GetVersionInfo(executable).ProductName, "Створ", StringComparison.Ordinal)
            || !Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Запустите Створ.exe из постоянной папки программы.");
        var command = $"\"{executable}\" \"%1\"";
        var icon = $"\"{executable}\",0";
        Set($@"Software\Classes\{ProgId}", "", "Проект Створ");
        Set($@"Software\Classes\{ProgId}", "FriendlyTypeName", "Проект Створ");
        Set($@"Software\Classes\{ProgId}\DefaultIcon", "", icon);
        Set($@"Software\Classes\{ProgId}\shell\open\command", "", command);
        Set(@"Software\Classes\.gidro", "", ProgId);
        Set(@"Software\Classes\.gidro\OpenWithProgids", ProgId, "");
        var application = $@"Software\Classes\Applications\{Path.GetFileName(executable)}";
        Set(application, "FriendlyAppName", "Створ");
        Set(application + @"\DefaultIcon", "", icon);
        Set(application + @"\shell\open\command", "", command);
        Set(application + @"\SupportedTypes", ".gidro", "");
        Set(@"Software\Stvor\Capabilities", "ApplicationName", "Створ");
        Set(@"Software\Stvor\Capabilities", "ApplicationDescription", "Гидрологические расчёты и инженерная графика");
        Set(@"Software\Stvor\Capabilities", "ApplicationIcon", icon);
        Set(@"Software\Stvor\Capabilities\FileAssociations", ".gidro", ProgId);
        Set(@"Software\RegisteredApplications", "Створ", @"Software\Stvor\Capabilities");
        CreateShortcut(executable);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    private static void Set(string path, string name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    private static void CreateShortcut(string executable)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrEmpty(desktop)) throw new IOException("Не найдена папка рабочего стола.");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
        try
        {
            dynamic shortcut = shell.CreateShortcut(Path.Combine(desktop, "Створ.lnk"));
            try
            {
                shortcut.TargetPath = executable;
                shortcut.WorkingDirectory = Path.GetDirectoryName(executable);
                shortcut.IconLocation = executable + ",0";
                shortcut.Description = "Створ — гидрологические расчёты и инженерная графика";
                shortcut.Save();
            }
            finally { Marshal.FinalReleaseComObject(shortcut); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
}
