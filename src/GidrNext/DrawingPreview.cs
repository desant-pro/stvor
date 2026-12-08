using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace GidrNext;

public sealed class PreviewPointEventArgs(int index) : EventArgs { public int Index { get; } = index; }

/// <summary>Draws the unchanged engineering scene with presentation-only colours and interaction overlays.</summary>
public sealed class DrawingPreview : FrameworkElement
{
    DrawingScene? scene;
    double zoom=1;
    Vector pan;
    Point? drag;
    int hovered=-1, selected=-1;
    bool themeSubscribed;
    public event EventHandler<PreviewPointEventArgs>? PointSelected;
    public DrawingScene? Scene { get=>scene; set {scene=value;hovered=-1;InvalidateVisual();} }
    public IReadOnlyList<SurveyPoint> SourcePoints { get; set; } = Array.Empty<SurveyPoint>();
    public int SelectedPointIndex { get=>selected; set {selected=value;InvalidateVisual();} }
    public bool PanMode { get; set; }
    public bool SheetMode { get; set; } = true;
    public double? WaterLevel { get; set; }
    public string Caption { get; set; } = "";
    public string ScaleCaption { get; set; } = "";
    public string XAxisTitle { get; set; } = "Расстояние, м";
    public string YAxisTitle { get; set; } = HeightReference.ElevationAxis;
    bool WorkingView=>!SheetMode&&Bed is {} bed&&SourcePoints.Count==bed.Points.Count&&SourcePoints.Count>1;
    bool showGrid=true,showPoints=true,showWater=true,showDesignWater=true,showFooter=true;
    public bool ShowGrid {get=>showGrid;set{showGrid=value;InvalidateVisual();}}
    public bool ShowPoints {get=>showPoints;set{showPoints=value;InvalidateVisual();}}
    public bool ShowWater {get=>showWater;set{showWater=value;InvalidateVisual();}}
    public bool ShowDesignWater {get=>showDesignWater;set{showDesignWater=value;InvalidateVisual();}}
    public bool ShowFooter {get=>showFooter;set{showFooter=value;InvalidateVisual();}}
    public double ZoomFactor=>zoom;
    public DrawingPreview()
    {
        ClipToBounds=true;Focusable=true;Cursor=Cursors.Cross;
        ToolTip="Колесо — масштаб; перетаскивание — перемещение; клик по точке — выбрать; «Вписать» — весь чертёж";
        Loaded+=(_,_)=>{if(!themeSubscribed){UiTheme.Changed+=ThemeChanged;themeSubscribed=true;}};
        Unloaded+=(_,_)=>{if(themeSubscribed){UiTheme.Changed-=ThemeChanged;themeSubscribed=false;}};
        MouseWheel+=(_,e)=>{ZoomBy(e.Delta>0?1.15:1/1.15,e.GetPosition(this));e.Handled=true;};
        MouseLeftButtonDown+=(_,e)=>
        {
            Focus();
            if(!PanMode&&TrySelectPoint(e.GetPosition(this))){e.Handled=true;return;}
            drag=e.GetPosition(this);CaptureMouse();Cursor=Cursors.SizeAll;e.Handled=true;
        };
        MouseMove+=(_,e)=>
        {
            var now=e.GetPosition(this);
            if(drag is Point old&&e.LeftButton==MouseButtonState.Pressed){pan+=now-old;drag=now;InvalidateVisual();return;}
            int hit=PanMode?-1:HitTestPoint(now);
            if(hit!=hovered){hovered=hit;Cursor=hit>=0?Cursors.Hand:PanMode?Cursors.SizeAll:Cursors.Cross;InvalidateVisual();}
        };
        MouseLeave+=(_,_)=>{hovered=-1;InvalidateVisual();};
        MouseLeftButtonUp+=(_,_)=>{drag=null;ReleaseMouseCapture();Cursor=PanMode?Cursors.SizeAll:Cursors.Cross;};
        LostMouseCapture+=(_,_)=>drag=null;
    }
    void ThemeChanged(object? sender,EventArgs e)=>InvalidateVisual();
    public void Fit(){zoom=1;pan=new();InvalidateVisual();}
    public void ZoomBy(double factor,Point? anchor=null)
    {
        if(!double.IsFinite(factor)||factor<=0)return;
        Point fixedPoint=anchor??new(ActualWidth/2,ActualHeight/2);
        var before=Transform();
        var world=new ScenePoint((fixedPoint.X-before.X)/before.Scale,(before.Y-fixedPoint.Y)/before.Scale);
        zoom=Math.Clamp(zoom*factor,.15,20);
        var after=Transform();pan+=fixedPoint-Map(world,after);InvalidateVisual();
    }
    (double Scale,double X,double Y) Transform()
    {
        if(scene==null)return (1,0,0);
        if(WorkingView)
        {
            var b=PlotBounds();double width=Math.Max(1,ActualWidth-100),height=Math.Max(1,ActualHeight-170);
            double scale=Math.Max(.001,Math.Min(width/Math.Max(1,b.MaxX-b.MinX),height/Math.Max(1,b.MaxY-b.MinY))*zoom);
            return(scale,60+(width-(b.MaxX-b.MinX)*scale)/2-b.MinX*scale+pan.X,48+(height-(b.MaxY-b.MinY)*scale)/2+b.MaxY*scale+pan.Y);
        }
        var bounds=scene.Bounds;
        double fitted=Math.Max(.001,Math.Min(Math.Max(1,ActualWidth-40)/Math.Max(1,bounds.Width),Math.Max(1,ActualHeight-40)/Math.Max(1,bounds.Height))*zoom);
        return(fitted,(ActualWidth-bounds.Width*fitted)/2-bounds.MinX*fitted+pan.X,(ActualHeight-bounds.Height*fitted)/2+bounds.MaxY*fitted+pan.Y);
    }
    (double MinX,double MinY,double MaxX,double MaxY) PlotBounds()
    {
        var data=scene!.Entities.OfType<SceneLine>().Where(l=>l.Layer is "GRID" or "AXES").SelectMany(l=>new[]{l.Start,l.End}).Concat(Bed!.Points).ToArray();
        return(data.Min(p=>p.X),data.Min(p=>p.Y),data.Max(p=>p.X),data.Max(p=>p.Y));
    }
    static Point Map(ScenePoint p,(double Scale,double X,double Y) t)=>new(t.X+p.X*t.Scale,t.Y-p.Y*t.Scale);
    ScenePolyline? Bed=>scene?.Entities.OfType<ScenePolyline>().FirstOrDefault(p=>p.Layer is "BED" or "PROFILE");
    public Point? PointPosition(int index)
    {
        var bed=Bed;if(!ShowPoints||bed==null||bed.Points.Count!=SourcePoints.Count||index<0||index>=SourcePoints.Count)return null;
        return Map(bed.Points[index],Transform());
    }
    public int HitTestPoint(Point position)
    {
        var bed=Bed;if(!ShowPoints||bed==null||bed.Points.Count!=SourcePoints.Count)return -1;
        var t=Transform();double closest=100;int result=-1;
        for(int i=0;i<bed.Points.Count;i++){double distance=(Map(bed.Points[i],t)-position).LengthSquared;if(distance<=closest){closest=distance;result=i;}}
        return result;
    }
    public bool TrySelectPoint(Point position)
    {
        int hit=HitTestPoint(position);if(hit<0)return false;
        SelectedPointIndex=hit;PointSelected?.Invoke(this,new(hit));return true;
    }
    bool Visible(SceneEntity e)
    {
        if(WorkingView)
        {
            if(e.Layer=="TABLE"||e.Layer=="PROFILE_FOOTER"||e.Layer.StartsWith("FOOTER",StringComparison.Ordinal))return false;
            if(e is SceneText text)
            {
                if(text.Layer=="ANNOTATION"&&text.Text==HeightReference.ElevationAxis)return false;
                var b=PlotBounds();if(text.Position.Y<b.MinY-8||text.Position.Y>b.MaxY+5)return false;
            }
        }
        if(!ShowGrid&&e.Layer=="GRID")return false;
        if(!ShowWater&&e.Layer.StartsWith("WATER",StringComparison.Ordinal))return false;
        if(!ShowDesignWater&&e.Layer.StartsWith("DESIGN_WATER",StringComparison.Ordinal))return false;
        if(!ShowFooter&&(e.Layer.StartsWith("FOOTER",StringComparison.Ordinal)||e.Layer=="PROFILE_FOOTER"||e.Layer=="TABLE"))return false;
        if(!ShowPoints&&e.Layer=="MARKERS")return false;
        return true;
    }
    static string Role(string layer)=>layer switch
    {
        "BED" or "PROFILE"=>"Bed", "GRID"=>"Grid", "TABLE"=>"Muted",
        "WATER" or "WATER_LEVEL_TEXT" or "DESIGN_WATER" or "DESIGN_WATER_TEXT"=>"Hydro",
        "WATER_LEVEL"=>"Muted", "EPURE" or "ISOTACHS" or "MEAN_VELOCITY" or "EPURE_POINTS" or "MEAN_POINTS"=>"Hydro",
        "EPURE_FILL"=>"WaterFill", "EPURE_GUIDES" or "EPURE_MUTED"=>"Muted",
        "MORPH_SECTORS" or "SECTIONS"=>"Muted", _=>"Text"
    };
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);dc.DrawRectangle(UiTheme.Brush("Background"),null,new Rect(0,0,ActualWidth,ActualHeight));
        if(scene==null||ActualWidth<10||ActualHeight<10)return;
        var t=Transform();
        if(ShowWater&&!scene.Entities.OfType<ScenePolyline>().Any(p=>p.Filled&&p.Layer=="EPURE_FILL"))DrawWaterFill(dc,t);
        foreach(var entity in scene.Entities.Where(Visible).OrderBy(e=>e is ScenePolyline {Filled:true,Layer:"EPURE_FILL"}?-1:e.Layer=="GRID"?0:e is SceneText?2:1))
        {
            var brush=UiTheme.Brush(Role(entity.Layer));
            var pen=new Pen(brush,entity.Layer is "PROFILE" or "BED" or "EPURE" or "MEAN_VELOCITY"?1.8:entity.Layer is "WATER" or "ISOTACHS"?1.4:entity.Layer=="CURVE"?1:.65);
            if(entity.Layer=="EPURE_GUIDES")pen.DashStyle=DashStyles.Dot;
            switch(entity)
            {
                case SceneLine line:dc.DrawLine(pen,Map(line.Start,t),Map(line.End,t));break;
                case ScenePolyline poly when poly.Points.Count>0:
                    var geometry=new StreamGeometry();
                    using(var ctx=geometry.Open()){ctx.BeginFigure(Map(poly.Points[0],t),poly.Filled,poly.Closed);ctx.PolyLineTo(poly.Points.Skip(1).Select(p=>Map(p,t)).ToArray(),true,false);}
                    geometry.Freeze();dc.DrawGeometry(poly.Filled?brush:null,poly.Filled?null:pen,geometry);break;
                case SceneText text:
                    double size=WorkingView?Math.Clamp(text.Height*t.Scale*1.3,9,12):Math.Max(.5,text.Height*t.Scale*1.3);
                    var font=new Typeface((FontFamily)(TryFindResource(char.IsDigit(text.Text.FirstOrDefault())?"MonoFont":"UiFont")??new FontFamily("Segoe UI")),FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
                    var ft=new FormattedText(text.Text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,font,size,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip);
                    var pos=Map(text.Position,t);
                    if(WorkingView&&text.Layer=="ANNOTATION")
                    {
                        var b=PlotBounds();if(text.Position.Y>=b.MinY&&text.Position.X<b.MinX)pos.X=52-ft.WidthIncludingTrailingWhitespace;
                    }
                    dc.PushTransform(new RotateTransform(-text.Rotation,pos.X,pos.Y));dc.DrawText(ft,new(pos.X-(text.RightAligned?ft.WidthIncludingTrailingWhitespace:0),pos.Y-ft.Baseline));dc.Pop();break;
            }
        }
        if(WorkingView)DrawWorkspaceFurniture(dc);
        DrawPointOverlay(dc,t);
    }
    void DrawWorkspaceFurniture(DrawingContext dc)
    {
        void Text(string text,double x,double y,double size,string role="Muted",double width=0)
        {
            var ft=new FormattedText(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),size,UiTheme.Brush(role),VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if(width>0){ft.MaxTextWidth=width;ft.MaxTextHeight=size+5;ft.Trimming=TextTrimming.CharacterEllipsis;}dc.DrawText(ft,new Point(x,y));
        }
        Text(Caption,16,12,12,"Text",Math.Max(80,ActualWidth-190));
        Text(YAxisTitle,16,38,10,"Muted",Math.Min(185,Math.Max(80,ActualWidth-32)));
        if(ActualWidth>500)Text(ScaleCaption,210,38,10,"Muted",ActualWidth-226);
        var plot=PlotBounds();var bottom=Map(new(plot.MinX,plot.MinY),Transform());
        Text(XAxisTitle,Math.Max(60,ActualWidth/2-58),bottom.Y+24,10,"Muted",Math.Max(80,ActualWidth/2-24));
        if(!ShowFooter||ActualWidth<250||ActualHeight<240)return;
        if(ActualWidth<420){Text($"Точек: {SourcePoints.Count} · подвал в «Лист DXF»",16,ActualHeight-28,10,"Muted",ActualWidth-32);return;}
        int count=Math.Min(12,SourcePoints.Count);double left=16,top=ActualHeight-76,labelWidth=108,width=ActualWidth-32,cell=(width-labelWidth)/count;
        dc.DrawRoundedRectangle(UiTheme.Brush("Surface"),null,new Rect(left,top,width,60),4,4);
        string[] labels={"Отметка, м БС 77 г.","Расстояние, м","Глубина, м"};
        for(int row=0;row<3;row++)
        {
            if(row>0)dc.DrawLine(new(UiTheme.Brush("Border"),.6),new(left,top+row*20),new(left+width,top+row*20));
            Text(labels[row],left+6,top+row*20+5,9,"Muted",labelWidth-8);
            for(int i=0;i<count;i++)
            {
                int index=SourcePoints.Count<=12?i:(int)Math.Round(i*(SourcePoints.Count-1d)/(count-1));var point=SourcePoints[index];
                string value=row==0?HydroNumbers.Level(point.Elevation):row==1?HydroNumbers.Format(point.Distance):WaterLevel.HasValue?HydroNumbers.Format(Math.Max(0,WaterLevel.Value-point.Elevation),HydroQuantity.Depth):"—";
                Text(value,left+labelWidth+i*cell+3,top+row*20+5,9,"Muted",Math.Max(1,cell-6));
            }
        }
        if(SourcePoints.Count>12)Text($"Показаны 12 точек из {SourcePoints.Count} · полный подвал — в режиме «Лист DXF»",left,top-18,9,"Muted",width);
    }
    void DrawWaterFill(DrawingContext dc,(double Scale,double X,double Y) t)
    {
        var bed=Bed;var water=scene?.Entities.OfType<SceneLine>().FirstOrDefault(l=>l.Layer=="WATER");
        if(bed==null||water==null)return;
        double level=water.Start.Y;
        List<ScenePoint> run=new();
        void Flush()
        {
            if(run.Count<2){run.Clear();return;}
            var geometry=new StreamGeometry();using(var ctx=geometry.Open())
            {
                ctx.BeginFigure(Map(new(run[0].X,level),t),true,true);
                ctx.PolyLineTo(run.Select(p=>Map(p,t)).Append(Map(new(run[^1].X,level),t)).ToArray(),true,false);
            }
            geometry.Freeze();dc.DrawGeometry(UiTheme.Brush("WaterFill"),null,geometry);run.Clear();
        }
        for(int i=1;i<bed.Points.Count;i++)
        {
            var a=bed.Points[i-1];var b=bed.Points[i];
            if(a.Y>=level&&b.Y>=level){Flush();continue;}
            ScenePoint atLevel=a.Y==b.Y?a:new(a.X+(b.X-a.X)*(level-a.Y)/(b.Y-a.Y),level);
            if(a.Y>=level){Flush();run.Add(atLevel);run.Add(b);}
            else{if(run.Count==0)run.Add(a);run.Add(b.Y>=level?atLevel:b);if(b.Y>=level)Flush();}
        }
        Flush();
    }
    void DrawPointOverlay(DrawingContext dc,(double Scale,double X,double Y) t)
    {
        var bed=Bed;if(!ShowPoints||bed==null||bed.Points.Count!=SourcePoints.Count)return;
        for(int i=0;i<bed.Points.Count;i++)
        {
            var point=Map(bed.Points[i],t);
            if(point.X<0||point.X>ActualWidth||point.Y<0||point.Y>ActualHeight)continue;
            bool active=i==selected||i==hovered;
            dc.DrawEllipse(UiTheme.Brush(active?"Interactive":"Bed"),active?new Pen(UiTheme.Brush("Background"),2):null,point,active?5:2.5,active?5:2.5);
            if(!active||i!=(hovered>=0?hovered:selected)||(ActualWidth<360&&hovered<0))continue;
            var data=SourcePoints[i];
            string label=$"{data.Label} / {data.SectorCaption}\nX {HydroNumbers.Format(data.Distance)} м · Z {HydroNumbers.Level(data.Elevation)} м БС 77 г.";
            var ft=new FormattedText(label,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),11,UiTheme.Brush("Text"),VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double width=Math.Min(ActualWidth-16,Math.Max(190,ft.Width+24)),height=ft.Height+20;
            ft.MaxTextWidth=Math.Max(1,width-24);
            double x=Math.Clamp(point.X+16,8,Math.Max(8,ActualWidth-width-8)),y=Math.Clamp(point.Y-height-12,8,Math.Max(8,ActualHeight-height-8));
            dc.DrawRoundedRectangle(UiTheme.Brush("Elevated"),new Pen(UiTheme.Brush("Interactive"),1),new Rect(x,y,width,height),8,8);
            dc.DrawText(ft,new Point(x+12,y+10));
        }
    }
}

