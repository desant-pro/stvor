using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace GidrNext;

public enum TerrainKind { Unassigned, Floodplain, Channel, Island }
public enum PointBoundaryKind { Boundary, WaterEdge, Island }

// A marker describes the interval starting at a surveyed point. At the final
// point it records the edge classification, without adding an unsurveyed interval.
public sealed class SectorMarker : INotifyPropertyChanged
{
    TerrainKind kind;
    string name="";
    double? roughnessN,slope,inheritedSlope;
    [JsonConverter(typeof(JsonStringEnumConverter<TerrainKind>))]
    public TerrainKind Kind {get=>kind;set=>Set(ref kind,value);}
    public string Name {get=>name;set=>Set(ref name,value);}
    public double? RoughnessN {get=>roughnessN;set=>Set(ref roughnessN,value);}
    public double? Slope {get=>slope;set{Set(ref slope,value);Notify(nameof(EffectiveSlope));Notify(nameof(Description));}}
    [JsonIgnore]
    public double? EffectiveSlope {get=>Slope??inheritedSlope;set=>Slope=value;}
    [JsonIgnore]
    public string Label=>Kind switch {TerrainKind.Floodplain=>"Пойма",TerrainKind.Channel=>"Русло",TerrainKind.Island=>"Остров",_=>"Не размечено"};
    [JsonIgnore]
    public string Color=>Kind switch {TerrainKind.Floodplain=>"#E3F2DF",TerrainKind.Channel=>"#DDF1FA",TerrainKind.Island=>"#EBEFCB",_=>"#FFFFFF"};
    [JsonIgnore]
    public string Description=>$"{(string.IsNullOrWhiteSpace(Name)?Label:Name)}. n и I относятся ко всему сектору. "+(Slope.HasValue?"Собственный продольный уклон.":"Общий продольный уклон створа.");
    public void InheritSlope(double? value){inheritedSlope=value;Notify(nameof(EffectiveSlope));Notify(nameof(Description));}
    public SectorMarker Copy()=>new(){Kind=Kind,Name=Name,RoughnessN=RoughnessN,Slope=Slope};
    public event PropertyChangedEventHandler? PropertyChanged;
    void Notify(string name)=>PropertyChanged?.Invoke(this,new(name));
    void Set<T>(ref T field,T value,[CallerMemberName]string? name=null){if(EqualityComparer<T>.Default.Equals(field,value))return;field=value;Notify(name!);}
}

public static class SectorMarkup
{
    public static bool HasMarkup(Project profile)=>profile?.Points?.Any(p=>p!=null&&(p.SectionStart!=null||p.BoundaryMark!=null))==true;
    public static void ValidateParameter(double? value,string name)
    {
        if(value is double v&&(!double.IsFinite(v)||v<=0||v>1))throw new ValidationException(name+": необходимо число больше 0 и не больше 1 (уклон хранится в м/м).");
    }
    public static void AttachRows(Project profile)
    {
        SectorMarker? active=null;
        foreach(var p in profile.Points)
        {
            if(p.SectionStart is {} marker){active=marker;marker.InheritSlope(profile.DefaultSlope);}
            p.AttachSector(active);
        }
    }
    public static void Mark(Project profile,int first,int last,TerrainKind kind)
    {
        if(first<0||last<first||last>=profile.Points.Count||!Enum.IsDefined(kind)||kind==TerrainKind.Unassigned)
            throw new ValidationException("Выберите строку или две граничные точки сектора.");
        AttachRows(profile);
        var boundary=kind switch{TerrainKind.Channel=>PointBoundaryKind.WaterEdge,TerrainKind.Island=>PointBoundaryKind.Island,_=>PointBoundaryKind.Boundary};
        // Outside the marked channel/island the initial classification is floodplain.
        // Its hydraulic inputs remain unknown until explicitly entered.
        if(first>0&&profile.Points[0].SectionStart==null)
        {
            profile.Points[0].SectionStart=new(){Kind=TerrainKind.Floodplain};profile.Points[0].BoundaryMark=PointBoundaryKind.Boundary;
            AttachRows(profile);
        }
        // An explicit end-boundary command can finish an older pair of Channel
        // starts. Do not reinterpret saved roughness subdivisions merely on load.
        if(first==last&&last==profile.Points.Count-1&&kind==TerrainKind.Floodplain)
        {
            CloseOlderWaterEdgePair(profile,last);
            AttachRows(profile);
            if(last>0&&profile.Points[last-1].Sector is {Kind:TerrainKind.Floodplain} measured)
            {
                // The end boundary is an annotation of the measured floodplain,
                // not a separate zero-width owner of n and slope.
                if(profile.Points[last].SectionStart is {} terminal)
                {
                    measured.RoughnessN=terminal.RoughnessN??measured.RoughnessN;
                    measured.Slope=terminal.Slope??measured.Slope;
                    if(!string.IsNullOrWhiteSpace(terminal.Name))measured.Name=terminal.Name;
                }
                profile.Points[last].SectionStart=null;
                profile.Points[last].BoundaryMark=boundary;
                AttachRows(profile);return;
            }
        }
        var old=profile.Points[first].Sector;
        // The interval BEFORE the point determines which bank it is. Repeating
        // the same water-edge command must never toggle the right bank back open.
        if(first==last&&kind==TerrainKind.Channel&&first>0&&profile.Points[first-1].Sector?.Kind==TerrainKind.Channel)
            kind=TerrainKind.Floodplain;
        var following=profile.Points[last].Sector;
        var restore=following==null||following.Kind==TerrainKind.Unassigned||(kind==TerrainKind.Channel&&following.Kind==TerrainKind.Channel)
            ?new SectorMarker{Kind=TerrainKind.Floodplain}:following.Copy();
        var existing=profile.Points[first].SectionStart;
        var marker=old?.Kind==kind?old.Copy():boundary==PointBoundaryKind.WaterEdge&&kind==TerrainKind.Floodplain&&existing!=null?existing.Copy():new SectorMarker{Kind=kind};
        marker.Kind=kind;
        profile.Points[first].SectionStart=marker;
        profile.Points[first].BoundaryMark=boundary;
        if(last>first)
        {
            var lastBoundary=profile.Points[last].BoundaryMark;
            for(int i=first+1;i<=last;i++){profile.Points[i].SectionStart=null;profile.Points[i].BoundaryMark=null;}
            profile.Points[last].SectionStart=restore;
            profile.Points[last].BoundaryMark=boundary==PointBoundaryKind.WaterEdge&&restore.Kind==TerrainKind.Floodplain?PointBoundaryKind.WaterEdge:lastBoundary;
        }
        AttachRows(profile);
    }
    static void CloseOlderWaterEdgePair(Project profile,int end)
    {
        int right=end-1;while(right>=0&&profile.Points[right].SectionStart==null)right--;
        if(right<1||profile.Points[right].SectionStart!.Kind!=TerrainKind.Channel)return;
        int left=right-1;while(left>=0&&profile.Points[left].SectionStart==null)left--;
        if(left<0||profile.Points[left].SectionStart!.Kind!=TerrainKind.Channel)return;
        // Only a pair of water edges (including the unlabelled older encoding)
        // can bound a channel. An intervening island or floodplain stops the scan.
        if(profile.Points[right].BoundaryMark is not (null or PointBoundaryKind.WaterEdge)
            ||profile.Points[left].BoundaryMark is not (null or PointBoundaryKind.WaterEdge))return;
        var repaired=profile.Points[right].SectionStart!.Copy();repaired.Kind=TerrainKind.Floodplain;
        profile.Points[right].SectionStart=repaired;
        profile.Points[right].BoundaryMark=profile.Points[left].BoundaryMark=PointBoundaryKind.WaterEdge;
    }
}
