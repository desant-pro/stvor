using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace GidrNext;

public sealed class Project
{
    public int Version { get; set; } = 1;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsDraft { get; set; }
    public string Title { get; set; } = "Поперечный профиль";
    public string River { get; set; } = "";
    public string Date { get; set; } = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string Kind { get; set; } = "Profile";
    public string XAxisTitle { get; set; } = "Расстояние, м";
    public string YAxisTitle { get; set; } = HeightReference.ElevationAxis;
    public bool? AutomaticScale {get;set;}
    public bool SmoothCurves {get;set;}
    public string PaperSize {get;set;} = "A3";
    public double? WaterLevel { get; set; }
    public double HorizontalScale { get; set; } = 500;
    public double VerticalScale { get; set; } = 100;
    public double Datum { get; set; } = 90;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? DefaultSlope { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ProfileSheetOptions? ProfileSheet { get; set; }
    public List<SurveyPoint> Points { get; set; } = new();
}

public sealed class SurveyPoint : INotifyPropertyChanged
{
    string label = "";
    double distance, elevation;
    double? velocity;
    SectorMarker? sectionStart;
    PointBoundaryKind? boundaryMark;
    public string Label { get => label; set => Set(ref label, value); }
    public double Distance { get => distance; set => Set(ref distance, value); }
    public double Elevation { get => elevation; set => Set(ref elevation, value); }
    public double? Velocity { get => velocity; set => Set(ref velocity, value); }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SectorMarker? SectionStart { get => sectionStart; set => Set(ref sectionStart,value); }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<PointBoundaryKind>))]
    public PointBoundaryKind? BoundaryMark {get=>boundaryMark;set{Set(ref boundaryMark,value);PropertyChanged?.Invoke(this,new(nameof(SectorCaption)));}}
    [System.Text.Json.Serialization.JsonIgnore]
    public SectorMarker? Sector { get; private set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string SectorCaption=>BoundaryMark is {} boundary?"▶ "+(boundary switch{PointBoundaryKind.WaterEdge=>"Урез",PointBoundaryKind.Island=>"Остров",_=>"Граница"})
        :SectionStart!=null?"▶ "+(SectionStart.Kind switch{TerrainKind.Channel=>"Урез",TerrainKind.Island=>"Остров",TerrainKind.Floodplain=>"Граница",_=>"Не размечено"}):Sector?.Label??"";
    public void AttachSector(SectorMarker? value)
    {
        if(ReferenceEquals(Sector,value))return;
        Sector=value;PropertyChanged?.Invoke(this,new(nameof(Sector)));PropertyChanged?.Invoke(this,new(nameof(SectorCaption)));
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public sealed class ValidationException(string message) : Exception(message);

public static class ProjectValidator
{
    public const int MaxPoints = 10_000;
    public const int MaxFileBytes = 16 * 1024 * 1024;
    static void Number(double value, string name)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > 1e9)
            throw new ValidationException($"{name}: необходимо конечное число от −1 000 000 000 до 1 000 000 000.");
    }
    static void Text(string? value, string name, int length)
    {
        if (value == null || value.Length > length || value.Any(char.IsControl))
            throw new ValidationException($"{name}: допустимо до {length} символов без управляющих знаков.");
    }
    public static void Validate(Project project,bool allowDraft=false)
    {
        if (project == null) throw new ValidationException("Проект отсутствует.");
        if (project.Version != 1) throw new ValidationException("Неподдерживаемая версия проекта.");
        Text(project.Title, "Название", 100); Text(project.River, "Водоток", 100); Text(project.Date, "Дата", 40);
        if (project.Kind is not ("Profile" or "Curve" or "Velocity")) throw new ValidationException("Неизвестный вид графика.");
        Text(project.XAxisTitle, "Ось X", 80); Text(project.YAxisTitle, "Ось Y", 80);
        if(project.PaperSize is not ("A3" or "A4"))throw new ValidationException("Выберите формат A3 или A4.");
        if(project.WaterLevel is double waterLevel)Number(waterLevel, "Уровень воды");
        Number(project.Datum, "Условный горизонт");
        SectorMarkup.ValidateParameter(project.DefaultSlope,"Общий продольный уклон, м/м");
        project.ProfileSheet?.Validate();
        Number(project.HorizontalScale, "Горизонтальный масштаб"); Number(project.VerticalScale, "Вертикальный масштаб");
        if (project.HorizontalScale < 0.01 || project.VerticalScale < 0.01)
            throw new ValidationException("Знаменатели масштабов должны быть не меньше 0,01.");
        if (project.Points == null || project.Points.Count < (allowDraft&&project.IsDraft?0:2) || project.Points.Count > MaxPoints)
            throw new ValidationException($"Профиль должен содержать от 2 до {MaxPoints} точек.");
        for (int i = 0; i < project.Points.Count; i++)
        {
            var p = project.Points[i];
            if (p == null) throw new ValidationException($"Точка {i + 1} отсутствует.");
            Number(p.Distance, $"Строка {i + 1}: расстояние"); Number(p.Elevation, $"Строка {i + 1}: отметка");
            if(p.BoundaryMark is {} boundary&&(project.Kind!="Profile"||!Enum.IsDefined(boundary)))throw new ValidationException($"Строка {i+1}: некорректная отметка границы или уреза.");
            Text(p.Label, $"Строка {i + 1}: подпись", 40);
            if (p.Velocity is double v) Number(v, $"Строка {i + 1}: скорость");
            if(p.SectionStart is {} marker)
            {
                if(project.Kind!="Profile"||!Enum.IsDefined(marker.Kind))throw new ValidationException($"Строка {i+1}: некорректный тип сектора.");
                Text(marker.Name,$"Строка {i+1}: название сектора",60);
                SectorMarkup.ValidateParameter(marker.RoughnessN,$"Строка {i+1}: n");
                SectorMarkup.ValidateParameter(marker.Slope,$"Строка {i+1}: продольный уклон, м/м");
            }
            if (project.Kind == "Profile" && i > 0 && p.Distance <= project.Points[i - 1].Distance)
                throw new ValidationException($"Строка {i + 1}: расстояния должны строго возрастать; дубли и обратный порядок недопустимы.");
        }
    }
}

public static class ProjectFiles
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public static Project Load(string path)
    {
        if (new FileInfo(path).Length > ProjectValidator.MaxFileBytes) throw new ValidationException("Файл проекта превышает 16 МБ.");
        try
        {
            var project = JsonSerializer.Deserialize<Project>(File.ReadAllText(path, Encoding.UTF8), Options)
                ?? throw new ValidationException("Пустой файл проекта.");
            ProjectValidator.Validate(project); return HydraulicCharts.Orient(project);
        }
        catch (JsonException e) { throw new ValidationException("Некорректный JSON проекта: " + e.Message); }
    }
    public static void Save(Project project, string path)
    {
        ProjectValidator.Validate(project);
        var content = JsonSerializer.Serialize(project, Options);
        if (Encoding.UTF8.GetByteCount(content) > ProjectValidator.MaxFileBytes) throw new ValidationException("Проект превышает 16 МБ.");
        SafeFiles.Write(path, content, new UTF8Encoding(false));
    }
}

internal static class SafeFiles
{
    public static void Write(string path, string content, Encoding encoding)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content, encoding);
            if (File.Exists(path)) File.Replace(temporary, path, path + ".bak", true);
            else File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

public static class CsvImport
{
    static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["distance"] = "distance", ["station"] = "distance", ["расстояние"] = "distance", ["расстояние, м"] = "distance", ["расстояние м"] = "distance", ["пикет"] = "distance", ["x"] = "distance",
        ["elevation"] = "elevation", ["level"] = "elevation", ["отметка"] = "elevation", ["отметка, м"] = "elevation", ["отметка м"] = "elevation", ["z"] = "elevation", ["y"] = "elevation",
        ["depth"] = "depth", ["глубина"] = "depth", ["глубина, м"] = "depth", ["глубина м"] = "depth",
        ["velocity"] = "velocity", ["скорость"] = "velocity", ["скорость, м/с"] = "velocity", ["скорость м/с"] = "velocity", ["v"] = "velocity",
        ["label"] = "label", ["name"] = "label", ["название"] = "label", ["точка"] = "label", ["номер"] = "label", ["№"] = "label"
    };
    public static List<SurveyPoint> Parse(string text, double? waterLevel, bool depthMode = false, string kind = "Profile")
    {
        if(depthMode&&!waterLevel.HasValue)throw new ValidationException("Для ввода глубин сначала задайте уровень воды.");
        if (text.Length > ProjectValidator.MaxFileBytes || Encoding.UTF8.GetByteCount(text) > ProjectValidator.MaxFileBytes)
            throw new ValidationException("Таблица превышает 16 МБ.");
        text = text.TrimStart('\uFEFF');
        char separator = DetectSeparator(text);
        var rows = ReadRows(text, separator);
        if (rows.Count < 2) throw new ValidationException("Нужны как минимум две точки.");
        var headers = rows[0];
        var indexes = new Dictionary<string, int>();
        string height = depthMode ? "depth" : "elevation";
        bool IsNumber(string value) => double.TryParse(separator == ',' ? value.Trim() : value.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        bool headerless = headers.Count == 2 && headers.All(IsNumber);
        int firstDataRow = headerless ? 0 : 1;
        if (headerless) { indexes.Add("distance", 0); indexes.Add(height, 1); }
        else
        {
            // A selected generic graph gives these two columns their explicit X,Y roles.
            // No inference is made from numeric values or from arbitrary multi-column tables.
            var curveHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "x", "y", "h", "q", "ω", "w", "v", "b", "уровень", "расход", "площадь", "скорость", "ширина" };
            string AxisName(string value) => value.Trim().Split([',', '('], 2)[0].Trim();
            if (kind != "Profile" && headers.Count == 2 && headers.All(v => curveHeaders.Contains(AxisName(v))))
            { indexes.Add("distance", 0); indexes.Add(height, 1); }
            else for (int c = 0; c < headers.Count; c++)
                if (Names.TryGetValue(headers[c].Trim(), out var name) && !indexes.TryAdd(name, c))
                    throw new ValidationException($"Повтор заголовка: {headers[c]}.");
        }
        if (rows.Count - firstDataRow < 2) throw new ValidationException("Нужны как минимум две точки данных.");
        if (!indexes.ContainsKey("distance") || !indexes.ContainsKey(height))
            throw new ValidationException(depthMode ? "В режиме глубин нужны заголовки «расстояние» и «глубина»." : "Нужны заголовки «расстояние» и «отметка». Для глубин явно выберите режим импорта глубин.");
        double ParseNumber(string value, int row, string column)
        {
            value = value.Trim();
            if (separator != ',') value = value.Replace(',', '.');
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
                throw new ValidationException($"Строка {row}, {column}: «{value}» не является конечным числом.");
            return number;
        }
        var result = new List<SurveyPoint>(rows.Count - firstDataRow);
        for (int r = firstDataRow; r < rows.Count; r++)
        {
            if (rows[r].Count != headers.Count) throw new ValidationException($"Строка {r + 1}: число ячеек не совпадает с заголовком.");
            double z = ParseNumber(rows[r][indexes[height]], r + 1, height);
            if (depthMode && z < 0) throw new ValidationException($"Строка {r + 1}: глубина не может быть отрицательной.");
            result.Add(new SurveyPoint
            {
                Label = indexes.TryGetValue("label", out int label) ? rows[r][label] : (r - firstDataRow + 1).ToString(CultureInfo.InvariantCulture),
                Distance = ParseNumber(rows[r][indexes["distance"]], r + 1, "расстояние"),
                Elevation = depthMode ? waterLevel!.Value - z : z,
                Velocity = indexes.TryGetValue("velocity", out int v) && !string.IsNullOrWhiteSpace(rows[r][v])
                    ? ParseNumber(rows[r][v], r + 1, "скорость") : null
            });
        }
        ProjectValidator.Validate(new Project { WaterLevel = waterLevel, Points = result, Kind = kind });
        return result;
    }
    internal static char DetectSeparator(string text)
    {
        bool quoted = false; int tabs = 0, semicolons = 0;
        foreach (char c in text)
        {
            if (c == '"') quoted = !quoted;
            if (!quoted)
            {
                if (c is '\r' or '\n') break;
                if (c == '\t') tabs++; if (c == ';') semicolons++;
            }
        }
        return tabs > 0 ? '\t' : semicolons > 0 ? ';' : ',';
    }
    internal static List<List<string>> ReadRows(string text, char separator, int maxDataRows = ProjectValidator.MaxPoints)
    {
        var rows = new List<List<string>>(); var row = new List<string>(); var cell = new StringBuilder();
        bool quoted = false, closedQuote = false;
        void AddCell() { row.Add(cell.ToString()); cell.Clear(); closedQuote = false; }
        void AddRow()
        {
            AddCell(); rows.Add(row); row = new();
            if (rows.Count > maxDataRows + 1) throw new ValidationException($"В таблице более {maxDataRows} строк данных.");
        }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else { quoted = false; closedQuote = true; }
                }
                else cell.Append(c);
            }
            else if (c == separator) AddCell();
            else if (c is '\r' or '\n') { AddRow(); if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++; }
            else if (c == '"' && cell.Length == 0 && !closedQuote) quoted = true;
            else if (closedQuote || c == '"') throw new ValidationException("Неправильные кавычки CSV.");
            else cell.Append(c);
        }
        if (quoted) throw new ValidationException("В CSV не закрыты кавычки.");
        if (cell.Length > 0 || row.Count > 0 || closedQuote) AddRow();
        return rows;
    }
}

public readonly record struct WetSegment(double X1, double Z1, double X2, double Z2, double? V1, double? V2);
public sealed record SectionMetrics(double Area, double WettedPerimeter, double WetWidth, double MeanDepth, double MaxDepth, double? Discharge);
public static class Hydraulics
{
    // Piecewise-linear bed. Separate pools are integrated independently; dry gaps have no width or perimeter.
    public static IReadOnlyList<WetSegment> WetSegments(Project project)
    {
        ProjectValidator.Validate(project);
        if (project.Kind != "Profile") throw new ValidationException("Гидравлические показатели доступны только для поперечного профиля.");
        if(project.WaterLevel is not double wl)return [];
        var result = new List<WetSegment>();
        for (int i = 1; i < project.Points.Count; i++)
        {
            var a = project.Points[i - 1]; var b = project.Points[i];
            if (a.Elevation >= wl && b.Elevation >= wl) continue;
            double start = a.Elevation > wl ? (a.Elevation - wl) / (a.Elevation - b.Elevation) : 0;
            double end = b.Elevation > wl ? (wl - a.Elevation) / (b.Elevation - a.Elevation) : 1;
            double X(double t) => a.Distance + t * (b.Distance - a.Distance);
            double Z(double t) => a.Elevation + t * (b.Elevation - a.Elevation);
            double? V(double t) => t == 0 ? a.Velocity : t == 1 ? b.Velocity : a.Velocity.HasValue && b.Velocity.HasValue ? a.Velocity.Value + t * (b.Velocity.Value - a.Velocity.Value) : null;
            result.Add(new WetSegment(X(start), Z(start), X(end), Z(end), V(start), V(end)));
        }
        return result;
    }
    public static SectionMetrics Calculate(Project project)
    {
        if(project.WaterLevel is not double waterLevel)throw new ValidationException("Задайте уровень воды для расчёта характеристик сечения.");
        var segments = WetSegments(project); double area = 0, perimeter = 0, width = 0, maxDepth = 0, q = 0; bool known = true;
        foreach (var s in segments)
        {
            double dx = s.X2 - s.X1, dz = s.Z2 - s.Z1;
            double h1 = Math.Max(0, waterLevel - s.Z1), h2 = Math.Max(0, waterLevel - s.Z2);
            area += dx * (h1 + h2) / 2; perimeter += Math.Sqrt(dx * dx + dz * dz); width += dx;
            maxDepth = Math.Max(maxDepth, Math.Max(h1, h2));
            // Explicit trapezoidal quadrature of depth × local velocity, not an exact product integral.
            if ((h1 > 0 && !s.V1.HasValue) || (h2 > 0 && !s.V2.HasValue)) known = false;
            else q += dx * (h1 * (s.V1 ?? 0) + h2 * (s.V2 ?? 0)) / 2;
        }
        return new(area, perimeter, width, width > 0 ? area / width : 0, maxDepth, known ? q : null);
    }
}

public readonly record struct ScenePoint(double X, double Y);
public readonly record struct SceneBounds(double MinX, double MinY, double MaxX, double MaxY)
{
    public double Width => MaxX - MinX;
    public double Height => MaxY - MinY;
}
public abstract record SceneEntity(string Layer, int Color)
{
    // Presentation overlays stay visible in editors, including composed scenes,
    // but never become drawing entities or layers in an exported document.
    public bool PreviewOnly { get; init; }
}
public sealed record SceneLine(ScenePoint Start, ScenePoint End, string Layer, int Color) : SceneEntity(Layer, Color);
public sealed record ScenePolyline(IReadOnlyList<ScenePoint> Points, string Layer, int Color, bool Closed = false) : SceneEntity(Layer, Color)
{
    public bool Filled { get; init; }
}
public sealed record SceneText(ScenePoint Position, string Text, double Height, string Layer, int Color, double Rotation = 0) : SceneEntity(Layer, Color)
{
    public bool RightAligned {get;init;}
}
public sealed record DrawingScene(IReadOnlyList<SceneEntity> Entities, SceneBounds Bounds)
{
    public IReadOnlyList<string> Notes {get;init;} = Array.Empty<string>();
}

public static class Drawing
{
    public static DrawingScene Build(Project project,AxisGrid? verticalRange=null,RatingData? ratings=null)
    {
        ProjectValidator.Validate(project); project=HydraulicCharts.Orient(project); var e = new List<SceneEntity>();
        if (project.Kind != "Profile") return HeightReference.IsLevelAxis(project.YAxisTitle)
            ?HydraulicChartDrawing.Build(project,verticalRange):BuildCurve(project,verticalRange);
        var xGrid=AxisGrid.Horizontal(project.Points.Min(p=>p.Distance),project.Points[^1].Distance);
        double x0=xGrid.Minimum,sx=1000/project.HorizontalScale,sy=1000/project.VerticalScale,axisX=-x0*sx;
        ScenePoint P(double x, double z) => new((x - x0) * sx, (z - project.Datum) * sy);
        string F(double n) => HydroNumbers.Format(n,culture:CultureInfo.InvariantCulture);
        void Line(double x1, double y1, double x2, double y2, string layer, int color) => e.Add(new SceneLine(new(x1, y1), new(x2, y2), layer, color));
        void Text(double x, double y, string value, double h = 2.5, string layer = "ANNOTATION", int color = 7) => e.Add(new SceneText(new(x, y), value, h, layer, color));
        var designLevels=ProfileSheetDrawing.Levels(project,ratings);
        double water=project.WaterLevel??double.NegativeInfinity;
        double terrainTop=project.Points.Max(p=>p.Elevation);
        double highestLevel=Math.Max(Math.Max(terrainTop,water),designLevels.Select(l=>l.Level).DefaultIfEmpty(double.NegativeInfinity).Max());
        // Reserve physical drawing space above the entire terrain contour for
        // every shelf, including the lowest label in a shared water-level stack.
        int labelCount=designLevels.Count+(project.WaterLevel.HasValue?1:0);
        double annotationTop=labelCount>0?highestLevel+(labelCount*6+8)/sy:highestLevel;
        var yGrid=AxisGrid.Create(new[]{project.Points.Min(p=>p.Elevation)}.Concat(designLevels.Select(l=>l.Level)).Min(),annotationTop);
        double xmin=0,xmax=xGrid.Span*sx;
        double ymin=(yGrid.Minimum-project.Datum)*sy,ymax=(yGrid.Maximum-project.Datum)*sy;
        e.Add(new ScenePolyline(project.Points.Select(p => P(p.Distance, p.Elevation)).ToArray(), "BED", 3));
        var wetSegments=Hydraulics.WetSegments(project).ToArray();
        foreach (var s in wetSegments) e.Add(new SceneLine(P(s.X1, water), P(s.X2, water), "WATER", 4));
        if(SectorMarkup.HasMarkup(project))
        {
            SectorMarker? active=null;
            for(int i=0;i<project.Points.Count;i++)
            {
                var p=project.Points[i];
                if(p.SectionStart is {} marker)
                {
                    active=marker;double x=P(p.Distance,p.Elevation).X;
                    e.Add(new SceneLine(new(x,ymin),P(p.Distance,p.Elevation),"MORPH_SECTORS",marker.Kind==TerrainKind.Channel?4:3){PreviewOnly=true});
                }
                else if(p.BoundaryMark!=null)
                {
                    double x=P(p.Distance,p.Elevation).X;
                    e.Add(new SceneLine(new(x,ymin),P(p.Distance,p.Elevation),"MORPH_SECTORS",active?.Kind==TerrainKind.Channel?4:3){PreviewOnly=true});
                }
                if(i+1<project.Points.Count&&active is {Kind:not TerrainKind.Unassigned})
                {
                    var next=project.Points[i+1];e.Add(new SceneLine(P(p.Distance,p.Elevation),P(next.Distance,next.Elevation),"MORPH_SECTOR_BED",active.Kind==TerrainKind.Channel?4:3){PreviewOnly=true});
                }
            }
        }
        foreach(double value in xGrid.Values)
        {
            double x=(value-x0)*sx;Line(x,ymin,x,ymax,"GRID",8);Text(x-2,ymin-5,HydroNumbers.Format(value,HeightReference.Quantity(project.XAxisTitle),CultureInfo.InvariantCulture),2.5);
        }
        foreach(double value in yGrid.Values){double y=(value-project.Datum)*sy;Line(xmin,y,xmax,y,"GRID",8);Text(axisX-22,y-1,HydroNumbers.Level(value,CultureInfo.InvariantCulture),2.5);}
        Line(xmin,ymin,xmax,ymin,"AXES",7);Line(axisX,ymin,axisX,ymax,"AXES",7);
        if(ymin<=0&&ymax>=0)Line(xmin,0,xmax,0,"DATUM",9);
        double headerLift=wetSegments.Length>0?12:0;
        Text(0, ymax + 20 + headerLift, project.Title, 4);
        Text(0, ymax + 14 + headerLift, $"{project.River}  {project.Date}", 3);
        Text(0, ymax + 8 + headerLift, $"МГ 1:{F(project.HorizontalScale)} • МВ 1:{F(project.VerticalScale)} • УГ {HydroNumbers.Level(project.Datum,CultureInfo.InvariantCulture)} м БС 77 г.", 2.5);
        Text(axisX-22,ymax+3,HeightReference.ElevationAxis,2.2);
        string waterLabel=project.WaterLevel.HasValue?$"УВ {HydroNumbers.Level(water,CultureInfo.InvariantCulture)} м БС 77 г.":"";
        if(wetSegments.Length>0&&designLevels.Count==0)
        {
            // Point to the middle of a continuous water surface, including all
            // its survey segments. Keep the shelf above the highest bed point.
            var anchor=P(ProfileSheetDrawing.WaterSurfaceMidpoint(project,water)!.Value,water);
            var elbow=new ScenePoint(anchor.X,Math.Max(anchor.Y,(terrainTop-project.Datum)*sy)+8);
            const double labelHeight=3;
            double textWidth=waterLabel.Length*labelHeight*.65;
            var end=new ScenePoint(elbow.X-textWidth-2,elbow.Y);
            e.Add(new ScenePolyline(new[]{anchor,elbow,end},"WATER_LEVEL",8));
            var arm1=new ScenePoint(anchor.X-1,anchor.Y+2.5);
            var arm2=new ScenePoint(anchor.X+1,anchor.Y+2.5);
            e.Add(new ScenePolyline(new[]{arm1,anchor,arm2},"WATER_LEVEL",8));
            e.Add(new SceneText(new(elbow.X-2,end.Y+1.5),waterLabel,labelHeight,"WATER_LEVEL_TEXT",4){RightAligned=true});
        }
        else if(project.WaterLevel.HasValue&&wetSegments.Length==0)Text(xmax+4,Math.Max(P(x0,water).Y,(terrainTop-project.Datum)*sy)+8,waterLabel+" · сухой профиль",2.5,"WATER_LEVEL_TEXT",4);
        Text(0, ymin - 11, "Расстояния и глубины — м; отметки — м БС 77 г.", 2.5);
        if(project.WaterLevel.HasValue)
        {
            var m = Hydraulics.Calculate(project);
            Text(0, ymin - 17, $"Площадь {HydroNumbers.Format(m.Area,HydroQuantity.Area,CultureInfo.InvariantCulture)} м²   Ширина {HydroNumbers.Format(m.WetWidth,HydroQuantity.Width,CultureInfo.InvariantCulture)} м   Глубина ср. {HydroNumbers.Format(m.MeanDepth,HydroQuantity.Depth,CultureInfo.InvariantCulture)} м   Глубина макс. {HydroNumbers.Format(m.MaxDepth,HydroQuantity.Depth,CultureInfo.InvariantCulture)} м");
        }
        // A separate editable schedule avoids overlapping station labels along dense measured profiles.
        int columns=project.PaperSize=="A4"?6:12; const double cell = 24, titleCell = 34, rowHeight = 7;
        for (int start = 0, batch = 0; (project.ProfileSheet?.PointSchedule??true)&&start < project.Points.Count; start += columns, batch++)
        {
            int count = Math.Min(columns, project.Points.Count - start); double top = ymin - 25 - batch * 42;
            string[] titles = ["Точка", "Расстояние, м", "Отм., м БС 77 г.", "Глубина, м"];
            for (int row = 0; row <= 4; row++) Line(0, top - row * rowHeight, titleCell + count * cell, top - row * rowHeight, "TABLE", 8);
            Line(0, top, 0, top - 28, "TABLE", 8);
            for (int c = 0; c <= count; c++) Line(titleCell + c * cell, top, titleCell + c * cell, top - 28, "TABLE", 8);
            for (int r = 0; r < 4; r++) Text(2, top - r * rowHeight - 5, titles[r], 2.2, "TABLE");
            for (int c = 0; c < count; c++)
            {
                var p = project.Points[start + c]; double x = titleCell + c * cell + 2;
                string label = string.IsNullOrEmpty(p.Label) ? (start + c + 1).ToString(CultureInfo.InvariantCulture) : p.Label;
                Text(x, top - 5, label, Math.Min(2.2, (cell - 4) / Math.Max(1, label.Length * 0.65)), "TABLE");
                Text(x, top - 12, F(p.Distance), 2.2, "TABLE"); Text(x, top - 19, HydroNumbers.Level(p.Elevation,CultureInfo.InvariantCulture), 2.2, "TABLE");
                Text(x, top - 26, project.WaterLevel.HasValue?HydroNumbers.Format(Math.Max(0,water-p.Elevation),HydroQuantity.Depth,CultureInfo.InvariantCulture):"—", 2.2, "TABLE");
            }
        }
        ProfileSheetDrawing.Add(e,project,ratings,designLevels,x0,sx,sy,ymin,ymax,xmax);
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        void Include(ScenePoint p) { minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y); }
        foreach (var item in e)
            switch (item)
            {
                case SceneLine l: Include(l.Start); Include(l.End); break;
                case ScenePolyline p: foreach (var point in p.Points) Include(point); break;
                case SceneText t: Include(t.Position); Include(new(t.Position.X + (t.RightAligned?-1:1)*t.Text.Length * t.Height * 0.65, t.Position.Y + t.Height * 1.3)); break;
            }
        return new(e.AsReadOnly(), new(minX - 8, minY - 8, maxX + 8, maxY + 8));
    }
    static DrawingScene BuildCurve(Project project,AxisGrid? verticalRange)
    {
        var e = new List<SceneEntity>();
        var xGrid=AxisGrid.Horizontal(project.Points.Min(p=>p.Distance),project.Points.Max(p=>p.Distance));
        double x0=xGrid.Minimum,sx=1000/project.HorizontalScale,sy=1000/project.VerticalScale,axisX=-x0*sx;
        ScenePoint P(SurveyPoint p) => new((p.Distance - x0) * sx, (p.Elevation - project.Datum) * sy);
        string F(double n) => HydroNumbers.Format(n,culture:CultureInfo.InvariantCulture);
        var points = project.Points.Select(P).ToArray();
        var yGrid=verticalRange??AxisGrid.Create(project.Points.Min(p=>p.Elevation),project.Points.Max(p=>p.Elevation));
        double xmax=xGrid.Span*sx,ymin=(yGrid.Minimum-project.Datum)*sy,ymax=(yGrid.Maximum-project.Datum)*sy;
        void Line(double x1, double y1, double x2, double y2, string layer = "GRID", int color = 8) => e.Add(new SceneLine(new(x1, y1), new(x2, y2), layer, color));
        void Text(double x, double y, string t, double h = 2.5) => e.Add(new SceneText(new(x, y), t, h, "ANNOTATION", 7));
        foreach(double value in xGrid.Values)
        {
            double x=(value-x0)*sx;Line(x,ymin,x,ymax);Text(x-2,ymin-5,HydroNumbers.Format(value,HeightReference.Quantity(project.XAxisTitle),CultureInfo.InvariantCulture),2.5);
        }
        foreach(double value in yGrid.Values){double y=(value-project.Datum)*sy;Line(0,y,xmax,y);Text(axisX-22,y-1,HydroNumbers.Format(value,HeightReference.Quantity(project.YAxisTitle),CultureInfo.InvariantCulture),2.5);}
        Line(0, ymin, xmax, ymin, "AXES", 7); Line(axisX,ymin,axisX,ymax,"AXES",7);
        e.Add(new ScenePolyline(points, "CURVE", 3));
        double textWidth=Math.Max(65,xmax),headerY=ymax+9;
        Text(0,headerY,$"МX 1:{F(project.HorizontalScale)}; МY 1:{F(project.VerticalScale)}",2.2);headerY+=6;
        var riverLines=DrawingText.Wrap($"{project.River} {project.Date}",textWidth,2.5).ToArray();
        for(int i=0;i<riverLines.Length;i++)Text(0,headerY+(riverLines.Length-1-i)*5,riverLines[i]);headerY+=riverLines.Length*5;
        var titleLines=DrawingText.Wrap(project.Title,textWidth,3.5).ToArray();
        for(int i=0;i<titleLines.Length;i++)Text(0,headerY+(titleLines.Length-1-i)*6,titleLines[i],3.5);headerY+=titleLines.Length*6;
        var xTitleLines=DrawingText.Wrap(HeightReference.AxisLabel(project.XAxisTitle),textWidth,2.5).ToArray();
        for(int i=0;i<xTitleLines.Length;i++)Text(0,ymin-12-i*5,xTitleLines[i]);
        Text(axisX-22,ymax+3,HeightReference.AxisLabel(project.YAxisTitle),2.2);
        double footerY=ymin-Math.Max(23,17+(xTitleLines.Length-1)*5);
        Text(0,footerY,$"Точек: {project.Points.Count}. Соединение отрезками.",2.2);
        for (int i = 0; i < project.Points.Count; i++)
        {
            var p = project.Points[i]; if (!string.IsNullOrWhiteSpace(p.Label)) Text(points[i].X + 1, points[i].Y + 2, p.Label, 2);
        }
        double minX = -30, minY = footerY - 8, maxX = xmax + 8, maxY = Math.Max(ymax + 34,headerY+8);
        foreach (var t in e.OfType<SceneText>()) { maxX = Math.Max(maxX, t.Position.X + t.Text.Length * t.Height * 0.65 + 8); maxY = Math.Max(maxY, t.Position.Y + t.Height * 1.3 + 8); }
        return new(e.AsReadOnly(), new(minX, minY, maxX, maxY));
    }
}

public static class DxfExport
{
    public static void Save(Project project, string path) => SafeFiles.Write(path, ToDxf(project), Encoding.ASCII);
    public static void Save(DrawingScene scene, string path) => SafeFiles.Write(path, ToDxf(scene), Encoding.ASCII);
    public static string ToDxf(Project project) => ToDxf(Drawing.Build(project));
    public static string ToDxf(DrawingScene scene)
    {
        var entities=scene.Entities.Where(entity=>!entity.PreviewOnly)
            .OrderBy(entity=>entity is ScenePolyline {Filled:true,Layer:"EPURE_FILL"}?0:1).ToArray();
        var b = new StringBuilder(); int handle = 0x100;
        string Handle() => (handle++).ToString("X", CultureInfo.InvariantCulture);
        void Pair(int code, object value) { b.Append(code.ToString(CultureInfo.InvariantCulture)).Append('\n').Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append('\n'); }
        void Point(int code, ScenePoint p) { Pair(code, p.X.ToString("R", CultureInfo.InvariantCulture)); Pair(code + 10, p.Y.ToString("R", CultureInfo.InvariantCulture)); Pair(code + 20, 0); }
        void Section(string name) { Pair(0, "SECTION"); Pair(2, name); }
        void End() => Pair(0, "ENDSEC");
        void Table(string name, string id, int count) { Pair(0, "TABLE"); Pair(2, name); Pair(5, id); Pair(330, "0"); Pair(100, "AcDbSymbolTable"); Pair(70, count); }
        void Record(string type, string id, string owner, string subclass) { Pair(0, type); Pair(5, id); Pair(330, owner); Pair(100, "AcDbSymbolTableRecord"); Pair(100, subclass); }
        foreach(var note in scene.Notes) Pair(999,Escape(note));
        Section("HEADER"); Pair(9, "$ACADVER"); Pair(1, "AC1015"); Pair(9, "$DWGCODEPAGE"); Pair(3, "ANSI_1252");
        // AutoCAD allocates missing database defaults while importing. Reserve all
        // exported handles first so those defaults cannot collide with our tables.
        Pair(9, "$HANDSEED"); Pair(5, ""); int handseedOffset = b.Length - 1;
        Pair(9, "$TILEMODE"); Pair(70, 1);
        Pair(9, "$INSUNITS"); Pair(70, 4); Pair(9, "$MEASUREMENT"); Pair(70, 1); Pair(9, "$LUNITS"); Pair(70, 2); Pair(9, "$LUPREC"); Pair(70, 3);
        Pair(9, "$EXTMIN"); Point(10, new(scene.Bounds.MinX, scene.Bounds.MinY)); Pair(9, "$EXTMAX"); Point(10, new(scene.Bounds.MaxX, scene.Bounds.MaxY)); End();
        Section("CLASSES"); End(); Section("TABLES");
        Table("VPORT", "40", 1); Record("VPORT", "44", "40", "AcDbViewportTableRecord");
        Pair(2, "*ACTIVE"); Pair(70, 0);
        Pair(10, 0); Pair(20, 0); Pair(11, 1); Pair(21, 1);
        Pair(12, scene.Bounds.MinX + scene.Bounds.Width / 2); Pair(22, scene.Bounds.MinY + scene.Bounds.Height / 2);
        Pair(16, 0); Pair(26, 0); Pair(36, 1); Point(17, new(0, 0));
        Pair(40, 1.15 * Math.Max(1, Math.Max(scene.Bounds.Width, scene.Bounds.Height)));
        Pair(41, 1); Pair(42, 50); Pair(43, 0); Pair(44, 0); Pair(50, 0); Pair(51, 0);
        Pair(71, 0); Pair(72, 1000); Pair(73, 1); Pair(74, 0); Pair(75, 0); Pair(76, 0); Pair(77, 0); Pair(78, 0);
        Pair(0, "ENDTAB");
        Table("VIEW", "41", 0); Pair(0, "ENDTAB");
        Table("UCS", "42", 0); Pair(0, "ENDTAB");
        Table("DIMSTYLE", "43", 0); Pair(100, "AcDbDimStyleTable"); Pair(0, "ENDTAB");
        Table("LTYPE", "1", 3);
        foreach (var name in new[] { "ByBlock", "ByLayer", "CONTINUOUS" })
        { Record("LTYPE", Handle(), "1", "AcDbLinetypeTableRecord"); Pair(2, name); Pair(70, 0); Pair(3, "Solid line"); Pair(72, 65); Pair(73, 0); Pair(40, 0); }
        Pair(0, "ENDTAB");
        var layers = new Dictionary<string, int> { ["0"] = 7 };
        foreach (var entity in entities) layers.TryAdd(entity.Layer, entity.Color);
        Table("LAYER", "2", layers.Count);
        foreach (var layer in layers) { Record("LAYER", Handle(), "2", "AcDbLayerTableRecord"); Pair(2, layer.Key); Pair(70, 0); Pair(62, layer.Value); Pair(6, "CONTINUOUS"); Pair(390, "32"); }
        Pair(0, "ENDTAB"); Table("STYLE", "3", 1); Record("STYLE", "11", "3", "AcDbTextStyleTableRecord");
        Pair(2, "STANDARD"); Pair(70, 0); Pair(40, 0); Pair(41, 1); Pair(50, 0); Pair(71, 0); Pair(42, 2.5); Pair(3, "arial.ttf"); Pair(4, ""); Pair(0, "ENDTAB");
        Table("APPID", "4", 1); Record("APPID", "12", "4", "AcDbRegAppTableRecord"); Pair(2, "ACAD"); Pair(70, 0); Pair(0, "ENDTAB");
        Table("BLOCK_RECORD", "5", 2);
        Record("BLOCK_RECORD", "20", "5", "AcDbBlockTableRecord"); Pair(2, "*Model_Space");
        Record("BLOCK_RECORD", "21", "5", "AcDbBlockTableRecord"); Pair(2, "*Paper_Space"); Pair(0, "ENDTAB"); End();
        Section("BLOCKS");
        foreach (var entry in new[] { ("20", "*Model_Space"), ("21", "*Paper_Space") })
        {
            Pair(0, "BLOCK"); Pair(5, Handle()); Pair(330, entry.Item1); Pair(100, "AcDbEntity"); Pair(8, "0"); Pair(100, "AcDbBlockBegin");
            Pair(2, entry.Item2); Pair(70, 0); Point(10, new(0, 0)); Pair(3, entry.Item2); Pair(1, "");
            Pair(0, "ENDBLK"); Pair(5, Handle()); Pair(330, entry.Item1); Pair(100, "AcDbEntity"); Pair(8, "0"); Pair(100, "AcDbBlockEnd");
        }
        End(); Section("ENTITIES");
        foreach (var entity in entities)
        {
            Pair(0, entity switch { SceneLine => "LINE", ScenePolyline { Filled: true } => "HATCH", ScenePolyline => "LWPOLYLINE", SceneText => "TEXT", _ => throw new InvalidOperationException() });
            Pair(5, Handle()); Pair(330, "20"); Pair(100, "AcDbEntity"); Pair(8, entity.Layer); Pair(62, 256);
            switch (entity)
            {
                case SceneLine l: Pair(100, "AcDbLine"); Point(10, l.Start); Point(11, l.End); break;
                case ScenePolyline { Filled: true } p:
                    Pair(100, "AcDbHatch"); Point(10, new(0, 0)); Pair(210, 0); Pair(220, 0); Pair(230, 1);
                    Pair(2, "SOLID"); Pair(70, 1); Pair(71, 0); Pair(91, 1);
                    Pair(92, 2); Pair(72, 0); Pair(73, 1); Pair(93, p.Points.Count);
                    foreach (var v in p.Points) { Pair(10, v.X.ToString("R", CultureInfo.InvariantCulture)); Pair(20, v.Y.ToString("R", CultureInfo.InvariantCulture)); }
                    Pair(97, 0); Pair(75, 0); Pair(76, 1); Pair(98, 0); break;
                case ScenePolyline p:
                    Pair(100, "AcDbPolyline"); Pair(90, p.Points.Count); Pair(70, p.Closed ? 1 : 0);
                    foreach (var v in p.Points) { Pair(10, v.X.ToString("R", CultureInfo.InvariantCulture)); Pair(20, v.Y.ToString("R", CultureInfo.InvariantCulture)); } break;
                case SceneText t:
                    Pair(100, "AcDbText"); Point(10, t.Position); Pair(40, t.Height); Pair(1, Escape(t.Text)); Pair(50, t.Rotation); Pair(41, 1); Pair(7, "STANDARD"); Pair(72, t.RightAligned?2:0);
                    if(t.RightAligned)Point(11,t.Position);
                    Pair(100, "AcDbText"); Pair(73, 0); break;
            }
        }
        End(); Section("OBJECTS");
        // Every layer needs a resolvable PlotStyleName, including CTB drawings.
        Pair(0, "DICTIONARY"); Pair(5, "30"); Pair(330, "0"); Pair(100, "AcDbDictionary");
        Pair(281, 1); Pair(3, "ACAD_PLOTSTYLENAME"); Pair(350, "31");
        Pair(0, "ACDBDICTIONARYWDFLT"); Pair(5, "31"); Pair(330, "30"); Pair(100, "AcDbDictionary");
        Pair(281, 1); Pair(3, "Normal"); Pair(350, "32"); Pair(100, "AcDbDictionaryWithDefault"); Pair(340, "32");
        Pair(0, "ACDBPLACEHOLDER"); Pair(5, "32"); Pair(330, "31");
        End(); Pair(0, "EOF");
        b.Insert(handseedOffset, handle.ToString("X", CultureInfo.InvariantCulture));
        return b.ToString();
    }
    static string Escape(string text)
    {
        var result = new StringBuilder();
        foreach (char c in text)
            if (c > 126 || c is '\\' or '%') result.Append("\\U+").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            else if (c is '\r' or '\n') result.Append(' ');
            else result.Append(c);
        return result.ToString();
    }
}
