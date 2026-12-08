using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace GidrNext;

// The point rows remain virtualized. Two input controls cover each visible
// sector's parameter columns; their sole data owner is the existing SectorMarker.
internal sealed class MergedSectorCells
{
    readonly DataGrid grid;
    readonly Grid host;
    readonly Canvas overlay=new(){ClipToBounds=true};
    readonly DataGridColumn nColumn,slopeColumn;
    readonly Action<string> status;
    readonly Dictionary<(SectorMarker Sector,bool Slope),Cell> cells=new();
    Project? profile;
    bool enabled,rendering;
    Rect clip;

    public MergedSectorCells(DataGrid grid,Grid host,DataGridColumn nColumn,DataGridColumn slopeColumn,Action<string> status)
    {
        this.grid=grid;this.host=host;this.nColumn=nColumn;this.slopeColumn=slopeColumn;this.status=status;
        Panel.SetZIndex(overlay,5);host.Children.Add(overlay);
        grid.LayoutUpdated+=(_,_)=>Update();grid.Loaded+=(_,_)=>Update();
        overlay.PreviewMouseWheel+=(_,e)=>
        {
            var scroll=Descendants<ScrollViewer>(grid).FirstOrDefault();if(scroll==null)return;
            int lines=SystemParameters.WheelScrollLines;
            if(lines<0){if(e.Delta>0)scroll.PageUp();else scroll.PageDown();}
            else for(int i=0;i<Math.Max(1,Math.Abs(e.Delta)/120)*lines;i++){if(e.Delta>0)scroll.LineUp();else scroll.LineDown();}
            e.Handled=true;
        };
        grid.PreviewKeyDown+=(_,e)=>
        {
            if(!enabled||e.Key is not (Key.Enter or Key.F2)||grid.CurrentItem is not SurveyPoint {Sector:{} sector})return;
            if(grid.CurrentColumn!=nColumn&&grid.CurrentColumn!=slopeColumn)return;
            if(cells.TryGetValue((sector,grid.CurrentColumn==slopeColumn),out var cell)){cell.Input.Focus();e.Handled=true;}
        };
    }
    public bool HasPending=>cells.Values.Any(c=>c.HasPending);
    public void Commit(){foreach(var cell in cells.Values.ToArray())cell.Commit();}
    public void Refresh(Project source,bool enabled)
    {
        if(!ReferenceEquals(profile,source))
        {
            foreach(var cell in cells.Values)cell.Deactivate();cells.Clear();overlay.Children.Clear();
        }
        profile=source;this.enabled=enabled;overlay.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
        Update();
    }
    void Update()
    {
        if(rendering||!enabled||!grid.IsLoaded||host.ActualWidth<=0||host.ActualHeight<=0)return;
        rendering=true;
        try
        {
            var viewport=Descendants<ScrollContentPresenter>(grid).FirstOrDefault();if(viewport==null)return;
            var bounds=viewport.TransformToAncestor(host).TransformBounds(new Rect(viewport.RenderSize));
            if(bounds.Width<=0||bounds.Height<=0)return;
            if(clip!=bounds){clip=bounds;overlay.Clip=new RectangleGeometry(bounds);}
            var groups=new Dictionary<(SectorMarker Sector,bool Slope),Rect>();
            foreach(var row in Descendants<DataGridRow>(grid))
            {
                if(row.Item is not SurveyPoint {Sector:{} sector}||sector.Kind==TerrainKind.Unassigned)continue;
                var rowBounds=row.TransformToAncestor(host).TransformBounds(new Rect(row.RenderSize));
                double top=Math.Max(bounds.Top,rowBounds.Top),bottom=Math.Min(bounds.Bottom,rowBounds.Bottom);
                if(bottom<=top)continue;
                foreach(bool slope in new[]{false,true})
                {
                    var content=(slope?slopeColumn:nColumn).GetCellContent(row.Item);if(content==null)continue;
                    DependencyObject? parent=content;while(parent!=null&&parent is not DataGridCell)parent=VisualTreeHelper.GetParent(parent);
                    if(parent is not DataGridCell dataCell)continue;
                    var cellBounds=dataCell.TransformToAncestor(host).TransformBounds(new Rect(dataCell.RenderSize));
                    if(cellBounds.Right<=bounds.Left||cellBounds.Left>=bounds.Right)continue;
                    var rect=new Rect(cellBounds.Left,top,cellBounds.Width,bottom-top);var key=(sector,slope);
                    if(groups.TryGetValue(key,out var previous))rect=Rect.Union(previous,rect);
                    groups[key]=rect;
                }
            }
            foreach(var key in cells.Keys.ToArray())
            {
                if(groups.ContainsKey(key))continue;
                var cell=cells[key];
                // Invalid, unfinished input remains available to Commit/HasPending
                // even when its sector is scrolled out of view.
                if(cell.HasPending){cell.Frame.Visibility=Visibility.Hidden;continue;}
                cell.Deactivate();overlay.Children.Remove(cell.Frame);cells.Remove(key);
            }
            int order=0;
            foreach(var group in groups.OrderBy(g=>g.Value.Top).ThenBy(g=>g.Value.Left))
            {
                if(!cells.TryGetValue(group.Key,out var cell))
                {cell=new(group.Key.Sector,group.Key.Slope,status);cells.Add(group.Key,cell);overlay.Children.Add(cell.Frame);}
                var rect=group.Value;
                cell.Frame.Visibility=Visibility.Visible;Canvas.SetLeft(cell.Frame,rect.Left);Canvas.SetTop(cell.Frame,rect.Top);
                cell.Frame.Width=rect.Width;cell.Frame.Height=rect.Height;cell.Input.TabIndex=order++;cell.Sync();
            }
        }
        finally{rendering=false;}
    }
    static IEnumerable<T> Descendants<T>(DependencyObject node) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
        {
            var child=VisualTreeHelper.GetChild(node,i);
            if(child is T match)yield return match;
            else foreach(var nested in Descendants<T>(child))yield return nested;
        }
    }
    sealed class Cell
    {
        readonly SectorMarker sector;
        readonly bool slope;
        readonly Action<string> status;
        string baseline="",color="";
        bool active=true,committing,error;
        public Border Frame {get;}
        public TextBox Input {get;}
        string Label=>(slope?"Продольный уклон I, м/м":"Коэффициент шероховатости n")+" · "+sector.Label;
        double? Value=>slope?sector.EffectiveSlope:sector.RoughnessN;
        static string Format(double? value)=>value?.ToString("R",CultureInfo.InvariantCulture)??"";
        public Cell(SectorMarker sector,bool slope,Action<string> status)
        {
            this.sector=sector;this.slope=slope;this.status=status;
            Input=new(){DataContext=sector,TextAlignment=TextAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,
                BorderThickness=new Thickness(0),Background=Brushes.Transparent,Padding=new Thickness(3,2,3,2),FontWeight=FontWeights.SemiBold,MinHeight=0};
            NumericPresentation.SetQuantity(Input,slope?HydroQuantity.Slope:HydroQuantity.General);
            if(!slope)
            {
                Input.IsReadOnly=true;Input.Cursor=Cursors.Hand;
                Input.PreviewMouseRightButtonUp+=(_,e)=>{e.Handled=true;ChooseRoughness();};
                Input.MouseDoubleClick+=(_,e)=>{if(e.ChangedButton==MouseButton.Left){e.Handled=true;ChooseRoughness();}};
                Input.ContextMenuOpening+=(_,e)=>e.Handled=true;
            }
            AutomationProperties.SetAutomationId(Input,slope?"SectorSlope":"SectorRoughness");AutomationProperties.SetName(Input,Label);
            Frame=new(){Child=Input,BorderThickness=new Thickness(1),SnapsToDevicePixels=true,UseLayoutRounding=true};
            Frame.SetResourceReference(Border.BorderBrushProperty,"Kontur.Border");
            Input.SetResourceReference(Control.FontFamilyProperty,"MonoFont");
            Input.SetResourceReference(Control.ForegroundProperty,slope?"Kontur.Text":"Kontur.Interactive");
            Input.LostKeyboardFocus+=(_,_)=>{if(active)TryCommit();};
            Input.GotKeyboardFocus+=(_,_)=>Input.SelectAll();
            Input.PreviewKeyDown+=(_,e)=>
            {
                if(!slope&&(e.Key is Key.Enter or Key.F2 or Key.Space or Key.Apps||e.Key==Key.F10&&Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)))
                {e.Handled=true;ChooseRoughness();}
                else if(e.Key==Key.Escape){Input.Text=baseline;ClearError();e.Handled=true;}
                else if(e.Key is Key.Enter or Key.Tab){bool ok=TryCommit();if(e.Key==Key.Enter||!ok)e.Handled=true;}
            };
            Input.TextChanged+=(_,_)=>{if(error)ClearError();};
            Sync();
        }
        public bool HasPending=>slope&&active&&!committing&&Input.Text!=baseline;
        public void Deactivate()=>active=false;
        public void Sync()
        {
            if(color!=UiTheme.SectorKey(sector.Kind)){color=UiTheme.SectorKey(sector.Kind);Frame.SetResourceReference(Border.BackgroundProperty,color);}
            if(!HasPending&&!Input.IsKeyboardFocusWithin&&!committing){baseline=Format(Value);Input.Text=baseline;}
            if(!error)Frame.ToolTip=Label+(slope?". Значение относится ко всему сектору. Enter — применить; Esc — отменить ввод.":". Правая кнопка мыши или двойной щелчок — выбрать n из таблицы В.9. С клавиатуры: Enter или F2. Значение относится ко всему сектору.");
        }
        void ChooseRoughness()
        {
            if(!active)return;
            var picker=new RoughnessPicker(sector.Label,sector.RoughnessN){Owner=Window.GetWindow(Input)};
            if(picker.ShowDialog()!=true)return;
            sector.RoughnessN=picker.SelectedCoefficient;
            baseline=Format(Value);Input.Text=baseline;ClearError();Sync();
        }
        void ClearError(){error=false;Frame.SetResourceReference(Border.BorderBrushProperty,"Kontur.Border");Frame.ToolTip=Label;}
        bool TryCommit(){try{Commit();return true;}catch(ValidationException ex){status(ex.Message);return false;}}
        public void Commit()
        {
            if(!HasPending)return;
            try
            {
                double? value=string.IsNullOrWhiteSpace(Input.Text)?null:Ui.Number(Input,Label);
                SectorMarkup.ValidateParameter(value,Label);committing=true;
                if(slope)sector.Slope=value;else sector.RoughnessN=value;
                baseline=Format(Value);Input.Text=baseline;ClearError();
            }
            catch(ValidationException ex){error=true;Frame.SetResourceReference(Border.BorderBrushProperty,"Kontur.Error");Frame.ToolTip=ex.Message;throw;}
            finally{committing=false;}
        }
    }
}
