using System.Globalization;
using System.Text.Json.Serialization;

namespace GidrNext;

public enum ProfileFooterRow { Section, Width, MeanDepth, Area, Slope, Roughness, Velocity, Discharge, DischargePercent, Distance, Elevation, Depth, Situation }
public sealed class SituationInterval
{
    public double From {get;set;}
    public double To {get;set;}
    public string Text {get;set;}="";
}
public sealed class ProfileSheetOptions
{
    public bool PointSchedule {get;set;}
    public List<ProfileFooterRow> Rows {get;set;}=[ProfileFooterRow.Section,ProfileFooterRow.Width,ProfileFooterRow.MeanDepth,ProfileFooterRow.Area,ProfileFooterRow.Slope,ProfileFooterRow.Roughness,ProfileFooterRow.Velocity,ProfileFooterRow.Discharge,ProfileFooterRow.DischargePercent,ProfileFooterRow.Distance,ProfileFooterRow.Elevation];
    public List<int> Probabilities {get;set;}=[1,2,3,5,10];
    // null selects measured water; design H is derived on every redraw.
    public int? FooterProbability {get;set;}
    public List<SituationInterval> Situations {get;set;}=[];
    public void Validate()
    {
        if(Rows==null||Rows.Count>13||Rows.Distinct().Count()!=Rows.Count||Rows.Any(r=>!Enum.IsDefined(r))
            ||Probabilities==null||Probabilities.Count>5||Probabilities.Distinct().Count()!=Probabilities.Count||Probabilities.Any(p=>!new[]{1,2,3,5,10}.Contains(p))
            ||FooterProbability is int p&&!new[]{1,2,3,5,10}.Contains(p))throw new ValidationException("Некорректные строки подвала или обеспеченности УВВ.");
        if(Situations==null||Situations.Count>1000)throw new ValidationException("Ситуация: допустимо до 1000 интервалов.");
        var sorted=Situations.OrderBy(s=>s?.From).ToArray();
        for(int i=0;i<sorted.Length;i++)
        {
            var s=sorted[i];
            if(s==null||!double.IsFinite(s.From)||!double.IsFinite(s.To)||Math.Abs(s.From)>1e9||Math.Abs(s.To)>1e9||s.To<=s.From
                ||s.Text==null||s.Text.Length>160||s.Text.Any(char.IsControl)||i>0&&s.From<sorted[i-1].To)
                throw new ValidationException("Ситуация: задайте непересекающиеся интервалы «от < до» и подписи до 160 символов.");
        }
    }
}
public sealed record DesignWaterLevel(int Probability,double Level);
public sealed record FooterSection(double Left,double Right,double? N,double? Slope,double? Width,double? Area,double? MeanDepth,double? Velocity,double? Discharge);

public static class ProfileSheetDrawing
{
    public static string Title(ProfileFooterRow row)=>row switch {
        ProfileFooterRow.Section=>"№ участка",ProfileFooterRow.Width=>"Ширина по воде B, м",ProfileFooterRow.MeanDepth=>"Средняя глубина H, м",
        ProfileFooterRow.Area=>"Площадь сечения ω, м²",ProfileFooterRow.Slope=>"Уклон i, м/м",ProfileFooterRow.Roughness=>"Коэфф. шероховатости n",
        ProfileFooterRow.Velocity=>"Средняя скорость V, м/с",ProfileFooterRow.Discharge=>"Расход Q, м³/с",ProfileFooterRow.DischargePercent=>"% от суммарного Q",
        ProfileFooterRow.Distance=>"Расстояние от начала, м",ProfileFooterRow.Elevation=>"Отметка земли, м БС 77 г.",ProfileFooterRow.Depth=>"Глубина, м",_=>"Ситуация"};
    public static double? DesignLevel(RatingData? data,int probability)
    {
        var d=data?.DesignDischarges;
        double? q=probability switch{1=>d?.Q1,2=>d?.Q2,3=>d?.Q3,5=>d?.Q5,10=>d?.Q10,_=>null};
        if(q==null||data==null)return null;
        try{return RatingEngine.InterpolateLevel(data,q.Value);}catch(ValidationException){return null;}
    }
    public static IReadOnlyList<DesignWaterLevel> Levels(Project p,RatingData? data)=>
        (p.ProfileSheet?.Probabilities??[1,2,3,5,10]).Order().Select(prob=>new{prob,h=DesignLevel(data,prob)}).Where(v=>v.h.HasValue).Select(v=>new DesignWaterLevel(v.prob,v.h!.Value)).ToArray();

    // WetSegments follows individual bed edges. Join adjacent edges before
    // choosing the midpoint, otherwise the arrow drifts towards a survey point.
    public static double? WaterSurfaceMidpoint(Project profile,double level)
    {
        var wet=Hydraulics.WetSegments(new(){Points=profile.Points,WaterLevel=level});
        if(wet.Count==0)return null;
        double left=wet[0].X1,right=wet[0].X2,bestLeft=left,bestRight=right;
        foreach(var segment in wet.Skip(1))
        {
            if(segment.X1<=right)right=Math.Max(right,segment.X2);
            else
            {
                if(right-left>bestRight-bestLeft){bestLeft=left;bestRight=right;}
                left=segment.X1;right=segment.X2;
            }
        }
        if(right-left>bestRight-bestLeft){bestLeft=left;bestRight=right;}
        return (bestLeft+bestRight)/2;
    }

    public static IReadOnlyList<FooterSection> Sections(Project p,RatingData? data,double? level)
    {
        List<CalculationSection> sections;
        if(SectorMarkup.HasMarkup(p))sections=ProfileSectors.Read(p,false);
        else if(data?.Sections.Count>0)sections=data.Sections;
        else sections=[new(){Left=p.Points[0].Distance,Right=p.Points[^1].Distance,RoughnessN=data?.RoughnessN??double.NaN,Slope=p.DefaultSlope??data?.EnergySlope}];
        bool covered=level.HasValue&&level<=Math.Min(p.Points[0].Elevation,p.Points[^1].Elevation);
        var wet=covered?Hydraulics.WetSegments(new(){Points=p.Points,WaterLevel=level!.Value}):[];
        var result=new List<FooterSection>();
        foreach(var s in sections)
        {
            double area=0,width=0,perimeter=0;
            foreach(var w in wet)
            {
                double left=Math.Max(w.X1,s.Left),right=Math.Min(w.X2,s.Right);if(right<=left)continue;
                double Z(double x)=>w.Z1+(w.Z2-w.Z1)*(x-w.X1)/(w.X2-w.X1);
                double z1=Z(left),z2=Z(right),dx=right-left;
                area+=dx*((level!.Value-z1)+(level.Value-z2))/2;width+=dx;perimeter+=Math.Sqrt(dx*dx+(z2-z1)*(z2-z1));
            }
            double? n=s.KnownRoughnessN,slope=s.Slope??p.DefaultSlope??data?.EnergySlope,v=null;
            if(covered&&n.HasValue&&slope.HasValue)
                try{v=SectionCalculation.Velocity(area,width,perimeter,n.Value,slope.Value,data?.CalculationMethod??RatingCalculationMethod.Manning);}catch(ValidationException){}
            result.Add(new(s.Left,s.Right,n,slope,covered?width:null,covered?area:null,covered?(width>0?area/width:0):null,v,v.HasValue?area*v:null));
        }
        return result;
    }

    public static void Add(List<SceneEntity> e,Project p,RatingData? data,IReadOnlyList<DesignWaterLevel> levels,double x0,double sx,double sy,double ymin,double ymax,double xmax)
    {
        string F(double? v)=>HydroNumbers.Format(v,culture:CultureInfo.InvariantCulture);
        double X(double x)=>(x-x0)*sx;
        void Line(double a,double b,double c,double d,string layer="PROFILE_FOOTER",int color=7)=>e.Add(new SceneLine(new(a,b),new(c,d),layer,color));
        void Text(double x,double y,string text,double height=2.2,string layer="PROFILE_FOOTER",int color=7,double rotation=0)=>e.Add(new SceneText(new(x,y),text,height,layer,color,rotation));
        void Cell(double left,double right,double bottom,string text,double height=2.2,double cellHeight=8)
        {
            if(right-left<text.Length*height*.65+2)
            {
                height=Math.Min(height,Math.Min((cellHeight-2)/Math.Max(1,text.Length*.65),Math.Max(.3,(right-left-.5)/1.3)));
                Text((left+right)/2-height*.35,bottom+(cellHeight-text.Length*height*.65)/2,text,height,rotation:90);
                return;
            }
            height=Math.Min(height,Math.Max(.3,(right-left-2)/Math.Max(1,text.Length*.65)));
            Text((left+right-text.Length*height*.65)/2,bottom+2,text,height);
        }
        // Place the entire stack over the water, within the surveyed profile width.
        // A point in the lowest wet interval remains wet at all higher levels.
        var labelledLevels=levels.Select(l=>(Water:l,Label:$"УВВ {l.Probability}% = {HydroNumbers.Level(l.Level,CultureInfo.InvariantCulture)} м БС 77 г.",Measured:false)).ToList();
        if(levels.Count>0&&p.WaterLevel is double measuredWater&&Hydraulics.WetSegments(p).Count>0)
            labelledLevels.Add((new(0,measuredWater),$"УВ {HydroNumbers.Level(measuredWater,CultureInfo.InvariantCulture)} м БС 77 г.",true));
        labelledLevels=labelledLevels.OrderByDescending(l=>l.Water.Level).ThenBy(l=>l.Measured).ToList();
        double profileLeft=X(p.Points[0].Distance),profileRight=X(p.Points[^1].Distance);
        double anchorX=(profileLeft+profileRight)/2;
        foreach(var labelled in labelledLevels.OrderBy(l=>l.Water.Level))
        {
            var l=labelled.Water;
            if(WaterSurfaceMidpoint(p,l.Level) is not double midpoint)continue;
            anchorX=X(midpoint);break;
        }
        const double labelHeight=2.5;
        double availableWidth=anchorX-profileLeft;
        int longestLabel=labelledLevels.Select(l=>l.Label.Length).DefaultIfEmpty(1).Max();
        double textHeight=Math.Min(labelHeight,Math.Max(.01,availableWidth-4)/(longestLabel*.65));
        double shelfEnd=anchorX-(longestLabel*textHeight*.65+3);
        double labelX=anchorX-2;
        int index=0;
        foreach(var labelled in labelledLevels)
        {
            var l=labelled.Water;
            var wet=Hydraulics.WetSegments(new(){Points=p.Points,WaterLevel=l.Level});
            double y=(l.Level-p.Datum)*sy;
            foreach(var w in wet.Where(_=>!labelled.Measured))
                for(double x=X(w.X1);x<X(w.X2);x+=6)Line(x,y,Math.Min(x+4,X(w.X2)),y,"DESIGN_WATER",4);
            double labelY=ymax-5-index++*6;
            double pointerX=anchorX;
            Line(pointerX,y,pointerX,labelY,"DESIGN_WATER",4);Line(Math.Min(shelfEnd,pointerX),labelY,Math.Max(shelfEnd,pointerX),labelY,"DESIGN_WATER",4);
            if(index==labelledLevels.Count)
            {Line(pointerX-1,y+2.5,pointerX,y,"DESIGN_WATER",4);Line(pointerX+1,y+2.5,pointerX,y,"DESIGN_WATER",4);}
            e.Add(new SceneText(new(labelX,labelY+1),labelled.Label,textHeight,labelled.Measured?"WATER_LEVEL_TEXT":"DESIGN_WATER_TEXT",4){RightAligned=true});
        }
        // Design water is independent of whether an optional footer was configured.
        if(p.ProfileSheet is not {} options)return;
        double? level=options.FooterProbability is int prob?DesignLevel(data,prob):p.WaterLevel;
        double top=ymin-30;
        if(options.PointSchedule)top-=Math.Ceiling((double)p.Points.Count/(p.PaperSize=="A4"?6:12))*42;
        if(options.Rows.Count==0)return;
        string source=options.FooterProbability is int probability?$"УВВ {probability}%":"текущий УВ";
        Text(0,top+4,$"Подвал: {source}, H = {HydroNumbers.Level(level,CultureInfo.InvariantCulture)} м БС 77 г.");
        IReadOnlyList<FooterSection> sections=[];
        string? error=null;
        try{sections=Sections(p,data,level);}catch(ValidationException ex){error=ex.Message;}
        double? total=sections.Count>0&&sections.All(s=>s.Discharge.HasValue)?sections.Sum(s=>s.Discharge!.Value):null;
        const double footerLabelLeft=-49;
        double left=X(p.Points[0].Distance),right=X(p.Points[^1].Distance);
        foreach(var row in options.Rows.Order())
        {
            bool pointRow=row is ProfileFooterRow.Distance or ProfileFooterRow.Elevation or ProfileFooterRow.Depth;
            double height=pointRow?19:row==ProfileFooterRow.Situation?15:8,bottom=top-height;
            Line(footerLabelLeft,top,right,top);Line(footerLabelLeft,bottom,right,bottom);Line(footerLabelLeft,top,footerLabelLeft,bottom);Line(left,top,left,bottom);Line(right,top,right,bottom);
            Text(footerLabelLeft+1,bottom+height/2-1,Title(row),2.1);
            if(pointRow)
            {
                for(int i=0;i<p.Points.Count;i++)
                {
                    var pt=p.Points[i];double x=X(pt.Distance);
                    string value=HydroNumbers.Format(row==ProfileFooterRow.Distance?pt.Distance:row==ProfileFooterRow.Elevation?pt.Elevation:level.HasValue?Math.Max(0,level.Value-pt.Elevation):null, row==ProfileFooterRow.Elevation?HydroQuantity.Level:row==ProfileFooterRow.Depth?HydroQuantity.Depth:HydroQuantity.General,CultureInfo.InvariantCulture);
                    double gap=Math.Min(i>0?x-X(p.Points[i-1].Distance):10,i+1<p.Points.Count?X(p.Points[i+1].Distance)-x:10);
                    double h=Math.Min(2,Math.Max(.3,gap*.65));
                    Line(x,top,x,top-1);Text(x-h*.35,bottom+1,value,h,rotation:90);
                }
            }
            else if(row==ProfileFooterRow.Situation)
            {
                foreach(var s in options.Situations.Where(s=>s.To>p.Points[0].Distance&&s.From<p.Points[^1].Distance))
                {
                    double a=X(Math.Max(s.From,p.Points[0].Distance)),b=X(Math.Min(s.To,p.Points[^1].Distance));
                    Line(a,top,a,bottom);Line(b,top,b,bottom);
                    var lines=DrawingText.Wrap(s.Text,Math.Max(1,b-a-2),2).Take(2).ToArray();
                    for(int i=0;i<lines.Length;i++)Cell(a,b,bottom+(lines.Length>1?6-i*4:0),lines[i],2,lines.Length>1?8:15);
                }
            }
            else foreach(var (s,i) in sections.Select((s,i)=>(s,i)))
            {
                string value=row switch {
                    ProfileFooterRow.Section=>(i+1).ToString(CultureInfo.InvariantCulture),ProfileFooterRow.Width=>HydroNumbers.Format(s.Width,HydroQuantity.Width,CultureInfo.InvariantCulture),ProfileFooterRow.MeanDepth=>HydroNumbers.Format(s.MeanDepth,HydroQuantity.Depth,CultureInfo.InvariantCulture),
                    ProfileFooterRow.Area=>HydroNumbers.Format(s.Area,HydroQuantity.Area,CultureInfo.InvariantCulture),ProfileFooterRow.Slope=>HydroNumbers.Format(s.Slope,HydroQuantity.Slope,CultureInfo.InvariantCulture),ProfileFooterRow.Roughness=>F(s.N),ProfileFooterRow.Velocity=>HydroNumbers.Format(s.Velocity,HydroQuantity.Velocity,CultureInfo.InvariantCulture),
                    ProfileFooterRow.Discharge=>HydroNumbers.Flow(s.Discharge,CultureInfo.InvariantCulture),ProfileFooterRow.DischargePercent=>F(total>0?s.Discharge/total*100:null),_=>"—"};
                Line(X(s.Left),top,X(s.Left),bottom);Line(X(s.Right),top,X(s.Right),bottom);Cell(X(s.Left),X(s.Right),bottom,value);
            }
            top=bottom;
        }
        Text(0,top-6,"V, Q: расчёт по текущим n и i; "+RatingEngine.MethodName(data?.CalculationMethod??RatingCalculationMethod.Manning),2);
        Text(0,top-11,error??(level==null?"Уровень не определён. Проверьте расходы и принятую Q(H).":"—: нет данных; за пределами берегов геометрия сечения не определена."),2);
        var unavailable=options.Probabilities.Except(levels.Select(l=>l.Probability)).ToArray();
        if(unavailable.Length>0)Text(0,top-16,"УВВ не определены: "+string.Join(", ",unavailable.Select(v=>$"{v}%"))+". Задайте расходы в Q(H) → «Уровни по расходам».",2);
    }
}
