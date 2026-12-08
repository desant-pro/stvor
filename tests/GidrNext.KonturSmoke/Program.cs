using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GidrNext;

internal static class Program
{
    [STAThread] static void Main()
    {
        var output=Path.GetFullPath("output/kontur-implementation/checks");Directory.CreateDirectory(output);
        int checks=0;
        void Check(bool value,string message){checks++;if(!value)throw new Exception(message);}
        object? Call(object target,string method,params object[] args)=>target.GetType().GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(target,args);
        T Field<T>(object target,string name)=>(T)target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(target)!;
        T Control<T>(MainWindow window,string name)=>(T)window.FindName(name);
        var app=new App();app.InitializeComponent();
        var window=new MainWindow();window.Show();
        void Layout(int width=1600,int height=900)
        {
            var body=(FrameworkElement)window.Content;body.Width=body.Height=double.NaN;
            window.Width=width+16;window.Height=height+40;window.UpdateLayout();
            window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);window.UpdateLayout();
        }
        void Render(string name,int width=1600,int height=900)
        {
            Layout(width,height);var body=(FrameworkElement)window.Content;
            var bmp=new RenderTargetBitmap((int)Math.Ceiling(body.ActualWidth),(int)Math.Ceiling(body.ActualHeight),96,96,PixelFormats.Pbgra32);bmp.Render(body);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using var stream=File.Create(Path.Combine(output,name+".png"));encoder.Save(stream);
        }
        Layout();
        var preview=Control<DrawingPreview>(window,"Preview");
        Check(UiTheme.Current.IsDark,"Dark is the default engineering theme");
        Check(!Control<Button>(window,"ExportButton").IsEnabled,"Empty project disables export with an explanation");
        Check(Control<TextBox>(window,"WaterInput").Text=="","Absent water level stays empty");
        Render("01-empty-dark");
        Call(window,"ImportText","0;77\n10;76\n20;74\n30;72.5\n40;72\n50;72.5\n60;74\n70;76\n80;77");
        Control<TextBox>(window,"WaterInput").Text="75,5";Call(window,"SettingsChanged",Control<TextBox>(window,"WaterInput"),new RoutedEventArgs());
        var profile=Field<WorkspaceFile>(window,"workspace").Charts[0];
        SectorMarkup.Mark(profile,2,6,TerrainKind.Channel);profile.DefaultSlope=.001;
        foreach(var point in profile.Points.Where(p=>p.SectionStart!=null))point.SectionStart!.RoughnessN=point.SectionStart.Kind==TerrainKind.Channel?.04:.05;
        Call(window,"RefreshDrawing");Layout();
        Check(preview.Scene!=null&&Control<Button>(window,"ExportButton").IsEnabled,"Valid profile enables export");
        var metrics=Hydraulics.Calculate(profile);
        Check(Math.Abs(metrics.Area-121.25)<1e-10&&Math.Abs(metrics.WetWidth-55)<1e-10&&metrics.MaxDepth==3.5,"Demonstration metrics match geometry");
        string source=JsonSerializer.Serialize(Field<WorkspaceFile>(window,"workspace"));
        string dxf=DxfExport.ToDxf(preview.Scene!);
        Check(preview.ScaleCaption.Contains("МГ 1:")&&preview.ScaleCaption.Contains("МВ 1:"),"Working profile exposes both physical drawing scales");
        Control<CheckBox>(window,"SheetViewCheck").IsChecked=true;Call(window,"ToggleSheetView",window,new RoutedEventArgs());Layout();
        Check(preview.SheetMode&&DxfExport.ToDxf(preview.Scene!)==dxf,"Full sheet view preserves the original DXF scene");
        Render("10-dxf-sheet");
        Control<CheckBox>(window,"SheetViewCheck").IsChecked=false;Call(window,"ToggleSheetView",window,new RoutedEventArgs());
        preview.ZoomBy(1.15);Check(preview.ZoomFactor>1,"Zoom action increases the view scale");preview.Fit();Check(preview.ZoomFactor==1,"Fit resets the view transform");
        var pointPosition=preview.PointPosition(4);Check(pointPosition.HasValue,"A survey point has a projected position");
        Check(preview.TrySelectPoint(pointPosition!.Value),"Point selection uses actual projected coordinates");
        var grid=Control<DataGrid>(window,"PointsGrid");Check(ReferenceEquals(grid.SelectedItem,profile.Points[4]),"Selecting the drawing selects the matching table row");
        grid.SelectedItem=profile.Points[2];Check(preview.SelectedPointIndex==2,"Selecting the table updates the drawing");
        Render("02-profile-dark");
        preview.ShowGrid=preview.ShowWater=preview.ShowFooter=preview.ShowDesignWater=preview.ShowPoints=false;
        Render("03-layer-visibility");
        Check(!preview.TrySelectPoint(pointPosition.Value),"Hidden points cannot be selected");
        Check(DxfExport.ToDxf(preview.Scene!)==dxf,"Layer visibility never changes the export scene or DXF");
        preview.ShowGrid=preview.ShowWater=preview.ShowFooter=preview.ShowDesignWater=preview.ShowPoints=true;
        UiTheme.SetDark(false);Layout();
        Check(((SolidColorBrush)UiTheme.Brush("Background")).Color==Color.FromRgb(243,247,246),"Light palette is active");
        Check(Control<Border>(window,"LightLogoPanel").Visibility==Visibility.Visible&&Control<Image>(window,"BrandLogo").Visibility==Visibility.Collapsed,"Light mode uses the original logo");
        Check(DxfExport.ToDxf(preview.Scene!)==dxf,"Changing theme preserves DXF byte for byte");
        Render("04-profile-light");
        UiTheme.SetDark(true);Call(window,"ToggleSidebar",window,new RoutedEventArgs());Layout(1920,1080);
        Check(Control<ColumnDefinition>(window,"SidebarColumn").Width.Value==64,"Navigation collapses to 64 px");
        Check(Control<Image>(window,"BrandEmblem").Visibility==Visibility.Visible,"Collapsed navigation shows the compact emblem");
        Render("05-collapsed-1920",1920,1080);
        Call(window,"ToggleSidebar",window,new RoutedEventArgs());Layout(1100,700);
        Check(preview.ActualWidth>=240&&preview.ActualHeight>120,"Drawing remains usable at the minimum window size");
        Render("06-minimum-1100",1100,700);
        Check(JsonSerializer.Serialize(Field<WorkspaceFile>(window,"workspace"))==source,"Theme, selection, layers, zoom and navigation do not change project data");
        Check(Control<Image>(window,"BrandLogo").Source.Width>0,"Dark adapted logo loads from application resources");
        foreach(string font in new[]{"UiFont","MonoFont"})
        {
            var family=(FontFamily)app.FindResource(font);var face=new Typeface(family,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
            Check(face.TryGetGlyphTypeface(out var glyph),font+" resolves to a usable font");
            Console.WriteLine(font+": "+string.Join(", ",glyph!.FamilyNames.Values.Distinct()));
        }
        var dialog=new ProfileSheetWindow(profile,Field<WorkspaceFile>(window,"workspace").Ratings);dialog.Show();dialog.UpdateLayout();window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);dialog.UpdateLayout();
        var image=new RenderTargetBitmap((int)dialog.ActualWidth,(int)dialog.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(dialog);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using(var stream=File.Create(Path.Combine(output,"07-profile-sheet.png")))png.Save(stream);dialog.Hide();
        var choice=typeof(MainWindow).Assembly.GetType("GidrNext.RoughnessPicker")!;var rough=(Window)Activator.CreateInstance(choice,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object?[]{"Русло",.04},CultureInfo.InvariantCulture)!;rough.Show();rough.UpdateLayout();window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);rough.UpdateLayout();
        image=new RenderTargetBitmap((int)rough.ActualWidth,(int)rough.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(rough);png=new();png.Frames.Add(BitmapFrame.Create(image));using(var stream=File.Create(Path.Combine(output,"08-roughness.png")))png.Save(stream);rough.Hide();
        Render("09-final-dark");window.Hide();
        Console.WriteLine($"PASS: {checks} KONTUR UI assertions. Screenshots: {output}");
    }
}
