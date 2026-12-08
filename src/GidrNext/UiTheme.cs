using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;

namespace GidrNext;

/// <summary>Presentation resources only. Theme settings never enter a hydrological project.</summary>
public sealed class UiTheme : INotifyPropertyChanged
{
    public static UiTheme Current { get; } = new();
    public bool IsDark { get; private set; } = true;
    public string Name => IsDark ? "Тёмная тема" : "Светлая тема";
    public event PropertyChangedEventHandler? PropertyChanged;
    public static event EventHandler? Changed;
    static readonly Dictionary<string, (string Dark, string Light)> Colors = new()
    {
        ["Background"]=("#0D151A","#F3F7F6"), ["Sidebar"]=("#121F26","#EAF2F0"),
        ["Surface"]=("#1B2A30","#FFFFFF"), ["Elevated"]=("#23343C","#EAF2F0"),
        ["Border"]=("#334B52","#D7E5E3"), ["ControlBorder"]=("#607F87","#738D91"),
        ["Text"]=("#ECF3F2","#17313A"), ["Muted"]=("#A0B6BB","#526D73"),
        ["Hydro"]=("#48ABE7","#086B9D"), ["Interactive"]=("#65D7BD","#077C69"),
        ["OnAccent"]=("#102B28","#FFFFFF"), ["Selected"]=("#183F49","#DDF1EB"),
        ["Grid"]=("#243840","#E3ECEB"), ["Bed"]=("#C3D6D5","#315C65"),
        ["WaterFill"]=("#153B4E","#D9EEF7"), ["Error"]=("#FFAC9F","#B53329"),
        ["ErrorSurface"]=("#442A2B","#FDECE8"), ["Warning"]=("#E4C27E","#795412"),
        ["SectorFloodplain"]=("#20332F","#EDF5E9"), ["SectorChannel"]=("#1B303B","#E8F3FA"),
        ["SectorIsland"]=("#33362A","#F1F2DE"), ["SectorUnassigned"]=("#1B2A30","#FFFFFF")
    };
    public static Brush Brush(string name)
    {
        if (Application.Current?.TryFindResource("Kontur." + name) is Brush brush) return brush;
        var pair = Colors.GetValueOrDefault(name, Colors["Text"]);
        var result = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Current.IsDark ? pair.Dark : pair.Light));
        result.Freeze(); return result;
    }
    public static string SectorKey(TerrainKind kind) => "Kontur.Sector" + kind;
    public static MultiBinding SectorBinding()
    {
        var binding = new MultiBinding { Converter = new SectorBackgroundConverter() };
        binding.Bindings.Add(new Binding("Sector.Kind"));
        binding.Bindings.Add(new Binding(nameof(IsDark)) { Source = Current });
        return binding;
    }
    public static void SetDark(bool dark)
    {
        if (Current.IsDark == dark) return;
        Current.IsDark = dark;
        if (Application.Current is { } app)
        {
            foreach (var (key, pair) in Colors)
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? pair.Dark : pair.Light));
                brush.Freeze(); app.Resources["Kontur." + key] = brush;
            }
            app.Resources["Ink"] = Brush("Text"); app.Resources["Accent"] = Brush("Interactive");
            foreach (Window window in app.Windows) SetTitlebar(window);
        }
        Current.PropertyChanged?.Invoke(Current, new(nameof(IsDark)));
        Current.PropertyChanged?.Invoke(Current, new(nameof(Name)));
        Changed?.Invoke(null, EventArgs.Empty);
    }
    public static void SetTitlebar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        int value = Current.IsDark ? 1 : 0;
        try { DwmSetWindowAttribute(handle, 20, ref value, sizeof(int)); }
        catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);
}

public sealed class SectorBackgroundConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        => UiTheme.Brush("Sector" + (values.FirstOrDefault() is TerrainKind kind ? kind : TerrainKind.Unassigned));
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
