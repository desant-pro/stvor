using System.Windows;
using System.Windows.Media;

namespace GidrNext;

/// <summary>Small native vector icons, independent of system emoji and icon fonts.</summary>
public sealed class AppIcon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(AppIcon), new FrameworkPropertyMetadata("info", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(AppIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public Brush? Foreground { get => (Brush?)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    static readonly Dictionary<string, Geometry> Shapes = new Dictionary<string, string>
    {
        ["new"]="M3,1 L10,1 14,5 14,15 3,15 Z M10,1 V5 H14 M6,9 H11 M8.5,6.5 V11.5",
        ["folder"]="M1,4 V13 H15 V4 H8 L6,2 H1 Z",
        ["save"]="M2,1 H12 L15,4 V15 H1 V1 Z M4,1 V6 H11 V1 M4,15 V9 H12 V15",
        ["paste"]="M5,3 H2 V15 H14 V3 H11 M5,1 H11 V5 H5 Z M5,8 H11 M5,11 H10",
        ["csv"]="M3,1 H10 L14,5 V15 H3 Z M6,8 H11 M6,11 H11 M8,7 V13",
        ["export"]="M2,9 V14 H14 V9 M8,11 V1 M4,5 L8,1 12,5",
        ["fit"]="M1,6 V1 H6 M10,1 H15 V6 M15,10 V15 H10 M6,15 H1 V10",
        ["plus"]="M8,2 V14 M2,8 H14", ["minus"]="M2,8 H14",
        ["collapse"]="M11,3 L6,8 11,13 M2,2 V14", ["expand"]="M6,3 L11,8 6,13",
        ["profile"]="M1,3 L5,9 8,13 11,7 15,2 M1,15 H15",
        ["long"]="M1,3 L5,6 9,7 15,13 M1,15 H15",
        ["curve"]="M1,15 V1 M1,15 H15 M3,13 C9,12 7,5 14,2",
        ["area"]="M1,15 V1 M1,15 H15 M3,13 L6,9 10,6 14,2 M3,13 H14 V2",
        ["speed"]="M2,12 A7,7 0 1 1 14,12 M8,8 L12,4 M4,12 H12",
        ["epure"]="M3,1 V15 M3,3 L10,5 14,9 10,13 H3",
        ["width"]="M1,15 V1 M1,15 H15 M3,13 L7,10 10,5 H14",
        ["measure"]="M1,5 L5,1 15,11 11,15 Z M5,5 L7,3 M8,8 L10,6 M11,11 L13,9",
        ["settings"]="M1,4 H15 M1,12 H15 M5,1 V7 M11,9 V15",
        ["moon"]="M12,1 A7,7 0 1 0 15,10 A7,7 0 0 1 12,1",
        ["sun"]="M8,4 A4,4 0 1 0 8,12 A4,4 0 1 0 8,4 M8,0 V2 M8,14 V16 M0,8 H2 M14,8 H16 M2,2 L3.5,3.5 M12.5,12.5 L14,14",
        ["undo"]="M5,2 L1,6 5,10 M1,6 H10 C16,6 16,14 10,14",
        ["redo"]="M11,2 L15,6 11,10 M15,6 H6 C0,6 0,14 6,14",
        ["check"]="M2,8 L6,12 14,3", ["close"]="M3,3 L13,13 M13,3 L3,13",
        ["select"]="M3,1 L13,9 8,10 6,15 Z",
        ["pan"]="M5,8 V3 A1,1 0 0 1 7,3 V7 V1 A1,1 0 0 1 9,1 V7 V3 A1,1 0 0 1 11,3 V8 V5 A1,1 0 0 1 13,5 V11 L10,15 H6 L2,10 V7 Z",
        ["layers"]="M8,1 L15,5 8,9 1,5 Z M1,8 L8,12 15,8 M1,11 L8,15 15,11",
        ["table"]="M1,1 H15 V15 H1 Z M1,5 H15 M6,1 V15 M1,10 H15",
        ["info"]="M8,1 A7,7 0 1 0 8,15 A7,7 0 1 0 8,1 M8,7 V12 M8,4 V5"
    }.ToDictionary(p => p.Key, p => { var g = Geometry.Parse(p.Value); g.Freeze(); return g; });
    public AppIcon() { Width = Height = 16; IsHitTestVisible = false; }
    protected override void OnRender(DrawingContext dc)
    {
        dc.PushTransform(new ScaleTransform(ActualWidth / 16, ActualHeight / 16));
        var pen = new Pen(Foreground ?? UiTheme.Brush("Muted"), 1.35) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(null, pen, Shapes.GetValueOrDefault(Kind, Shapes["info"])); dc.Pop();
    }
}
