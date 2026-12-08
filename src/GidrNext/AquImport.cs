using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace GidrNext;

public sealed class AquSource
{
    public string FileName { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public byte[] OriginalBytes { get; set; } = [];
    public List<SurveyPoint> SurveyProfile { get; set; } = [];
    public string Report { get; set; } = "";
}

/// <summary>Read-only import of the observed book v1.9 container. No byte scanning or fixture offsets.</summary>
public static class AquImport
{
    // Original bytes expand to base64 in the 16 MB project; reserve the remaining space for editable data.
    public const int MaxBytes = WorkspaceFiles.MaxBytes / 4;
    private sealed record Block(int Tag, int Offset, int Count, List<byte[]> Records);
    private static InvalidDataException Bad(string reason) => new("AQU: " + reason);
    private static int Int(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadInt32LittleEndian(b);
    private static double Double(ReadOnlySpan<byte> b) => BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(b));
    private static float Single(ReadOnlySpan<byte> b) => BitConverter.Int32BitsToSingle(Int(b));

    public static WorkspaceFile Load(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxBytes) throw Bad("файл превышает допустимый размер 4 МБ.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return Parse(bytes, Path.GetFileName(path));
    }

    public static WorkspaceFile Parse(byte[] bytes, string name)
    {
        if (bytes.Length > MaxBytes || bytes.Length < 14
            || !bytes.AsSpan(0,12).SequenceEqual("book v1.9\0\0\0"u8))
            throw Bad("поддерживается заголовок book v1.9.");
        int headerLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(12));
        if (headerLength != 1171) throw Bad("неподдерживаемая структура заголовка.");
        int cursor = 14 + headerLength;
        var blocks = new Dictionary<int, Block>();
        bool terminated = false;
        while (cursor <= bytes.Length - 5)
        {
            int tag = bytes[cursor], end = Int(bytes.AsSpan(cursor+1));
            if (tag == 255)
            {
                if (end != cursor+1 || cursor+5 != bytes.Length) throw Bad("повреждён конец файла.");
                terminated = true; break;
            }
            if (tag is < 1 or > 21 || blocks.ContainsKey(tag) || end < cursor+18 || end > bytes.Length)
                throw Bad("некорректная граница или повтор блока.");
            int p = cursor+5, width = bytes[p], count = Int(bytes.AsSpan(p+1)), length = Int(bytes.AsSpan(p+5));
            if (width is not (1 or 2 or 4) || count is < 0 or > 10_000 || length != end-(p+13))
                throw Bad("некорректный заголовок записей.");
            p += 13;
            var records = new List<byte[]>();
            // Text and other unsupported blocks use different record layouts. Their enclosing
            // byte length is validated here; only the three understood numeric blocks are decoded.
            if (tag is not (2 or 10 or 12))
            {
                blocks.Add(tag,new(tag,cursor,count,records)); cursor=end; continue;
            }
            for (int i=0; i<count; i++)
            {
                if (end-p < 2*width) throw Bad("обрезанная запись.");
                int size = Size(bytes.AsSpan(p), width);
                if (size < 2*width || size > end-p || Size(bytes.AsSpan(p+size-width),width) != size)
                    throw Bad("нарушено обрамление записи.");
                records.Add(bytes.AsSpan(p+width,size-2*width).ToArray());
                p += size;
            }
            if (p != end) throw Bad("число записей не соответствует размеру блока.");
            blocks.Add(tag,new(tag,cursor,count,records)); cursor=end;
        }
        if (!terminated) throw Bad("отсутствует конец файла.");
        var survey = Profile(blocks.GetValueOrDefault(2), false);
        var calculation = blocks.TryGetValue(10,out var profileBlock) && profileBlock.Count > 0
            ? Profile(profileBlock, true) : survey;
        var profile = new Project { Title="Морфоствор из AQU", River="", Date="", Kind="Profile",
            Points=calculation, AutomaticScale=true, Datum=Math.Floor(calculation.Min(p=>p.Elevation))-1 };
        var document = new WorkspaceFile { Format=WorkspaceFiles.Format, Charts=new() { [0]=profile },
            Aqu=new() { FileName=name, Sha256=Convert.ToHexStringLower(SHA256.HashData(bytes)),
                OriginalBytes=bytes.ToArray(), SurveyProfile=survey } };
        int skipped=0;
        if (blocks.TryGetValue(12,out var graph) && graph.Count > 0)
        {
            // Each framed record is one sector's graph. Multi-sector aggregation is not inferred.
            if (graph.Count == 1)
            {
                var data=graph.Records[0];
                if(data.Length%26!=0)throw Bad("неподдерживаемая запись графика.");
                double previous=double.NegativeInfinity;
                bool gap=false, interrupted=false;
                for(int i=0;i<data.Length;i+=26)
                {
                    var row=data.AsSpan(i,26); double h=Double(row), q=Double(row[8..]);
                    double area=Single(row[16..]), velocity=Single(row[20..]);
                    if(!double.IsFinite(h)||!double.IsFinite(q)||!double.IsFinite(area)||!double.IsFinite(velocity)
                        ||h<=previous||q<0||area<0||velocity<0||row[24]>1||row[25]>1)
                        throw Bad("некорректная строка графика.");
                    previous=h;
                    // Zero placeholders are not established dry-flow measurements. Keep them only in source bytes.
                    if(q<=0 || row[24]==0) { skipped++; if(document.Ratings.Points.Count>0)gap=true; continue; }
                    if(gap)interrupted=true;
                    document.Ratings.Points.Add(new(){Level=h,Discharge=q,Area=area>0?area:null,
                        Source=$"AQU · {name} · блок 12, строка {i/26+1}"});
                }
                if(interrupted) document.Ratings.Points.Clear(); // The rating model cannot represent internal missing runs.
            }
        }
        if(document.Ratings.Points.Count>=2)
        {
            foreach(int index in new[]{2,3,4})
            {
                var valid=document.Ratings.Points.Where(p=>index==2||p.Area>0).ToList();
                if(valid.Count<2)continue;
                var chart=new Project {Kind="Curve",Date="",AutomaticScale=true,
                    Title=index==2?"Расход из AQU":index==3?"Площадь из AQU":"Средняя скорость Q/ω из AQU",
                    XAxisTitle=index==2?"Расход Q, м³/с":index==3?"Площадь ω, м²":"Скорость V, м/с",
                    YAxisTitle=HeightReference.LevelAxis,
                    Points=valid.Select((p,i)=>new SurveyPoint{Label=(i+1).ToString(),Elevation=p.Level,
                        Distance=index==2?p.Discharge:index==3?p.Area!.Value:p.MeanVelocity!.Value}).ToList()};
                document.Charts.Add(index,chart);
            }
        }
        document.Aqu.Report=$"Импортирован расчётный профиль: {calculation.Count} точек; исходный морфоствор: {survey.Count}. "
            +$"Перенесено строк Q(H): {document.Ratings.Points.Count}; пропущено нулевых или скрытых строк: {skipped}. "
            +"Параметры перерасчёта, секторные границы, полевые материалы и оформление Gidr83 не перенесены в редактор. "
            +"Графики нескольких секторов не объединяются. Исходный AQU целиком сохранён в проекте. "
            +"Таблица Q(H) с внутренними пропусками не переносится. Скорость в редакторе вычисляется как Q/ω. "
            +"Отметки перенесены без пересчёта; подпись БС 77 г. задана настройкой программы, система высот AQU не подтверждена.";
        WorkspaceFiles.Validate(document);
        return document;
    }

    private static int Size(ReadOnlySpan<byte> b,int width) => width switch
    { 1=>b[0], 2=>BinaryPrimitives.ReadUInt16LittleEndian(b), 4=>Int(b), _=>throw Bad("неизвестный размер длины") };

    private static List<SurveyPoint> Profile(Block? block, bool calculation)
    {
        if(block==null || block.Count<2)throw Bad("нет полного морфоствора.");
        var points=new List<SurveyPoint>();
        for(int i=0;i<block.Count;i++)
        {
            var r=block.Records[i];
            if((!calculation&&r.Length!=41)||(calculation&&(i==0?r.Length<32:r.Length!=32)))
                throw Bad("неподдерживаемая запись морфоствора.");
            points.Add(new(){Label=(i+1).ToString(System.Globalization.CultureInfo.InvariantCulture),Distance=Double(r),Elevation=Double(r.AsSpan(8))});
        }
        // Preserve the stored order; never repair invalid stationing by silently sorting it.
        ProjectValidator.Validate(new(){Points=points});
        return points;
    }
}
