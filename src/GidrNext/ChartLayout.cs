using System.Globalization;
namespace GidrNext;

public static class HeightReference
{
    public static HydroQuantity Quantity(string label) => IsLevelAxis(label)||label.Contains("Отметка")?HydroQuantity.Level:label.Contains("Расход")?HydroQuantity.Discharge:label.Contains("Площадь")?HydroQuantity.Area:label.Contains("Скорость")?HydroQuantity.Velocity:label.Contains("Ширина")?HydroQuantity.Width:label.Contains("Глубина")?HydroQuantity.Depth:HydroQuantity.General;
    public const string System = "БС 77 г.";
    public const string LevelAxis = "H, м БС 77 г.";
    public const string ElevationAxis = "Отметка, м БС 77 г.";
    public static bool IsLevelAxis(string label) => label is "Уровень H, м" or "H, м" or "Отметка уровня воды H, м БС-77" or "H, м БС-77" or LevelAxis;
    // Only recognised built-in labels are upgraded. User-authored axis titles remain intact.
    public static string AxisLabel(string label) => label switch
    {
        "Уровень H, м" or "H, м" or "Отметка уровня воды H, м БС-77" or "H, м БС-77" => LevelAxis,
        "Отметка, м" or "Отметка, м БС-77" => ElevationAxis,
        "Отметка дна, м" or "Отметка дна, м БС-77" => "Отметка дна, м БС 77 г.",
        _ => label
    };
}
public static class HydraulicCharts
{
    // Recognised legacy H-on-X charts are transposed once at the loading boundary.
    // Keep observation order, exact numbers, labels, and physical scale differences.
    public static Project Orient(Project source)
    {
        if(source.Kind!="Curve" || !HeightReference.IsLevelAxis(source.XAxisTitle))return source;
        if(source.YAxisTitle is not ("Расход Q, м³/с" or "Площадь ω, м²" or "Скорость V, м/с" or "Скорость Vср, м/с" or "Ширина B, м"))return source;
        var result=System.Text.Json.JsonSerializer.Deserialize<Project>(System.Text.Json.JsonSerializer.Serialize(source))!;
        foreach(var point in result.Points)(point.Distance,point.Elevation)=(point.Elevation,point.Distance);
        (result.HorizontalScale,result.VerticalScale)=(source.VerticalScale,source.HorizontalScale);
        result.XAxisTitle=source.YAxisTitle;result.YAxisTitle=HeightReference.LevelAxis;
        if(result.Points.Count>=2)
        {
            var range=AxisGrid.Create(result.Points.Min(p=>p.Elevation),result.Points.Max(p=>p.Elevation));
            result.Datum=range.Minimum;
        }
        return result;
    }
}

public static class HydraulicChartDrawing
{
    public static DrawingScene Build(Project project,AxisGrid? levelRange=null,bool legend=true,IReadOnlyList<IReadOnlyList<SurveyPoint>>? runs=null)
    {
        ProjectValidator.Validate(project);
        var entities=new List<SceneEntity>();
        var x=AxisGrid.Horizontal(project.Points.Min(p=>p.Distance),project.Points.Max(p=>p.Distance),4);
        var y=levelRange??AxisGrid.Create(project.Points.Min(p=>p.Elevation),project.Points.Max(p=>p.Elevation));
        double sx=1000/project.HorizontalScale,sy=1000/project.VerticalScale;
        double width=x.Span*sx,axisX=-x.Minimum*sx,bottom=(y.Minimum-project.Datum)*sy,top=(y.Maximum-project.Datum)*sy;
        ScenePoint P(SurveyPoint p)=>new((p.Distance-x.Minimum)*sx,(p.Elevation-project.Datum)*sy);
        void Line(double x1,double y1,double x2,double y2,string layer="AXES")=>entities.Add(new SceneLine(new(x1,y1),new(x2,y2),layer,7));
        void Text(double px,double py,string value,double height=2.2,string layer="ANNOTATION")=>entities.Add(new SceneText(new(px,py),value,height,layer,7));
        Line(0,bottom,width,bottom);Line(axisX,bottom,axisX,top);
        foreach(var tick in y.Values){double py=(tick-project.Datum)*sy;Line(axisX-.7,py,axisX+.7,py);Text(axisX-25,py-.8,HydroNumbers.Level(tick,CultureInfo.InvariantCulture));}
        // The footer is a two-cell band: quantity/units on the left, axis values on the right.
        Line(-28,bottom,width,bottom,"FOOTER");Line(-28,bottom-9,width,bottom-9,"FOOTER");
        Line(-28,bottom,-28,bottom-9,"FOOTER");Line(0,bottom,0,bottom-9,"FOOTER");Line(width,bottom,width,bottom-9,"FOOTER");
        var (quantity,units)=project.XAxisTitle switch {
            "Расход Q, м³/с"=>("Расход воды,","м³/с"),"Площадь ω, м²"=>("Площадь,","м²"),
            "Скорость V, м/с" or "Скорость Vср, м/с"=>("Скорость,","м/с"),"Ширина B, м"=>("Ширина,","м"),
            _=>(project.XAxisTitle,"")};
        Text(-26,bottom-3.4,quantity,2,"FOOTER");Text(-26,bottom-7,units,2,"FOOTER");
        foreach(var tick in x.Values){double px=(tick-x.Minimum)*sx;Line(px,bottom,px,bottom-1);if(width>=18)Text(px-1.5,bottom-6,HydroNumbers.Format(tick,project.XAxisTitle.Contains("Расход")?HydroQuantity.Discharge:project.XAxisTitle.Contains("Площадь")?HydroQuantity.Area:project.XAxisTitle.Contains("Скорость")?HydroQuantity.Velocity:project.XAxisTitle.Contains("Ширина")?HydroQuantity.Width:HydroQuantity.General,CultureInfo.InvariantCulture),2,"FOOTER");}
        Text(axisX-26,top+4,HeightReference.LevelAxis);
        Text(Math.Max(5,width-25),top+4,Title(project));
        var points=project.Points.Select(P).ToArray();
        foreach(var run in runs??[project.Points])
        {
            var segment=run.Select(P).ToArray();
            if(segment.Length>1)entities.Add(new ScenePolyline(project.SmoothCurves?CurveSmoothing.Interpolate(segment):segment,"CURVE",7));
            else if(segment.Length==1){var point=segment[0];Line(point.X-1,point.Y,point.X+1,point.Y,"CURVE");Line(point.X,point.Y-1,point.X,point.Y+1,"CURVE");}
        }
        foreach(var point in points)
            entities.Add(new ScenePolyline([new(point.X-.5,point.Y-.5),new(point.X+.5,point.Y-.5),new(point.X+.5,point.Y+.5),new(point.X-.5,point.Y+.5)],"MARKERS",7,true));
        var scene=new DrawingScene(entities,new(-29,bottom-10,width+4,top+9));
        return legend?AddLegend(scene,[project],$"{project.Title} · {project.River} {project.Date}".Trim()):scene;
    }
    public static string Title(Project project)=>project.XAxisTitle switch {
        "Расход Q, м³/с"=>"Q=f(H)","Площадь ω, м²"=>"ω=f(H)","Скорость V, м/с" or "Скорость Vср, м/с"=>"Vср=f(H)","Ширина B, м"=>"B=f(H)",_=>project.Title};
    public static DrawingScene AddLegend(DrawingScene scene,IReadOnlyList<Project> panels,string caption,IReadOnlyList<string>? details=null)
    {
        double width=panels[0].PaperSize=="A4"?76:95,height=2.1;
        var rows=new List<string>{"Условные обозначения"};
        rows.AddRange(panels.Select(p=>"Кривая "+Title(p)));
        rows.Add("");rows.Add($"Вертикальный масштаб 1 : {panels[0].VerticalScale.ToString("G6",CultureInfo.InvariantCulture)}");
        foreach(var panel in panels)
        {
            string units=panel.XAxisTitle.Contains("м³")?"м³/с":panel.XAxisTitle.Contains("м²")?"м²":panel.XAxisTitle.Contains("Скорость")?"м/с":"м";
            rows.Add($"{Title(panel)}: в 1 см — {(panel.HorizontalScale/100).ToString("G6",CultureInfo.InvariantCulture)} {units}");
        }
        rows.Add("Система высот — "+HeightReference.System);
        if(panels[0].SmoothCurves)rows.Add("Сглаживание через исходные точки");
        if(!string.IsNullOrWhiteSpace(caption))rows.Add(caption);
        if(details!=null)rows.AddRange(details);
        var wrapped=rows.SelectMany(r=>DrawingText.Wrap(r,width,height)).ToArray();
        double x=scene.Bounds.MaxX+10,top=Math.Max(scene.Bounds.MinY+wrapped.Length*4.2+3,Math.Min(scene.Bounds.MaxY-12,scene.Bounds.MinY+60));
        var entities=scene.Entities.ToList();
        for(int i=0;i<wrapped.Length;i++)entities.Add(new SceneText(new(x,top-i*4.2),wrapped[i],height,"LEGEND",7));
        // A small editable line/marker sample accompanies the legend title.
        entities.Add(new SceneLine(new(x,top+5),new(x+12,top+5),"LEGEND",7));
        entities.Add(new ScenePolyline([new(x+5.5,top+4.5),new(x+6.5,top+4.5),new(x+6.5,top+5.5),new(x+5.5,top+5.5)],"LEGEND",7,true));
        return scene with {Entities=entities,Bounds=new(scene.Bounds.MinX,scene.Bounds.MinY,x+width+3,Math.Max(scene.Bounds.MaxY,top+7))};
    }
}
public static class CurveSmoothing
{
    // PCHIP of the horizontal quantity as a function of H (the vertical axis).
    // Weighted harmonic derivatives preserve each interval's range and extrema.
    // Source samples and endpoint markers are never replaced by fitted values.
    public static IReadOnlyList<ScenePoint> Interpolate(IReadOnlyList<ScenePoint> points)
    {
        if(points.Count<3)return points;
        bool reverse=points[1].Y<points[0].Y;
        var p=reverse?points.Reverse().ToArray():points.ToArray();
        int n=p.Length;var h=new double[n-1];var d=new double[n-1];var m=new double[n];
        for(int i=0;i<n-1;i++)
        {
            h[i]=p[i+1].Y-p[i].Y;
            if(h[i]<=0||!double.IsFinite(h[i]))throw new ValidationException("Для сглаживания уровни H должны идти по порядку без повторов. Отключите сглаживание или проверьте таблицу.");
            d[i]=(p[i+1].X-p[i].X)/h[i];
            if(!double.IsFinite(d[i]))throw new ValidationException("Сглаживание: слишком малый интервал H.");
        }
        for(int i=1;i<n-1;i++)
        {
            if(d[i-1]==0||d[i]==0||Math.Sign(d[i-1])!=Math.Sign(d[i])){m[i]=0;continue;}
            double a=h[i-1]/Math.Max(h[i-1],h[i]),b=h[i]/Math.Max(h[i-1],h[i]);
            double w=(2*b+a)/(3*(a+b)),scale=Math.Min(Math.Abs(d[i-1]),Math.Abs(d[i]));
            m[i]=Math.Sign(d[i])*scale/(w*scale/Math.Abs(d[i-1])+(1-w)*scale/Math.Abs(d[i]));
        }
        double End(double h0,double h1,double d0,double d1)
        {
            double a=h0/Math.Max(h0,h1),b=h1/Math.Max(h0,h1);
            double value=((2*a+b)*d0-a*d1)/(a+b);
            if(!double.IsFinite(value))throw new ValidationException("Сглаживание: численный диапазон слишком велик.");
            if(Math.Sign(value)!=Math.Sign(d0))return 0;
            if(Math.Sign(d0)!=Math.Sign(d1)&&Math.Abs(value)>3*Math.Abs(d0))return 3*d0;
            return value;
        }
        m[0]=End(h[0],h[1],d[0],d[1]);m[^1]=End(h[^1],h[^2],d[^1],d[^2]);
        // At most 100k vertices per curve; small engineering tables get 48 per interval.
        int steps=Math.Min(48,99999/(n-1));
        if(steps<2)throw new ValidationException("Слишком много точек для сглаживания.");
        var result=new List<ScenePoint>((n-1)*steps+1){p[0]};
        for(int i=0;i<n-1;i++)
        {
            for(int j=1;j<steps;j++)
            {
                double t=(double)j/steps,t2=t*t,t3=t2*t;
                double value=(2*t3-3*t2+1)*p[i].X+(t3-2*t2+t)*h[i]*m[i]+(-2*t3+3*t2)*p[i+1].X+(t3-t2)*h[i]*m[i+1];
                if(!double.IsFinite(value))throw new ValidationException("Сглаживание выходит за численный диапазон.");
                result.Add(new(Math.Clamp(value,Math.Min(p[i].X,p[i+1].X),Math.Max(p[i].X,p[i+1].X)),p[i].Y+t*h[i]));
            }
            result.Add(p[i+1]);
        }
        if(reverse)result.Reverse();return result;
    }
}
public sealed record AxisGrid(double Minimum,double Maximum,double Step,IReadOnlyList<double> Values)
{
    public double Span=>Maximum-Minimum;
    // Every horizontal axis contains true X=0. Only the nonzero outer ends have
    // padding, so a zero starting value coincides with Y rather than a margin.
    public static AxisGrid Horizontal(double min,double max,int intervals=5)
    {
        if(!double.IsFinite(min)||!double.IsFinite(max)||max<min)throw new ValidationException("Некорректный диапазон оси.");
        double lo=Math.Min(0,min),hi=Math.Max(0,max);
        if(lo==hi)hi=1; // All measured X values are zero; retain a visible field.
        var grid=Create(lo,hi,intervals);
        lo=lo==0?0:grid.Minimum;hi=hi==0?0:grid.Maximum;
        return grid with{Minimum=lo,Maximum=hi,Values=grid.Values.Where(v=>v>=lo&&v<=hi).ToArray()};
    }
    public string Format(double value,int minimumDecimals=0)
    {
        minimumDecimals=Math.Clamp(minimumDecimals,0,10);
        int digits=Math.Max(minimumDecimals,Math.Clamp((int)Math.Ceiling(-Math.Log10(Step))+1,0,10));
        return value.ToString(digits==0?"0":"0."+new string('0',minimumDecimals)+new string('#',digits-minimumDecimals),CultureInfo.InvariantCulture);
    }
    public static AxisGrid Create(double min,double max,int intervals=5)
    {
        if(!double.IsFinite(min)||!double.IsFinite(max)||max<min||intervals<2||intervals>10)throw new ValidationException("Некорректный диапазон оси.");
        if(max==min){double constantSpan=Math.Max(1,Math.Abs(min)*1e-9);min-=constantSpan/2;max+=constantSpan/2;}
        double span=max-min,step=ChartScale.RoundUp(span/intervals);
        // Crop to the observations plus 3% at each end. Rounded tick positions must
        // not enlarge the chart to the next (possibly distant) major division.
        double padding=span*.03,lo=min-padding,hi=max+padding;
        double first=Math.Ceiling(lo/step-1e-10);
        // Generate by integer ordinal, avoiding cumulative floating-point drift.
        int count=(int)(Math.Floor(hi/step+1e-10)-first);
        if(count<1||count>20)throw new ValidationException("Слишком мелкий шаг делений оси.");
        var ticks=Enumerable.Range(0,count+1).Select(i=>{double v=(first+i)*step;return Math.Abs(v)<step*1e-10?0:v;}).ToArray();
        return new(lo,hi,step,ticks);
    }
}
public sealed record ScaleChoice(double Horizontal,double Vertical,double Datum);
public static class ChartScale
{
    static readonly double[] Steps=[1,2,2.5,5,10];
    public static double RoundUp(double value)
    {
        if(!double.IsFinite(value)||value<=0)throw new ValidationException("Масштабу нужен конечный положительный диапазон.");
        double magnitude=Math.Pow(10,Math.Floor(Math.Log10(value))),normal=value/magnitude;
        return Steps.First(s=>s>=normal-1e-12)*magnitude;
    }
    public static double Denominator(double span,double millimeters)=>Math.Max(.01,RoundUp(span*1000/millimeters));
    public static ScaleChoice Recommend(Project project)
    {
        ProjectValidator.Validate(project);
        double width=project.PaperSize=="A4"?150:250,height=project.Kind=="Profile"?100:130;
        var x=AxisGrid.Horizontal(project.Points.Min(p=>p.Distance),project.Points.Max(p=>p.Distance));
        double lo=project.Points.Min(p=>p.Elevation),hi=project.Points.Max(p=>p.Elevation);
        if(project.Kind=="Profile"&&project.WaterLevel is double waterLevel)hi=Math.Max(hi,waterLevel);
        var y=AxisGrid.Create(lo,hi);
        double datum=double.Parse((Math.Floor(y.Minimum/y.Step)*y.Step).ToString("G15",CultureInfo.InvariantCulture),CultureInfo.InvariantCulture);
        return new(Denominator(x.Span,width),Denominator(y.Span,height),datum);
    }
    public static void Apply(Project project)
    {
        var choice=Recommend(project);
        project.HorizontalScale=choice.Horizontal;project.VerticalScale=choice.Vertical;project.Datum=choice.Datum;
    }
}
public static class DrawingText
{
    public static IEnumerable<string> Wrap(string text,double width,double height)
    {
        int limit=Math.Max(8,(int)Math.Floor(width/(height*.65)));
        if(text.Length==0){yield return "";yield break;}
        while(text.Length>limit)
        {
            int cut=text.LastIndexOf(' ',limit,limit);if(cut<limit/2)cut=limit;
            yield return text[..cut];text=text[cut..].TrimStart();
        }
        if(text.Length>0)yield return text;
    }
}
