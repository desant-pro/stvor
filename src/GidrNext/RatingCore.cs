using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GidrNext;

public sealed class RatingPoint : INotifyPropertyChanged
{
    public List<SectionResult> SectionResults { get; set; } = new();
    private double level,discharge;
    private double? area,width;
    private string source="Введено пользователем";
    public double Level { get=>level; set=>Set(ref level,value); }
    public double Discharge { get=>discharge; set {if(Set(ref discharge,value))PropertyChanged?.Invoke(this,new(nameof(MeanVelocity)));} }
    public double? Area { get=>area; set {if(Set(ref area,value))PropertyChanged?.Invoke(this,new(nameof(MeanVelocity)));} }
    public double? Width { get=>width; set=>Set(ref width,value); }
    public string Source { get=>source; set=>Set(ref source,value); }
    [JsonIgnore]
    public double? MeanVelocity => Area > 0 ? Discharge / Area : null;
    public event PropertyChangedEventHandler? PropertyChanged;
    private bool Set<T>(ref T target,T value,[CallerMemberName]string? name=null){if(EqualityComparer<T>.Default.Equals(target,value))return false;target=value;PropertyChanged?.Invoke(this,new(name));return true;}
}
// Preserve existing persisted identities; display order is independent of enum values.
public enum RatingCalculationMethod { Manning = 0, Gidr83Method1 = 1, Zheleznyakov = 2 }

// Inputs only: levels are always derived from the current Q(H), never retained as stale results.
public sealed class DesignDischarges
{
    public double? Q1 { get; set; }
    public double? Q2 { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? Q3 { get; set; }
    public double? Q5 { get; set; }
    public double? Q10 { get; set; }
    public void Validate()
    {
        foreach(var q in new[]{Q1,Q2,Q3,Q5,Q10})
            if(q is double value&&(!double.IsFinite(value)||value<0||value>1e12))
                throw new ValidationException("Расчётные расходы: от 0 до 1 000 000 000 000 м³/с, конечные числа.");
    }
}

public sealed class RatingData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DesignDischarges? DesignDischarges { get; set; }
    public List<CalculationSection> Sections { get; set; } = new();
    public bool SmoothCurves {get;set;}
    public List<RatingPoint> Points { get; set; } = new();
    public string Title { get; set; } = "Кривые Q=f(H), ω=f(H), Vср=f(H)";
    public double LevelScale { get; set; } = 100;
    public double DischargeScale { get; set; } = 5000;
    public double AreaScale { get; set; } = 5000;
    public double VelocityScale { get; set; } = 20;
    // Preserve the existing project-file key while giving shared roughness a model-neutral owner.
    [JsonPropertyName("ManningN")]
    public double? RoughnessN { get; set; }
    public double? EnergySlope { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter<RatingCalculationMethod>))]
    public RatingCalculationMethod CalculationMethod { get; set; } = RatingCalculationMethod.Manning;
    public double? CalculationFrom { get; set; }
    public double? CalculationTo { get; set; }
    public double? CalculationStep { get; set; }
    // Missing in legacy projects: keep an explicitly saved range manual.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AutomaticLevelRange { get; set; }
    [JsonIgnore]
    public bool UsesAutomaticLevelRange => AutomaticLevelRange ?? (CalculationFrom == null && CalculationTo == null);
    public bool? AutomaticScale {get;set;}
    public string PaperSize {get;set;}="A3";
}
public enum SectionKind { Channel, LeftFloodplain, RightFloodplain, Floodplain, Island }

public static class ProfileSectors
{
    // Geometry previews retain unentered n as unknown (NaN internally), and never
    // supply it to a discharge calculation or serialize it as accepted parameters.
    public static List<CalculationSection> Read(Project profile,bool requireParameters=true)
    {
        ProjectValidator.Validate(profile);
        if(!SectorMarkup.HasMarkup(profile))throw new ValidationException("Разметьте морфоствор: правый клик по первой строке → тип сектора. Затем задайте n и уклон.");
        // The final point may carry an edge marker. Close the preceding measured
        // interval there; no positive-width sector exists beyond this point.
        var result=new List<CalculationSection>();
        SectorMarker? active=null;double left=0;
        for(int i=0;i<profile.Points.Count;i++)
        {
            var p=profile.Points[i];
            if(p.SectionStart==null&&i<profile.Points.Count-1)continue;
            if(i>0)
            {
                if(active==null||active.Kind==TerrainKind.Unassigned)throw new ValidationException($"Не размечен участок перед точкой {p.Label}. Начните разметку с первой точки морфоствора.");
                double? slope=active.Slope??profile.DefaultSlope;
                double n=active.RoughnessN??(requireParameters?throw new ValidationException($"{active.Label}, начало {HydroNumbers.Format(left)} м: введите n в таблице морфоствора."):double.NaN);
                if(requireParameters&&slope==null)throw new ValidationException($"{active.Label}, начало {HydroNumbers.Format(left)} м: введите продольный уклон в долях (м/м).");
                result.Add(new(){Name=string.IsNullOrWhiteSpace(active.Name)?$"{active.Label} {result.Count+1}":active.Name,
                    Kind=active.Kind switch{TerrainKind.Channel=>SectionKind.Channel,TerrainKind.Island=>SectionKind.Island,_=>SectionKind.Floodplain},
                    Left=left,Right=p.Distance,RoughnessN=n,Slope=slope});
            }
            active=p.SectionStart;left=p.Distance;
        }
        if(result.Count==0)throw new ValidationException("Разметьте морфоствор: правый клик по первой строке → тип сектора. Затем задайте n и уклон.");
        SectionCalculation.Validate(profile,result,allowMissingRoughness:!requireParameters);
        return result;
    }

    // Legacy boundaries can lie between samples. Insert an explicitly named linear
    // interpolation point so their positions survive the move to row-owned markers.
    public static void MigrateLegacy(Project profile,RatingData data)
    {
        if(SectorMarkup.HasMarkup(profile))
        {
            if(data.Sections.Count>0)throw new ValidationException("Проект содержит две несовместимые разметки участков.");
            data.RoughnessN=null;data.EnergySlope=null;
            return;
        }
        if(profile.Points.Count<2||data.Sections.Count==0&&data.RoughnessN==null&&data.EnergySlope==null)return;
        var old=data.Sections.Count>0?data.Sections.ToList():new List<CalculationSection>{new(){Name="Русло",Kind=SectionKind.Channel,Left=profile.Points[0].Distance,Right=profile.Points[^1].Distance,RoughnessN=data.RoughnessN??1}};
        var missing=old.Select(s=>s.Left).Where(x=>!profile.Points.Any(p=>p.Distance==x)).Distinct().Order().ToArray();
        if(profile.Points.Count+missing.Length>ProjectValidator.MaxPoints)throw new ValidationException("Для переноса границ не хватает допустимого числа точек профиля.");
        foreach(double x in missing)
        {
            int index=profile.Points.FindIndex(p=>p.Distance>x);var a=profile.Points[index-1];var b=profile.Points[index];
            profile.Points.Insert(index,new(){Label="Граница (интерп.)",Distance=x,Elevation=a.Elevation+(b.Elevation-a.Elevation)*(x-a.Distance)/(b.Distance-a.Distance)});
        }
        profile.DefaultSlope??=data.EnergySlope;
        foreach(var s in old)profile.Points.Single(p=>p.Distance==s.Left).SectionStart=new(){Name=s.Name,
            Kind=s.Kind switch{SectionKind.Channel=>TerrainKind.Channel,SectionKind.Island=>TerrainKind.Island,_=>TerrainKind.Floodplain},
            RoughnessN=data.Sections.Count==0?data.RoughnessN:s.RoughnessN,Slope=s.Slope};
        data.Sections.Clear();data.RoughnessN=null;data.EnergySlope=null;
        SectorMarkup.AttachRows(profile);
    }
}
public sealed record ProfileLevelRange(double Minimum,double LeftEdge,double RightEdge,bool WholeProfileAsChannel)
{
    public double Maximum => Math.Min(LeftEdge,RightEdge);
    public string LimitingSide => LeftEdge==RightEdge?"с обеих сторон":LeftEdge<RightEdge?"слева":"справа";
    public string LimitDescription => $"Hмакс={HydroNumbers.Level(Maximum)} м БС 77 г. — граница съёмки {LimitingSide}. Для более высоких уровней продлите морфоствор и добавьте точки рельефа за его краями.";

    public void EnsureCovered(double level)
    {
        if(!double.IsFinite(level)||Math.Abs(level)>1e9)throw new ValidationException("Проверьте отметку уровня воды.");
        if(level<=Maximum)return; // Contact at a surveyed endpoint has zero depth there.
        string side=level>LeftEdge&&level>RightEdge?"с обеих сторон":level>LeftEdge?"слева":"справа";
        throw new ValidationException($"Недостаточная протяжённость морфоствора {side}: H={HydroNumbers.Level(level)} м БС 77 г. выше края снятого профиля. {LimitDescription} Расчёт за границей съёмки не выполнен.");
    }

    public static ProfileLevelRange FromProfile(Project profile,IReadOnlyList<CalculationSection>? sections=null)
    {
        sections??=SectorMarkup.HasMarkup(profile)?ProfileSectors.Read(profile,false):Array.Empty<CalculationSection>();
        SectionCalculation.Validate(profile,sections,allowMissingRoughness:true);
        var channels=sections.Where(s=>s.Kind==SectionKind.Channel).ToArray();
        var intervals=channels.Length==0?new[]{(Left:profile.Points[0].Distance,Right:profile.Points[^1].Distance)}:channels.Select(s=>(s.Left,s.Right)).ToArray();
        double minimum=double.PositiveInfinity;
        // Piecewise-linear bed: include interpolated channel boundaries, not floodplain lows.
        int firstSegment=1;
        foreach(var (left,right) in intervals)
        {
        while(firstSegment<profile.Points.Count&&profile.Points[firstSegment].Distance<left)firstSegment++;
        for(int i=firstSegment;i<profile.Points.Count&&profile.Points[i-1].Distance<=right;i++)
        {
            var a=profile.Points[i-1];var b=profile.Points[i];
            double x1=Math.Max(left,a.Distance),x2=Math.Min(right,b.Distance);
            if(x2<x1)continue;
            double Z(double x)=>x==a.Distance?a.Elevation:x==b.Distance?b.Elevation:a.Elevation+(b.Elevation-a.Elevation)*(x-a.Distance)/(b.Distance-a.Distance);
            minimum=Math.Min(minimum,Math.Min(Z(x1),Z(x2)));
        }
        }
        return new(minimum,profile.Points[0].Elevation,profile.Points[^1].Elevation,channels.Length==0);
    }
}
public sealed class CalculationSection
{
    public string Name {get;set;}="Русло";
    [JsonConverter(typeof(JsonStringEnumConverter<SectionKind>))]
    public SectionKind Kind {get;set;}
    public double Left {get;set;}
    public double Right {get;set;}
    public double RoughnessN {get;set;}=.04;
    [JsonIgnore]
    public double? KnownRoughnessN=>double.IsNaN(RoughnessN)?null:RoughnessN;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public double? Slope {get;set;}
}
public sealed class SectionResult
{
    public string Name {get;set;}="";
    [JsonConverter(typeof(JsonStringEnumConverter<SectionKind>))]
    public SectionKind Kind {get;set;}
    public double Left {get;set;}
    public double Right {get;set;}
    public double RoughnessN {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public double? Slope {get;set;}
    public double Area {get;set;}
    public double Width {get;set;}
    public double MeanDepth {get;set;}
    public double WettedPerimeter {get;set;}
    public double Velocity {get;set;}
    public double Discharge {get;set;}
    // Additional disconnected wet intervals within this section; no connectivity inference.
    public int IsolatedPools {get;set;}
}
public sealed record CrossSectionResult(List<SectionResult> Sections)
{
    public double Area=>Sections.Sum(s=>s.Area);
    public double Width=>Sections.Sum(s=>s.Width);
    public double MeanDepth=>Width>0?Area/Width:0;
    public double Discharge=>Sections.Sum(s=>s.Discharge);
    public double? MeanVelocity=>Area>0?Discharge/Area:null;
}
public static class SectionCalculation
{
    public const double Gravity = 9.81;

    // SIC ICWC, A.I. Dolidudko (2024), printed p.14 (PDF page 15):
    // https://www.cawater-info.net/library/rus/sic-icwc_proceedings_27_2024.pdf
    // C = a/2 + sqrt(a*a/4+b), R in metres, lg = log10.
    public static double ZheleznyakovCoefficient(double radius,double n)
    {
        if(!double.IsFinite(radius)||radius<=0||!double.IsFinite(n)||n<=0)
            throw new ValidationException("Железняков: R и n должны быть положительными конечными числами.");
        double inverseN=1/n,logR=Math.Log10(radius),sqrtG=Math.Sqrt(Gravity),factor=sqrtG/.13;
        double halfA=(inverseN-factor*(1-logR))/2,b=factor*(inverseN+sqrtG*logR);
        if(!double.IsFinite(halfA)||!double.IsFinite(b)||b<=0)
            throw new ValidationException("Железняков: для заданных R и n положительный конечный коэффициент Шези не получен.");
        // Scaled norm prevents a*a overflow; rationalization avoids cancellation for a < 0.
        double sqrtB=Math.Sqrt(b),scale=Math.Max(Math.Abs(halfA),sqrtB);
        double root=scale*Math.Sqrt(Math.Pow(halfA/scale,2)+Math.Pow(sqrtB/scale,2));
        double c=halfA>=0?halfA+root:b/(root-halfA);
        if(!double.IsFinite(c)||c<=0)throw new ValidationException("Железняков: коэффициент Шези выходит за числовой диапазон.");
        return c;
    }

    // Single-section and partitioned calculations share one formula selection boundary.
    internal static double Velocity(double area,double width,double perimeter,double n,double slope,RatingCalculationMethod method)
    {
        if(area==0)return 0; // No logarithm or division for a dry section.
        double radius=area/perimeter;
        double v=method switch {
            RatingCalculationMethod.Manning=>Math.Pow(radius,2.0/3.0)*Math.Sqrt(slope)/n,
            RatingCalculationMethod.Zheleznyakov=>ZheleznyakovCoefficient(radius,n)*Math.Sqrt(radius)*Math.Sqrt(slope),
            RatingCalculationMethod.Gidr83Method1=>MeanDepthVelocity(area/width,n,slope),
            _=>throw new ValidationException("Неизвестный метод расчёта Q(H).")
        };
        if(!double.IsFinite(v)||v<=0)throw new ValidationException("Скорость выходит за положительный числовой диапазон.");
        return v;
    }

    public static double MeanDepthVelocity(double depth,double n,double slope)
    {
        double y=2.5*Math.Sqrt(n)-0.13-0.75*Math.Sqrt(depth)*(Math.Sqrt(n)-0.1);
        return Math.Pow(depth,y+0.5)*Math.Sqrt(slope)/n;
    }
    public static void ValidateSettings(IReadOnlyList<CalculationSection> sections,bool allowMissingRoughness=false)
    {
        if(sections==null||sections.Count>ProjectValidator.MaxPoints-1)throw new ValidationException("Слишком много участков сечения.");
        if(sections.Count==0)return;
        if(sections.Any(s=>s==null))throw new ValidationException("Отсутствует строка участка.");
        if(!sections.Any(s=>s.Kind==SectionKind.Channel))throw new ValidationException("Участки: выделите хотя бы одно русло.");
        for(int i=0;i<sections.Count;i++)
        {
            var s=sections[i];string prefix=$"Участок {i+1} ({s.Name}): ";
            if(!Enum.IsDefined(s.Kind)||string.IsNullOrWhiteSpace(s.Name)||s.Name.Length>60||s.Name.Any(char.IsControl))throw new ValidationException(prefix+"проверьте название и тип.");
            if(!double.IsFinite(s.Left)||!double.IsFinite(s.Right)||Math.Abs(s.Left)>1e9||Math.Abs(s.Right)>1e9||s.Left>=s.Right)throw new ValidationException(prefix+"левая граница должна быть меньше правой.");
            if(!(allowMissingRoughness&&double.IsNaN(s.RoughnessN))&&(!double.IsFinite(s.RoughnessN)||s.RoughnessN<=0||s.RoughnessN>1))throw new ValidationException(prefix+"n должен быть больше 0 и не больше 1.");
            SectorMarkup.ValidateParameter(s.Slope,prefix+"продольный уклон");
            if(i>0)
            {
                var previous=sections[i-1];
                if(s.Left!=previous.Right)throw new ValidationException(prefix+(s.Left<previous.Right?"пересечение с предыдущим участком.":"пропуск между участками. Общие границы должны совпадать."));
            }
        }
    }
    public static void Validate(Project profile,IReadOnlyList<CalculationSection> sections,bool allowMissingRoughness=false)
    {
        ProjectValidator.Validate(profile);ValidateSettings(sections,allowMissingRoughness);
        if(profile.Kind!="Profile")throw new ValidationException("Участкам нужен поперечный профиль.");
        if(sections.Count==0)return;
        if(sections[0].Left!=profile.Points[0].Distance||sections[^1].Right!=profile.Points[^1].Distance)
            throw new ValidationException("Участки должны покрывать весь профиль без пропусков и выхода за его пределы. Крайние границы — расстояния первой и последней точек.");
    }
    public static CrossSectionResult Calculate(Project profile,double level,double slope,RatingCalculationMethod method,IReadOnlyList<CalculationSection> sections)
    {
        Validate(profile,sections);
        var range=ProfileLevelRange.FromProfile(profile,sections);RatingEngine.MethodName(method);
        if(sections.Count==0)throw new ValidationException("Добавьте хотя бы русло либо используйте односекторный расчёт.");
        if(!double.IsFinite(level)||Math.Abs(level)>1e9)throw new ValidationException("Проверьте уровень воды.");
        foreach(var s in sections)SectorMarkup.ValidateParameter(s.Slope??slope,"Продольный уклон сектора");
        range.EnsureCovered(level);
        var stage=new Project {Points=profile.Points,WaterLevel=level};
        var wet=Hydraulics.WetSegments(stage);
        var results=new List<SectionResult>(sections.Count);
        int firstWet=0;
        foreach(var s in sections)
        {
            var r=new SectionResult {Name=s.Name,Kind=s.Kind,Left=s.Left,Right=s.Right,RoughnessN=s.RoughnessN,Slope=s.Slope??slope};
            double? last=null;int components=0;
            while(firstWet<wet.Count&&wet[firstWet].X2<=s.Left)firstWet++;
            for(int wetIndex=firstWet;wetIndex<wet.Count&&wet[wetIndex].X1<s.Right;wetIndex++)
            {
                var segment=wet[wetIndex];
                double left=Math.Max(s.Left,segment.X1),right=Math.Min(s.Right,segment.X2);
                if(right<=left)continue;
                double Z(double x)=>segment.Z1+(segment.Z2-segment.Z1)*(x-segment.X1)/(segment.X2-segment.X1);
                double z1=Z(left),z2=Z(right),dx=right-left,dz=z2-z1;
                if(last==null||left>last.Value||z1>=level)components++;
                last=right;
                r.Area+=dx*(Math.Max(0,level-z1)+Math.Max(0,level-z2))/2;
                r.Width+=dx;r.WettedPerimeter+=Math.Sqrt(dx*dx+dz*dz);
            }
            r.IsolatedPools=Math.Max(0,components-1);
            r.MeanDepth=r.Width>0?r.Area/r.Width:0;
            r.Velocity=Velocity(r.Area,r.Width,r.WettedPerimeter,s.RoughnessN,r.Slope.Value,method);
            r.Discharge=r.Area*r.Velocity;
            if(!double.IsFinite(r.Velocity)||!double.IsFinite(r.Discharge)||r.Discharge>1e12)throw new ValidationException($"{s.Name}: результат выходит за числовой диапазон.");
            results.Add(r);
        }
        return new(results);
    }
}
public static class RatingEngine
{
    public static void Validate(RatingData data, bool requireCurve = true)
    {
        if (data == null || data.Points == null || data.Points.Count > 1000 || requireCurve && data.Points.Count < 2) throw new ValidationException("Для кривой нужны от 2 до 1000 точек.");
        if (data.Title == null || data.Title.Length>100 || data.Title.Any(char.IsControl)) throw new ValidationException("Название кривой: не более 100 символов без управляющих знаков.");
        if(data.PaperSize is not ("A3" or "A4"))throw new ValidationException("Выберите формат A3 или A4.");
        if(!Enum.IsDefined(data.CalculationMethod))throw new ValidationException("Неизвестный метод расчёта Q(H).");
        data.DesignDischarges?.Validate();
        SectionCalculation.ValidateSettings(data.Sections);
        foreach(var parameter in new[]{data.RoughnessN,data.EnergySlope})
            if(parameter is double value&&(!double.IsFinite(value)||value<=0||value>1))throw new ValidationException("n и уклон в м/м должны быть больше нуля и не больше 1.");
        foreach(var level in new[]{data.CalculationFrom,data.CalculationTo})
            if(level is double value&&(!double.IsFinite(value)||Math.Abs(value)>1e9))throw new ValidationException("Проверьте границы расчётного диапазона уровней.");
        if(data.CalculationStep is double increment&&(!double.IsFinite(increment)||increment<=0))throw new ValidationException("Шаг расчёта должен быть положительным конечным числом.");
        foreach(var n in new[]{data.LevelScale,data.DischargeScale,data.AreaScale,data.VelocityScale})
            if(!double.IsFinite(n)||n<0.01||n>1e9) throw new ValidationException("Масштабы кривых: от 0,01 до 1 000 000 000.");
        for(var i=0;i<data.Points.Count;i++)
        {
            var p=data.Points[i];
            if(p==null || !double.IsFinite(p.Level)||Math.Abs(p.Level)>1e9||!double.IsFinite(p.Discharge)||p.Discharge<0||p.Discharge>1e12) throw new ValidationException($"Строка {i+1}: проверьте уровень и расход; расход неотрицателен.");
            if(p.Area is double a && (!double.IsFinite(a)||a<0||a>1e12) || p.Width is double w && (!double.IsFinite(w)||w<0||w>1e9)) throw new ValidationException($"Строка {i+1}: площадь и ширина неотрицательны.");
            if(p.Area==0 && p.Discharge>0) throw new ValidationException($"Строка {i+1}: расход больше нуля при нулевой площади.");
            if(p.MeanVelocity is double velocity&&!double.IsFinite(velocity))throw new ValidationException($"Строка {i+1}: соотношение расхода и площади выходит за числовой диапазон.");
            if(p.Source==null||p.Source.Length>200||p.Source.Any(char.IsControl)) throw new ValidationException($"Строка {i+1}: некорректное описание источника.");
            if(p.SectionResults==null||p.SectionResults.Count>ProjectValidator.MaxPoints-1)throw new ValidationException($"Строка {i+1}: некорректная детализация участков.");
            foreach(var s in p.SectionResults)
            {
                if(s!=null)SectorMarkup.ValidateParameter(s.Slope,$"Строка {i+1}: уклон участка");
                if(s==null||!Enum.IsDefined(s.Kind)||string.IsNullOrWhiteSpace(s.Name)||s.Name.Length>60||s.Name.Any(char.IsControl)
                    ||new[]{s.Left,s.Right,s.RoughnessN,s.Area,s.Width,s.MeanDepth,s.WettedPerimeter,s.Velocity,s.Discharge}.Any(v=>!double.IsFinite(v))
                    ||s.Left>=s.Right||s.RoughnessN<=0||s.RoughnessN>1||s.Area<0||s.Width<0||s.MeanDepth<0||s.WettedPerimeter<0||s.Velocity<0||s.Discharge<0||s.IsolatedPools<0)
                    throw new ValidationException($"Строка {i+1}: повреждены сохранённые результаты участка.");
            }
            if(i>0 && p.Level<=data.Points[i-1].Level) throw new ValidationException($"Строка {i+1}: уровни H должны строго возрастать. Разные расходы при одном H требуют отдельной ветви кривой.");
        }
    }
    public static double Interpolate(RatingData data, double level)
    {
        Validate(data);
        if(!double.IsFinite(level)||level<data.Points[0].Level||level>data.Points[^1].Level) throw new ValidationException("Уровень вне диапазона таблицы. Экстраполяция не выполняется.");
        for(int i=0;i<data.Points.Count;i++)
        {
            var b=data.Points[i]; if(level==b.Level)return b.Discharge;
            if(level<b.Level) {var a=data.Points[i-1];return a.Discharge+(b.Discharge-a.Discharge)*(level-a.Level)/(b.Level-a.Level);}
        }
        return data.Points[^1].Discharge;
    }
    public static double InterpolateLevel(RatingData data,double discharge)
    {
        Validate(data);
        if(!double.IsFinite(discharge)||discharge<0||discharge>1e12)
            throw new ValidationException("Расход: введите конечное неотрицательное число до 1 000 000 000 000 м³/с.");
        double minimum=data.Points.Min(p=>p.Discharge),maximum=data.Points.Max(p=>p.Discharge);
        if(discharge<minimum||discharge>maximum)
            throw new ValidationException($"Расход вне диапазона Q(H): {HydroNumbers.Flow(minimum)}–{HydroNumbers.Flow(maximum)} м³/с. Дополните таблицу Q(H). Для расчёта выше Hмакс морфоствора добавьте точки съёмки. Экстраполяция не выполняется.");
        // Count vertices separately and strict segment interiors, so an exact knot
        // is counted once. Never sort by Q: that would silently connect different branches.
        double level=0;int matches=0;
        foreach(var point in data.Points)
            if(point.Discharge==discharge){level=point.Level;matches++;}
        for(int i=1;i<data.Points.Count;i++)
        {
            var a=data.Points[i-1];var b=data.Points[i];
            if(a.Discharge==b.Discharge&&discharge==a.Discharge)
                throw new ValidationException("Расходу соответствует диапазон уровней на горизонтальном участке Q(H). Однозначный H не определён.");
            if(discharge>Math.Min(a.Discharge,b.Discharge)&&discharge<Math.Max(a.Discharge,b.Discharge))
            {level=a.Level+(b.Level-a.Level)*(discharge-a.Discharge)/(b.Discharge-a.Discharge);matches++;}
        }
        if(matches!=1)throw new ValidationException("Расходу соответствуют несколько уровней H. Выделите однозначную ветвь Q(H).");
        return level;
    }
    public static List<RatingPoint> Manning(Project profile,double from,double to,double step,double n,double energySlope)
        =>Generate(profile,from,to,step,n,energySlope,RatingCalculationMethod.Manning);

    public static string MethodName(RatingCalculationMethod method)=>method switch {
        RatingCalculationMethod.Manning=>"1 — Маннинга (SI)",
        RatingCalculationMethod.Zheleznyakov=>"2 — Железнякова (Шези)",
        RatingCalculationMethod.Gidr83Method1=>"3 — Павловского по средней глубине",
        _=>throw new ValidationException("Неизвестный метод расчёта Q(H).")
    };

    public static List<RatingPoint> GenerateAutomatic(Project profile,double step,double n,double energySlope,RatingCalculationMethod method,IReadOnlyList<CalculationSection>? sections=null)
    {
        var range=ProfileLevelRange.FromProfile(profile,sections);
        if(range.Maximum<=range.Minimum)throw new ValidationException($"Морфоствор не задаёт диапазон уровней выше дна русла. {range.LimitDescription}");
        return Generate(profile,range.Minimum,range.Maximum,step,n,energySlope,method,sections,includeUpperEndpoint:true);
    }

    public static List<RatingPoint> Generate(Project profile,double from,double to,double step,double n,double energySlope,RatingCalculationMethod method,IReadOnlyList<CalculationSection>? sections=null,bool includeUpperEndpoint=false)
    {
        sections??=SectorMarkup.HasMarkup(profile)?ProfileSectors.Read(profile):null;
        var methodName=MethodName(method);
        var range=ProfileLevelRange.FromProfile(profile,sections);
        if(!double.IsFinite(from)||!double.IsFinite(to)||!double.IsFinite(step)||step<=0||to<=from||(to-from)/step>999||Math.Abs(from)>1e9||Math.Abs(to)>1e9)throw new ValidationException("Проверьте диапазон уровней и шаг: от 2 до 1000 точек.");
        if(sections is not {Count:>0}&&(!double.IsFinite(n)||n<=0||n>1||!double.IsFinite(energySlope)||energySlope<=0||energySlope>1)) throw new ValidationException("Явно задайте n и уклон потерь энергии S в долях (м/м), оба больше нуля и не больше 1.");
        // Open edges mean the supplied section cannot establish the area of the full flow.
        range.EnsureCovered(to);
        int count=(int)Math.Floor((to-from)/step+1e-10)+1;
        if(includeUpperEndpoint&&from+(count-1)*step<to-1e-10*Math.Max(1,to-from))count++;
        if(count>1000)throw new ValidationException("Расчётный диапазон содержит больше 1000 уровней. Увеличьте шаг.");
        if(count<2)throw new ValidationException("Шаг больше диапазона: задайте не менее двух уровней.");
        // Keep retained per-stage detail within the 16 MiB project budget before allocating it.
        if((long)count*(sections?.Count??0)>ProjectValidator.MaxFileBytes/512)
            throw new ValidationException("Слишком много уровней и секторов для сохранения детализации в проекте 16 МБ. Увеличьте шаг уровней или сократите расчётный диапазон.");
        var result=new List<RatingPoint>(count);
        var copy=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(profile))!;
        string basis=method switch {
            RatingCalculationMethod.Manning=>"R=ω/P",
            RatingCalculationMethod.Zheleznyakov=>"R=ω/P; g=9.81 м/с²; lg=log10",
            RatingCalculationMethod.Gidr83Method1=>"формула Gidr83, метод 1; h=ω/B",
            _=>throw new ValidationException("Неизвестный метод расчёта Q(H).")
        };
        string slopeName=method==RatingCalculationMethod.Gidr83Method1?"J":"S";
        var source=$"{methodName}; {basis}; n={n.ToString("R",CultureInfo.InvariantCulture)}; {slopeName}={energySlope.ToString("R",CultureInfo.InvariantCulture)} м/м";
        for(int i=0;i<count;i++)
        {
            double h=includeUpperEndpoint&&i==count-1?to:from+i*step;
            if(sections is {Count:>0})
            {
                var combined=SectionCalculation.Calculate(copy,h,energySlope,method,sections);
                result.Add(new RatingPoint {Level=h,Discharge=combined.Discharge,Area=combined.Area,Width=combined.Width,
                    Source=$"{methodName}; {basis}; участков={sections.Count}; n, продольный уклон (м/м) и границы — в SectionResults",SectionResults=combined.Sections});
                continue;
            }
            copy.WaterLevel=h; var m=Hydraulics.Calculate(copy);
            double v=SectionCalculation.Velocity(m.Area,m.WetWidth,m.WettedPerimeter,n,energySlope,method);
            result.Add(new RatingPoint {Level=h,Discharge=m.Area*v,Area=m.Area,Width=m.WetWidth,Source=source});
        }
        Validate(new RatingData {Points=result});
        return result;
    }
}
public static class SceneLayout
{
    public static DrawingScene Join(IEnumerable<DrawingScene> scenes,double gap=20)
    {
        var all=new List<SceneEntity>();double offset=0,maxH=0;
        foreach(var scene in scenes)
        {
            var dx=offset-scene.Bounds.MinX;var dy=-scene.Bounds.MinY;
            ScenePoint P(ScenePoint p)=>new(p.X+dx,p.Y+dy);
            foreach(var e in scene.Entities) all.Add(e switch {
                SceneLine l=>l with{Start=P(l.Start),End=P(l.End)},
                ScenePolyline p=>p with{Points=p.Points.Select(P).ToArray()},
                SceneText t=>t with{Position=P(t.Position)}, _=>throw new InvalidOperationException() });
            offset+=scene.Bounds.Width+gap;maxH=Math.Max(maxH,scene.Bounds.Height);
        }
        if(all.Count==0)throw new ValidationException("Нет данных для чертежа.");
        return new(all,new(0,0,offset-gap,maxH)) {Notes=scenes.SelectMany(s=>s.Notes).ToArray()};
    }
}
public enum RatingQuantity { Discharge=1, Area=2, MeanVelocity=3, Width=4 }

public static class RatingDrawing
{
    public static void AutoFit(RatingData data,int selection=0,Project? sourceProfile=null)
    {
        RatingEngine.Validate(data);
        var h=AxisGrid.Create(data.Points[0].Level,data.Points[^1].Level);
        double width=selection==0?(data.PaperSize=="A4"?40:110):(data.PaperSize=="A4"?95:180);
        data.LevelScale=ChartScale.Denominator(h.Span,selection==0?(data.PaperSize=="A4"?60:70):100);
        double Scale(IEnumerable<double> values,double fallback,double ratio=1){var array=values.ToArray();if(array.Length<2)return fallback;return ChartScale.Denominator(AxisGrid.Horizontal(array.Min(),array.Max()).Span,width*ratio);}
        data.DischargeScale=Scale(data.Points.Select(p=>p.Discharge),data.DischargeScale);
        data.AreaScale=Scale(data.Points.Where(p=>p.Area.HasValue).Select(p=>p.Area!.Value),data.AreaScale,selection==0?.1:1);
        double? bedLevel=VelocityBoundaryLevel(sourceProfile);
        data.VelocityScale=Scale(data.Points.Select(p=>CurveValue(p,RatingQuantity.MeanVelocity,bedLevel)).OfType<double>(),data.VelocityScale,selection==0?.35:1);
        double sheetWidth=data.PaperSize=="A4"?257:380;
        for(int attempt=0;attempt<10&&Build(data,"",selection,sourceProfile:sourceProfile).Bounds.Width>sheetWidth;attempt++)
        {data.DischargeScale=ChartScale.RoundUp(data.DischargeScale*1.25);data.AreaScale=ChartScale.RoundUp(data.AreaScale*1.25);data.VelocityScale=ChartScale.RoundUp(data.VelocityScale*1.25);}
    }
    // The zero is a plotting limit at a verified bed elevation, never a replacement for missing observations.
    public static double? VelocityBoundaryLevel(Project? sourceProfile)
    {
        if(sourceProfile?.Kind!="Profile"||sourceProfile.Points.Count<2)return null;
        double bed=sourceProfile.Points.Min(p=>p.Elevation);
        return double.IsFinite(bed)?bed:null;
    }
    public static double? CurveValue(RatingPoint point,RatingQuantity quantity,double? bedLevel=null)=>quantity switch
    {
        RatingQuantity.Discharge=>point.Discharge,
        RatingQuantity.Area=>point.Area,
        RatingQuantity.MeanVelocity=>point.Area==0&&point.Discharge==0&&bedLevel is double bed&&Math.Abs(point.Level-bed)<=1e-9?0:point.MeanVelocity,
        RatingQuantity.Width=>point.Width,
        _=>throw new ValidationException("Неизвестная величина кривой.")
    };
    public static DrawingScene Build(RatingData data,string river,int selection=0,Project? presentation=null,Project? sourceProfile=null)
    {
        RatingEngine.Validate(data);
        if(selection is <0 or >4)throw new ValidationException("Неизвестная кривая.");
        var scenes=new List<DrawingScene>();var panels=new List<Project>();var details=new List<string>();
        double? bedLevel=VelocityBoundaryLevel(sourceProfile);
        for(int k=1;k<=(selection==4?4:3);k++)
        {
            if(selection!=0&&selection!=k)continue;
            double? Value(RatingPoint row)=>CurveValue(row,(RatingQuantity)k,bedLevel);
            var known=data.Points.Where(row=>Value(row).HasValue).ToArray();
            if(known.Length<2) {if(selection!=0)throw new ValidationException("Для выбранной кривой нужны минимум две известные точки. Неизвестные значения не заменяются нулями.");continue;}
            double horizontal=k==1?data.DischargeScale:k==2?data.AreaScale:k==3?data.VelocityScale:
                ChartScale.Denominator(AxisGrid.Horizontal(known.Min(p=>p.Width!.Value),known.Max(p=>p.Width!.Value)).Span,200);
            var p=new Project {Kind="Curve",Title=k==1?"Q=f(H)":k==2?"ω=f(H)":k==3?"Vср=f(H)":"B=f(H)",River=river,Datum=data.Points[0].Level,HorizontalScale=horizontal,VerticalScale=data.LevelScale,XAxisTitle=k==1?"Расход Q, м³/с":k==2?"Площадь ω, м²":k==3?"Скорость Vср, м/с":"Ширина B, м",YAxisTitle=HeightReference.LevelAxis,PaperSize=data.PaperSize};
            if(presentation!=null&&selection!=0)
            {p.Title=presentation.Title;p.River=presentation.River;p.HorizontalScale=presentation.HorizontalScale;p.VerticalScale=presentation.VerticalScale;p.PaperSize=presentation.PaperSize;p.Date=presentation.Date;}
            var runs=new List<IReadOnlyList<SurveyPoint>>();var run=new List<SurveyPoint>();
            void Flush(){if(run.Count>0)runs.Add(run);run=new();}
            foreach(var row in data.Points){if(Value(row) is double value)run.Add(new(){Distance=value,Elevation=row.Level});else Flush();}Flush();
            p.Points=runs.SelectMany(r=>r).ToList();p.SmoothCurves=presentation?.SmoothCurves??data.SmoothCurves;
            var scene=HydraulicChartDrawing.Build(p,AxisGrid.Create(data.Points[0].Level,data.Points[^1].Level),legend:false,runs:runs);
            if(data.Points.Count>known.Length)details.Add($"Неизвестных точек: {data.Points.Count-known.Length}. {p.Title}: пропуски разрывают линию.");
            if(k==3&&known.Any(row=>row.MeanVelocity==null))details.Add($"Начало V(H): V=0 при H={HydroNumbers.Level(bedLevel!.Value,CultureInfo.InvariantCulture)} м — предельное значение у дна.");
            scenes.Add(scene);panels.Add(p);
        }
        return HydraulicChartDrawing.AddLegend(SceneLayout.Join(scenes,gap:10),panels,(presentation?.Title??data.Title)+(string.IsNullOrWhiteSpace(river)?"":" · "+river),details) with {Notes=data.Points.Select(p=>$"H={p.Level.ToString("R",CultureInfo.InvariantCulture)}; Q={p.Discharge.ToString("R",CultureInfo.InvariantCulture)}; area={p.Area?.ToString("R",CultureInfo.InvariantCulture)??"unknown"}; width={p.Width?.ToString("R",CultureInfo.InvariantCulture)??"unknown"}; source={p.Source}"+(p.SectionResults.Count>0?"; sections="+JsonSerializer.Serialize(p.SectionResults):"")).Prepend("GidrNext rating table: "+data.Title).ToArray()};
    }
}
