using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GidrNext;

public partial class MainWindow
{
    bool sidebarCollapsed;
    readonly DispatcherTimer toastTimer=new(){Interval=TimeSpan.FromSeconds(5)};
    void InitializeDesign()
    {
        Preview.SheetMode=false;
        UiTheme.Changed+=DesignThemeChanged;
        Closed+=(_,_)=>{UiTheme.Changed-=DesignThemeChanged;toastTimer.Stop();};
        Preview.PointSelected+=(_,e)=>
        {
            if(e.Index<0||e.Index>=points.Count||IsLinkedView)return;
            if(!CommitGrid()){Preview.SelectedPointIndex=PointsGrid.SelectedItem is SurveyPoint active?points.IndexOf(active):-1;return;}
            PointsGrid.SelectedItem=points[e.Index];PointsGrid.ScrollIntoView(points[e.Index]);
        };
        PreviewKeyDown+=HandleWorkspaceShortcut;
        toastTimer.Tick+=(_,_)=>{toastTimer.Stop();ToastHost.Visibility=Visibility.Collapsed;};
        DesignThemeChanged(this,EventArgs.Empty);
    }
    void DesignThemeChanged(object? sender,EventArgs e)
    {
        if(ThemeLabel==null)return;
        ThemeLabel.Text=UiTheme.Current.Name;ThemeIcon.Kind=UiTheme.Current.IsDark?"moon":"sun";
        BrandLogo.Visibility=UiTheme.Current.IsDark?Visibility.Visible:Visibility.Collapsed;
        LightLogoPanel.Visibility=UiTheme.Current.IsDark?Visibility.Collapsed:Visibility.Visible;
        Preview.InvalidateVisual();
    }
    private void ToggleTheme(object sender,RoutedEventArgs e)=>UiTheme.SetDark(!UiTheme.Current.IsDark);
    private void ToggleSidebar(object sender,RoutedEventArgs e)
    {
        sidebarCollapsed=!sidebarCollapsed;SidebarColumn.Width=new GridLength(sidebarCollapsed?64:216);
        BrandWordmark.Visibility=ProjectCard.Visibility=sidebarCollapsed?Visibility.Collapsed:Visibility.Visible;
        BrandEmblem.Visibility=sidebarCollapsed?Visibility.Visible:Visibility.Collapsed;
        void Visit(DependencyObject node)
        {
            if(node is FrameworkElement {Tag:"NavLabel"} label)label.Visibility=sidebarCollapsed?Visibility.Collapsed:Visibility.Visible;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)Visit(VisualTreeHelper.GetChild(node,i));
        }
        Visit((DependencyObject)SidebarToggle.Parent); // footer labels
        Visit((DependencyObject)BrandWordmark.Parent);
        foreach(var item in ChartTypes.Items.OfType<ListBoxItem>())if(item.Content is DependencyObject content)Visit(content);
        // Nav buttons and section headings can be virtualised by the scroll host.
        Visit((DependencyObject)((FrameworkElement)BrandWordmark.Parent).Parent);
        SidebarToggleIcon.Kind=sidebarCollapsed?"expand":"collapse";
        SidebarToggle.ToolTip=sidebarCollapsed?"Развернуть навигацию":"Свернуть навигацию";
    }
    void UpdateWorkspaceChrome()
    {
        if(Preview==null||ExportButton==null)return;
        Preview.SourcePoints=!IsLinkedView&&current.Kind=="Profile"?points:Array.Empty<SurveyPoint>();
        Preview.WaterLevel=current.WaterLevel;Preview.Caption=current.Title;
        Preview.XAxisTitle=current.XAxisTitle;Preview.YAxisTitle=current.YAxisTitle;
        if(Preview.SourcePoints.Count==0)Preview.SelectedPointIndex=-1;
        DrawingScaleCaption.Text=$"{current.PaperSize} · МГ 1:{F(current.HorizontalScale)} / МВ 1:{F(current.VerticalScale)}";
        Preview.ScaleCaption=DrawingScaleCaption.Text;
        SectionCaption.Text=chartIndex<2?"ГРАФИКИ / МОРФОСТВОР":"ГРАФИКИ / СВЯЗАННЫЙ ИСТОЧНИК";
        SectorHelp.Visibility=chartIndex==0?Visibility.Visible:Visibility.Collapsed;
        EmptyHintHost.Visibility=EmptyHint.Visibility;
        ExportButton.IsEnabled=Preview.Scene!=null&&!HasErrors(PointsGrid);
        ExportButton.ToolTip=ExportButton.IsEnabled?"Экспорт AutoCAD DXF · Ctrl+E":"Для экспорта нужны корректные исходные данные и построенный чертёж";
        DirtyLabel.Text=Title.EndsWith(" *",StringComparison.Ordinal)?"Есть несохранённые изменения":"Все изменения сохранены";
        Preview.InvalidateVisual();
    }
    private void PointSelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(Preview==null)return;
        int index=PointsGrid.SelectedItem is SurveyPoint point?points.IndexOf(point):-1;
        Preview.SelectedPointIndex=index;
        SelectionCaption.Text=index>=0?$"Точка {points[index].Label} · X {F(points[index].Distance)} м":"";
    }
    private void ToggleLayers(object sender,RoutedEventArgs e)=>LayersPopup.IsOpen=!LayersPopup.IsOpen;
    private void ToggleSheetView(object sender,RoutedEventArgs e){Preview.SheetMode=SheetViewCheck.IsChecked==true;Preview.Fit();}
    private void DrawingLayersChanged(object sender,RoutedEventArgs e)
    {
        Preview.ShowGrid=ShowGridCheck.IsChecked==true;Preview.ShowPoints=ShowPointsCheck.IsChecked==true;
        Preview.ShowWater=ShowWaterCheck.IsChecked==true;Preview.ShowDesignWater=ShowDesignWaterCheck.IsChecked==true;Preview.ShowFooter=ShowFooterCheck.IsChecked==true;
    }
    private void SelectDrawingPoint(object sender,RoutedEventArgs e){Preview.PanMode=false;Preview.Cursor=Cursors.Cross;SelectTool.SetResourceReference(Control.BorderBrushProperty,"Kontur.Interactive");PanTool.SetResourceReference(Control.BorderBrushProperty,"Kontur.ControlBorder");}
    private void PanDrawing(object sender,RoutedEventArgs e){Preview.PanMode=true;Preview.Cursor=Cursors.SizeAll;PanTool.SetResourceReference(Control.BorderBrushProperty,"Kontur.Interactive");SelectTool.SetResourceReference(Control.BorderBrushProperty,"Kontur.ControlBorder");}
    private void ZoomDrawingIn(object sender,RoutedEventArgs e)=>Preview.ZoomBy(1.15);
    private void ZoomDrawingOut(object sender,RoutedEventArgs e)=>Preview.ZoomBy(1/1.15);
    private void CloseToast(object sender,RoutedEventArgs e){toastTimer.Stop();ToastHost.Visibility=Visibility.Collapsed;}
    void ShowToast(string title,string detail)
    {
        ToastTitle.Text=title;ToastDetail.Text=detail;ToastHost.Visibility=Visibility.Visible;
        toastTimer.Stop();toastTimer.Start();
    }
    void HandleWorkspaceShortcut(object sender,KeyEventArgs e)
    {
        if(e.Handled)return;
        var modifiers=Keyboard.Modifiers;
        if(modifiers==ModifierKeys.Control)
        {
            switch(e.Key)
            {
                case Key.N:NewProject(this,new());break;
                case Key.O:OpenProject(this,new());break;
                case Key.I:if(ImportControls.IsVisible)ImportCsv(this,new());else return;break;
                case Key.E:if(ExportButton.IsEnabled)ExportDxf(this,new());else return;break;
                default:return;
            }
        }
        else if(modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&e.Key==Key.V&&ImportControls.IsVisible)PasteData(this,new());
        else if(modifiers==ModifierKeys.None&&e.Key==Key.F&&Keyboard.FocusedElement is not TextBox)Preview.Fit();
        else return;
        e.Handled=true;
    }
}
