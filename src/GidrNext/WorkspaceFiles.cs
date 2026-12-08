using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GidrNext;

/// <summary>Versioned whole-project persistence, shared by desktop loading and validation.</summary>
public static class WorkspaceFiles
{
    public const string Format = "GidroProject";
    public const int MaxBytes = 16_000_000;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions ReadOptions = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private static readonly HashSet<string> Reserved = ["Format","Version","Aqu","ActiveChart","Charts","FieldObservations","FieldMethod","Ratings"];

    public static WorkspaceFile Load(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxBytes) throw new InvalidDataException("Проект больше 16 МБ.");
        try
        {
            using var root = JsonDocument.Parse(stream);
            var element = root.RootElement;
            if (element.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Проект должен быть JSON-объектом.");
            RejectDuplicates(element);
            if (!element.TryGetProperty("Version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out _)
                || !element.TryGetProperty("Charts", out var charts) || charts.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Отсутствуют версия или таблицы проекта.");
            // Numeric aliases (e.g. 0 and 00) must not collapse to a single chart when deserializing.
            var chartKeys = new HashSet<int>();
            foreach (var property in charts.EnumerateObject())
                if (!int.TryParse(property.Name, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int key) || !chartKeys.Add(key))
                    throw new InvalidDataException("Некорректный или повторный номер таблицы.");
            var document = element.Deserialize<WorkspaceFile>(ReadOptions) ?? throw new InvalidDataException("Пустой проект.");
            string logicalPath = path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path;
            if (Path.GetExtension(logicalPath).Equals(".gidro", StringComparison.OrdinalIgnoreCase) && document.Format != Format)
                throw new InvalidDataException("Файл не является проектом .gidro.");
            Validate(document);
            foreach (var key in document.Charts.Keys.ToArray())
            {
                var chart=HydraulicCharts.Orient(document.Charts[key]);
                chart.XAxisTitle=HeightReference.AxisLabel(chart.XAxisTitle);
                chart.YAxisTitle=HeightReference.AxisLabel(chart.YAxisTitle);
                document.Charts[key]=chart;
            }
            if(document.Charts.TryGetValue(0,out var morphology))ProfileSectors.MigrateLegacy(morphology,document.Ratings);
            return document;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Некорректный JSON или неподдерживаемые поля проекта. Файл не изменён.", exception);
        }
    }

    private static void RejectDuplicates(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException($"Повторное поле JSON: {property.Name}. Файл не изменён.");
                RejectDuplicates(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) RejectDuplicates(item);
    }

    /// <summary>Read an explicitly selected previous copy; never rewrite or replace the original.</summary>
    public static WorkspaceFile LoadBackup(string originalPath) => Load(originalPath + ".bak");

    public static void Validate(WorkspaceFile document)
    {
        if (document == null || document.Format is not (null or Format) || document.Version is not (1 or 2 or 3 or 4 or 5 or 6 or 7)
            || document.Version >= 2 && document.Format != Format
            || document.Charts == null || document.Charts.Count is < 1 or > 8
            || !document.Charts.ContainsKey(document.ActiveChart)
            || document.Charts.Keys.Any(k => k is < 0 or > 7)
            || document.AdditionalData?.Keys.Any(Reserved.Contains) == true)
            throw new InvalidDataException("Неизвестная версия или структура проекта.");
        foreach (var chart in document.Charts.Values) ProjectValidator.Validate(chart,allowDraft:true);
        if (document.Aqu is { } source)
        {
            if (source.OriginalBytes == null || source.OriginalBytes.Length > AquImport.MaxBytes
                || source.Sha256 != Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(source.OriginalBytes)))
                throw new InvalidDataException("Нарушена целостность сохранённого источника AQU.");
            ProjectValidator.Validate(new() { Points = source.SurveyProfile });
        }
        RatingEngine.Validate(document.Ratings, false);
        if(document.Ratings.Sections.Count>0)
        {
            if(!document.Charts.TryGetValue(0,out var sectionProfile))throw new ValidationException("Участкам нужен морфоствор.");
            if(SectorMarkup.HasMarkup(sectionProfile))throw new ValidationException("Две разметки одного морфоствора недопустимы.");
            SectionCalculation.Validate(sectionProfile,document.Ratings.Sections);
        }
        if (document.FieldObservations == null || !Enum.IsDefined(document.FieldMethod))
            throw new ValidationException("Некорректные полевые материалы.");
        if (document.FieldObservations.Count > 0)
        {
            if (!document.Charts.TryGetValue(0, out var profile))
                throw new ValidationException("Полевым скоростям нужен поперечный профиль.");
            FieldEngine.Compute(new() { Profile = profile, Observations = document.FieldObservations, Method = document.FieldMethod });
        }
    }

    public static string Serialize(WorkspaceFile document)
    {
        Validate(document);
        bool needsSectors = document.Ratings.Sections.Count > 0 || document.Ratings.Points.Any(p => p.SectionResults.Count > 0);
        bool needsMarkup=document.Charts.Values.Any(p=>SectorMarkup.HasMarkup(p)||p.DefaultSlope!=null)||document.Ratings.Points.Any(p=>p.SectionResults.Any(s=>s.Slope!=null));
        bool needsBoundaryMarks=document.Charts.Values.Any(p=>p.Points.Any(point=>point.BoundaryMark!=null));
        int wireVersion = document.Ratings.DesignDischarges!=null||document.Version==5?5:needsBoundaryMarks||document.Version==4?4:needsMarkup||document.Version==3?3:document.Version == 2 || needsSectors ? 2 : 1;
        if(document.Version==6||document.Charts.Values.Any(p=>p.ProfileSheet!=null))wireVersion=6;
        if(document.Version==7||document.Charts.Values.Any(p=>!p.WaterLevel.HasValue))wireVersion=7;
        // Project.Version inside Charts stays 1. The envelope advertises required
        // interval/point metadata to older readers. Serialization never mutates editor state.
        var element = JsonSerializer.SerializeToElement(document, Options);
        RejectDuplicates(element);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new() { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("Format", Format);
            writer.WriteNumber("Version", wireVersion);
            foreach (var property in element.EnumerateObject())
                if (property.Name is not ("Format" or "Version")) property.WriteTo(writer);
            writer.WriteEndObject();
        }
        if (buffer.Length > MaxBytes) throw new InvalidDataException("Проект больше 16 МБ.");
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
    }

    /// <summary>Validate first, flush a sibling temporary file, then atomically replace with a previous-copy backup.</summary>
    public static string Save(string path, WorkspaceFile document)
    {
        string json = Serialize(document);
        if (!Path.GetExtension(path).Equals(".gidro", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Новые проекты сохраняются с расширением .gidro.");
        // A damaged original must not rotate over a usable backup. Recovery uses Save As.
        if (File.Exists(path))
        {
            try { Load(path); }
            catch (Exception exception) when (exception is InvalidDataException or ValidationException)
            {
                throw new InvalidDataException("Существующий проект повреждён или имеет неподдерживаемый формат. Сохраните восстановленный проект под другим именем; резервная копия оставлена без изменений.", exception);
            }
        }
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(json));
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        return json;
    }
}
