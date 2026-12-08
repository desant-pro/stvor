using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;

namespace GidrNext;

// Native OOXML tables: Word is not required on the computer exporting the file.
public static class RatingWordExport
{
    static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    static readonly int[] Probabilities = [1, 2, 3, 5, 10];

    public static byte[] CreateRatingTable(RatingData data, Project profile)
    {
        var curve = TableData(data);
        RatingEngine.Validate(curve, false);
        if (curve.Points.Count == 0) throw new ValidationException("Добавьте хотя бы одну строку в таблицу Q(H).");
        var rows = curve.Points.Select(p => new[]
        {
            HydroNumbers.Level(p.Level,Russian), HydroNumbers.Flow(p.Discharge,Russian), Number(p.Area,HydroQuantity.Area), Number(p.MeanVelocity,HydroQuantity.Velocity), Number(p.Width,HydroQuantity.Width), p.Source
        }).ToArray();
        return Build("Таблица Q(H)", Details(data, profile),
            ["H, м БС 77 г.", "Q, м³/с", "ω, м²", "Vср, м/с", "B, м", "Источник"], rows,
            [1450, 1450, 1450, 1450, 1350, 6808], true,
            "Уровни и отметки — до 0,01 м; остальные величины округлены по гидрологическим правилам. Расчёт выполнен с полной точностью.",
            SectorTables(curve));
    }

    public static byte[] CreateDesignLevels(RatingData data, Project profile)
    {
        var curve = TableData(data);
        RatingEngine.Validate(curve);
        data.DesignDischarges?.Validate();
        double?[] flows = [data.DesignDischarges?.Q1, data.DesignDischarges?.Q2, data.DesignDischarges?.Q3,
            data.DesignDischarges?.Q5, data.DesignDischarges?.Q10];
        if (flows.All(q => q == null)) throw new ValidationException("Введите хотя бы один расчётный расход.");
        var rows = new List<string[]>();
        for (int i = 0; i < Probabilities.Length; i++)
        {
            double? level = null;
            if (flows[i] is double flow)
            {
                try { level = RatingEngine.InterpolateLevel(curve, flow); }
                catch (ValidationException ex) { throw new ValidationException($"P = {Probabilities[i]}%: {ex.Message}"); }
            }
            rows.Add([Probabilities[i].ToString(Russian), HydroNumbers.Flow(flows[i],Russian), HydroNumbers.Level(level,Russian)]);
        }
        return Build("Уровни воды по расчётным расходам", Details(data, profile),
            ["P, %", "Расход Q, м³/с", "Уровень H, м БС 77 г."], rows,
            [1200, 2800, 5026], false,
            "Уровни определены линейной интерполяцией по текущей таблице Q(H) с полной точностью, без экстраполяции. H округлён до 0,01 м, Q — по гидрологическим правилам. Прочерк — расход не задан.");
    }

    // Export depends on table values, not on graph scale or pending calculation settings.
    static RatingData TableData(RatingData data) => new() { Title = data.Title, Points = data.Points };
    static string Number(double? value, HydroQuantity quantity = HydroQuantity.General) => HydroNumbers.Format(value,quantity,Russian);

    static IEnumerable<XElement> SectorTables(RatingData curve)
    {
        // Use the accepted per-row snapshot, including dry sectors. Current profile parameters
        // may have changed since calculation and must never silently replace these results.
        var sectors=curve.Points.SelectMany(p=>p.SectionResults)
            .Select(s=>(s.Name,s.Kind,s.Left,s.Right)).Distinct().ToArray();
        var snapshots=curve.Points.Select(p=>(Point:p,Sections:p.SectionResults
            .GroupBy(s=>(s.Name,s.Kind,s.Left,s.Right)).ToDictionary(g=>g.Key,g=>g.First()))).ToArray();
        if(sectors.Length==0)
        {
            yield return Paragraph("Сохранённая детализация по секторам отсутствует. Для её получения постройте Q(H) по размеченному морфоствору и повторите экспорт.");
            yield break;
        }
        yield return Paragraph("Результаты по всем секторам", "Title");
        yield return Paragraph("Приведена принятая детализация каждой строки Q(H). Прочерк — в этой строке результат сектора не сохранён; ноль — сохранённый нулевой результат. Параметры n и I указаны для каждого уровня.");
        foreach(var key in sectors)
        {
            yield return Paragraph($"{key.Name} · {key.Kind switch {SectionKind.Channel=>"Русло",SectionKind.LeftFloodplain=>"Левая пойма",SectionKind.RightFloodplain=>"Правая пойма",SectionKind.Floodplain=>"Пойма",SectionKind.Island=>"Остров",_=>key.Kind.ToString()}} · {Number(key.Left)}–{Number(key.Right)} м", "Title");
            var rows=snapshots.Select(snapshot=>
            {
                snapshot.Sections.TryGetValue(key,out var s);
                return new[]{HydroNumbers.Level(snapshot.Point.Level,Russian),HydroNumbers.Flow(s?.Discharge,Russian),Number(s?.Area,HydroQuantity.Area),
                    Number(s?.Velocity,HydroQuantity.Velocity),Number(s?.Width,HydroQuantity.Width),Number(s?.MeanDepth,HydroQuantity.Depth),
                    Number(s?.WettedPerimeter),Number(s?.RoughnessN),Number(s?.Slope,HydroQuantity.Slope)};
            });
            yield return Table(["H, м БС 77 г.","Q, м³/с","ω, м²","V, м/с","B, м","hср, м","P, м","n","I, м/м"], rows,
                [1650,1650,1550,1500,1400,1500,1500,1500,1608]);
        }
    }
    static IEnumerable<string> Details(RatingData data, Project profile)
    {
        if (!string.IsNullOrWhiteSpace(data.Title)) yield return data.Title;
        if (!string.IsNullOrWhiteSpace(profile.Title)) yield return "Створ: " + profile.Title;
        if (!string.IsNullOrWhiteSpace(profile.River)) yield return "Водоток: " + profile.River;
        if (!string.IsNullOrWhiteSpace(profile.Date)) yield return "Дата: " + profile.Date;
    }

    public static void Save(string path, byte[] document)
    {
        // Finish writing before replacing a previously exported file.
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, ".stvor-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temporary, document);
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    static byte[] Build(string title, IEnumerable<string> details, string[] headers, IEnumerable<string[]> rows,
        int[] widths, bool landscape, string? note = null, IEnumerable<XElement>? additional = null)
    {
        var body = new XElement(W + "body", Paragraph(title, "Title"), details.Select(text => Paragraph(text)), Table(headers,rows,widths));
        if (note != null) body.Add(Paragraph(note));
        if (additional != null) body.Add(additional);
        body.Add(new XElement(W + "sectPr",
            new XElement(W + "pgSz", Attr("w", landscape ? 16838 : 11906), Attr("h", landscape ? 11906 : 16838), Attr("orient", landscape ? "landscape" : "portrait")),
            new XElement(W + "pgMar", Attr("top", 1134), Attr("right", 1440), Attr("bottom", 1134), Attr("left", 1440), Attr("header", 567), Attr("footer", 567), Attr("gutter", 0))));
        return Package(body);
    }

    static XElement Table(string[] headers,IEnumerable<string[]> rows,int[] widths)
    {
        int totalWidth=widths.Sum();
        return new XElement(W + "tbl",
            new XElement(W + "tblPr",
                new XElement(W + "tblW", Attr("w", totalWidth), Attr("type", "dxa")),
                new XElement(W + "tblBorders", new[] { "top", "left", "bottom", "right", "insideH", "insideV" }
                    .Select(side => new XElement(W + side, Attr("val", "single"), Attr("sz", 4), Attr("color", "A6A6A6")))),
                new XElement(W + "tblLayout", Attr("type", "fixed")),
                new XElement(W + "tblCellMar", new[] { "top", "left", "bottom", "right" }
                    .Select(side => new XElement(W + side, Attr("w", 100), Attr("type", "dxa"))))),
            new XElement(W + "tblGrid", widths.Select(width => new XElement(W + "gridCol", Attr("w", width)))),
            Row(headers, widths, true), rows.Select(row => Row(row, widths, false)));
    }

    static byte[] Package(XElement body)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            XNamespace types = "http://schemas.openxmlformats.org/package/2006/content-types";
            Write(zip, "[Content_Types].xml", new XElement(types + "Types",
                new XElement(types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                new XElement(types + "Override", new XAttribute("PartName", "/word/document.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")),
                new XElement(types + "Override", new XAttribute("PartName", "/word/styles.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"))));
            Write(zip, "_rels/.rels", new XElement(Rel + "Relationships", Relationship("rId1", "officeDocument", "word/document.xml")));
            Write(zip, "word/_rels/document.xml.rels", new XElement(Rel + "Relationships", Relationship("rId1", "styles", "styles.xml")));
            Write(zip, "word/document.xml", new XElement(W + "document", new XAttribute(XNamespace.Xmlns + "w", W), body));
            Write(zip, "word/styles.xml", Styles());
        }
        return stream.ToArray();
    }

    static XElement Row(string[] cells, int[] widths, bool header) => new(W + "tr",
        new XElement(W + "trPr", new XElement(W + "cantSplit"), header ? new XElement(W + "tblHeader") : null),
        cells.Select((text, index) => new XElement(W + "tc",
            new XElement(W + "tcPr", new XElement(W + "tcW", Attr("w", widths[index]), Attr("type", "dxa")),
                header ? new XElement(W + "shd", Attr("val", "clear"), Attr("fill", "EAEAEA")) : null,
                new XElement(W + "vAlign", Attr("val", "center"))),
            new XElement(W + "p",
                new XElement(W + "pPr", header ? new XElement(W + "keepNext") : null,
                    new XElement(W + "spacing", Attr("after", 0)), new XElement(W + "jc", Attr("val", header || index < cells.Length - 1 ? "center" : "left"))),
                new XElement(W + "r", header ? new XElement(W + "rPr", new XElement(W + "b")) : null,
                    new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), text))))));

    static XElement Paragraph(string text, string? style = null) => new(W + "p",
        new XElement(W + "pPr", style == null ? new XElement(W + "keepNext") : new XElement(W + "pStyle", Attr("val", style))),
        new XElement(W + "r", new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), text)));
    static XAttribute Attr(string name, object value) => new(W + name, value);
    static XElement Relationship(string id, string type, string target) => new(Rel + "Relationship", new XAttribute("Id", id),
        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/" + type), new XAttribute("Target", target));
    static void Write(ZipArchive zip, string name, XElement root)
    {
        using var output = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root).Save(output);
    }
    static XElement Styles() => new(W + "styles", new XAttribute(XNamespace.Xmlns + "w", W),
        new XElement(W + "docDefaults",
            new XElement(W + "rPrDefault", new XElement(W + "rPr",
                new XElement(W + "rFonts", Attr("ascii", "Times New Roman"), Attr("hAnsi", "Times New Roman"), Attr("cs", "Times New Roman")),
                new XElement(W + "color", Attr("val", "000000")), new XElement(W + "sz", Attr("val", 22)), new XElement(W + "lang", Attr("val", "ru-RU")))),
            new XElement(W + "pPrDefault", new XElement(W + "pPr", new XElement(W + "spacing", Attr("after", 120), Attr("line", 240), Attr("lineRule", "auto"))))),
        new XElement(W + "style", Attr("type", "paragraph"), Attr("default", 1), Attr("styleId", "Normal"), new XElement(W + "name", Attr("val", "Normal"))),
        new XElement(W + "style", Attr("type", "paragraph"), Attr("styleId", "Title"), new XElement(W + "name", Attr("val", "Title")),
            new XElement(W + "basedOn", Attr("val", "Normal")), new XElement(W + "next", Attr("val", "Normal")),
            new XElement(W + "pPr", new XElement(W + "keepNext"), new XElement(W + "spacing", Attr("after", 200))),
            new XElement(W + "rPr", new XElement(W + "b"), new XElement(W + "sz", Attr("val", 32)))));
}
