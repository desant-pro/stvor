using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using GidrNext;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

internal static class Program
{
    static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    static int checks;
    static void Check(bool value,string message){checks++;if(!value)throw new Exception(message);}
    static XDocument Document(byte[] data)
    {
        using(var package=WordprocessingDocument.Open(new MemoryStream(data),false))
        {
            var errors=new OpenXmlValidator().Validate(package).ToArray();
            Check(errors.Length==0,"Word OOXML schema: "+string.Join("; ",errors.Select(e=>e.Description)));
        }
        using var zip=new ZipArchive(new MemoryStream(data));
        foreach(var entry in zip.Entries){using var part=entry.Open();XDocument.Load(part);}
        Check(zip.GetEntry("[Content_Types].xml")!=null&&zip.GetEntry("_rels/.rels")!=null&&zip.GetEntry("word/styles.xml")!=null,"Required OOXML parts");
        using var document=zip.GetEntry("word/document.xml")!.Open();return XDocument.Load(document);
    }
    static string[][] Cells(XDocument document)=>document.Descendants(W+"tr").Select(row=>row.Elements(W+"tc").Select(cell=>string.Concat(cell.Descendants(W+"t").Select(t=>t.Value))).ToArray()).ToArray();
    static void Reject(Action action,string expected)
    {
        try{action();throw new Exception("Expected rejection: "+expected);}
        catch(ValidationException ex){Check(ex.Message.Contains(expected),ex.Message);}
    }
    static T Field<T>(object target,string name)=>(T)target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(target)!;
    static byte[] Create(RatingWindow window,bool design)=>(byte[])typeof(RatingWindow).GetMethod("CreateWordDocument",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,[design])!;
    static IEnumerable<DependencyObject> Descendants(DependencyObject element)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++){var child=VisualTreeHelper.GetChild(element,i);yield return child;foreach(var next in Descendants(child))yield return next;}
    }
    [STAThread] static void Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("en-US");
        string output=Path.GetFullPath("output/word-export/checks");Directory.CreateDirectory(output);
        var profile=new Project{Title="Створ <ПК & 56>",River="Река «Тест»",Date="2026-10-26",Points=[new(){Distance=0,Elevation=38},new(){Distance=10,Elevation=35},new(){Distance=20,Elevation=38}]};
        var data=new RatingData{Title="Кривые <Q & H>",Points=[
            new(){Level=35.73,Discharge=0,Area=0,Width=0,Source="Павловского <n & J>"},
            new(){Level=35.83,Discharge=.001,Area=null,Width=null},
            new(){Level=36.5,Discharge=.5,Area=2,Width=5},
            new(){Level=36.6,Discharge=1.2,Area=3,Width=6}],
            DesignDischarges=new(){Q1=1.02,Q2=.94,Q3=.86,Q5=.79,Q10=.69}};
        string before=JsonSerializer.Serialize(data);
        var ru=CultureInfo.GetCultureInfo("ru-RU");
        foreach(var sample in new[]{(36.565,"36,57"),(-1.005,"-1,01"),(0d,"0,00"),(36.5,"36,50")})
            Check(HydroNumbers.Level(sample.Item1,ru)==sample.Item2,"Centimetre level rounding: "+sample.Item1);
        foreach(var sample in new[]{(.0034,"0,003"),(.0374,"0,037"),(.174,"0,17"),(.999,"1,0"),(1.005,"1,01"),(10.85,"10,9"),(12645d,"12600")})
            Check(HydroNumbers.Flow(sample.Item1,ru)==sample.Item2,"Hydrological discharge rounding: "+sample.Item1);
        Check(HydroNumbers.Format(.0144,HydroQuantity.Area,ru)=="0,014","Small-river area precision");
        Check(HydroNumbers.Format(.072,HydroQuantity.Velocity,ru)=="0,07","Velocity resolution");
        Check(HydroNumbers.Format(.286,HydroQuantity.Width,ru)=="0,3","Width resolution");
        Check(HydroNumbers.Format(.00012345,HydroQuantity.Slope,ru)=="0,00012","Slope expressed in m/m");
        Check(HydroNumbers.Format(4.987,HydroQuantity.Depth,ru)=="4,99"&&HydroNumbers.Format(5.04,HydroQuantity.Depth,ru)=="5,0","Depth threshold");
        Check(HydroNumbers.Level(null,ru)=="—"&&HydroNumbers.Flow(0,ru)=="0","Missing and zero remain distinct");
        Check(HydroNumbers.Flow(1e-30,ru)=="0,000"&&HydroNumbers.Format(double.MaxValue,culture:ru).Length>0,"Finite extremes format safely");
        var full=RatingWordExport.CreateRatingTable(data,profile);var doc=Document(full);var cells=Cells(doc);
        Check(cells.Length==5&&cells.All(row=>row.Length==6),"All Q(H) rows and six columns");
        Check(cells[0].SequenceEqual(new[]{"H, м БС 77 г.","Q, м³/с","ω, м²","Vср, м/с","B, м","Источник"}),"Headers and units");
        Check(cells[1][0]=="35,73"&&cells[2][1]=="0,001","Russian numeric output under English system culture");
        Check(cells[1][2]=="0"&&cells[1][3]=="—"&&cells[2][2]=="—"&&cells[2][4]=="—","Unknowns remain distinct from zero");
        Check(cells[3][3]=="0,25","V derived from Q/area");
        Check(cells[1][5]=="Павловского <n & J>"&&doc.Descendants(W+"t").Any(t=>t.Value=="Створ: Створ <ПК & 56>"),"Escaped XML and Cyrillic survive");
        Check(doc.Descendants(W+"pStyle").Any(p=>(string?)p.Attribute(W+"val")=="Title"),"Document title uses Title style");
        Check(doc.Descendants(W+"tblHeader").Count()==1,"Header repeats across pages");
        Check((string?)doc.Descendants(W+"pgSz").Single().Attribute(W+"orient")=="landscape","Q(H) landscape");
        var design=RatingWordExport.CreateDesignLevels(data,profile);doc=Document(design);cells=Cells(doc);
        Check(cells.Length==6&&cells.All(row=>row.Length==3),"All five probabilities and three columns");
        Check(cells.Skip(1).Select(row=>row[0]).SequenceEqual(new[]{"1","2","3","5","10"}),"Probabilities retain their order");
        Check(cells[1][1]=="1,02"&&cells[1][2]=="36,57","H interpolated from unrounded Q(H), displayed to centimetres");
        Check((string?)doc.Descendants(W+"pgSz").Single().Attribute(W+"orient")=="portrait","Design levels portrait");
        Check(JsonSerializer.Serialize(data)==before,"Neither export changes source data");
        RatingWordExport.Save(Path.Combine(output,"rating-table.docx"),full);
        RatingWordExport.Save(Path.Combine(output,"design-levels.docx"),design);
        string overwrite=Path.Combine(output,"overwrite.docx");File.WriteAllText(overwrite,"previous");RatingWordExport.Save(overwrite,full);
        Check(File.ReadAllBytes(overwrite).SequenceEqual(full)&&!Directory.GetFiles(output,".stvor-*.tmp").Any(),"Atomic replacement leaves no temporary files");
        data.DesignDischarges=new(){Q3=.86};cells=Cells(Document(RatingWordExport.CreateDesignLevels(data,profile)));
        Check(cells[1][1]=="—"&&cells[1][2]=="—"&&cells[3][1]=="0,86","Partial input retains five rows and missing values");
        data.DesignDischarges=new(){Q1=2};Reject(()=>RatingWordExport.CreateDesignLevels(data,profile),"P = 1%");
        data.DesignDischarges=new(){Q1=-1};Reject(()=>RatingWordExport.CreateDesignLevels(data,profile),"Расчётные расходы");
        Check(Cells(Document(RatingWordExport.CreateRatingTable(data,profile))).Length==5,"Q(H) export independent of design inputs");
        data.DesignDischarges=null;Reject(()=>RatingWordExport.CreateDesignLevels(data,profile),"хотя бы один");
        data.DesignDischarges=new(){Q1=.7};data.LevelScale=double.NaN;
        Check(Cells(Document(RatingWordExport.CreateDesignLevels(data,profile))).Length==6,"Export independent of drawing settings");
        data.LevelScale=100;
        var invalid=new RatingData();Reject(()=>RatingWordExport.CreateRatingTable(invalid,profile),"хотя бы одну");
        invalid.Points=[new(){Level=1,Discharge=0}];Check(Cells(Document(RatingWordExport.CreateRatingTable(invalid,profile))).Length==2,"Single-row table can be exported");
        invalid.Points.Add(new(){Level=2,Discharge=1});invalid.Points.Add(new(){Level=3,Discharge=0});invalid.DesignDischarges=new(){Q1=.5};
        Reject(()=>RatingWordExport.CreateDesignLevels(invalid,profile),"несколько уровней");
        invalid.Points[1].Level=1;Reject(()=>RatingWordExport.CreateRatingTable(invalid,profile),"строго возрастать");
        var many=new RatingData{Points=Enumerable.Range(0,1000).Select(i=>new RatingPoint{Level=35+i*.01,Discharge=i*.01,Source=new string('Ж',200)}).ToList()};
        var large=RatingWordExport.CreateRatingTable(many,profile);Check(Cells(Document(large)).Length==1001,"1000 rows and long sources remain complete");
        RatingWordExport.Save(Path.Combine(output,"rating-table-1000.docx"),large);

        var sectors=JsonSerializer.Deserialize<RatingData>(before)!;
        foreach(var point in sectors.Points.Skip(1))point.SectionResults=[
            new(){Name="Пойма <лево>",Kind=SectionKind.LeftFloodplain,Left=0,Right=5,RoughnessN=.07,Slope=.00012345,Area=0,Width=0,Velocity=0,Discharge=0},
            new(){Name="Русло",Kind=SectionKind.Channel,Left=5,Right=15,RoughnessN=.04,Slope=.001,Area=2,Width=5,Velocity=.12345,Discharge=.2469,MeanDepth=.4,WettedPerimeter=5.1234},
            new(){Name="Пойма <лево>",Kind=SectionKind.RightFloodplain,Left=15,Right=20,RoughnessN=.08,Slope=.002,Area=1,Width=2,Velocity=.2,Discharge=.2}];
        string sectorBefore=JsonSerializer.Serialize(sectors);
        var sectorBytes=RatingWordExport.CreateRatingTable(sectors,profile);var sectorDoc=Document(sectorBytes);
        var tables=sectorDoc.Descendants(W+"tbl").ToArray();
        Check(tables.Length==4,"Total plus every channel and floodplain, including identical names");
        foreach(var t in tables.Skip(1))
        {
            var rows=t.Elements(W+"tr").ToArray();
            Check(rows.Length==sectors.Points.Count+1&&rows.All(r=>r.Elements(W+"tc").Count()==9),"Every sector has every H and nine quantities");
            Check(rows[1].Elements(W+"tc").Skip(1).All(c=>c.Value=="—"),"Missing saved sector snapshot is not fabricated");
        }
        Check(tables[1].Elements(W+"tr").ElementAt(2).Elements(W+"tc").ElementAt(1).Value=="0","Dry floodplain zero survives");
        Check(tables[2].Elements(W+"tr").ElementAt(2).Elements(W+"tc").ElementAt(1).Value=="0,25","Sector discharge uses hydrological rounding");
        Check(sectorDoc.Descendants(W+"tblHeader").Count()==4,"Every sector table repeats its header");
        Check(JsonSerializer.Serialize(sectors)==sectorBefore,"Sector export does not recalculate or mutate accepted results");
        RatingWordExport.Save(Path.Combine(output,"rating-all-sectors.docx"),sectorBytes);
        if(args.Length>0)
        {
            var supplied=WorkspaceFiles.Load(args[0]);var suppliedProfile=supplied.Charts[0];
            string snapshot=JsonSerializer.Serialize(supplied);
            var suppliedExport=RatingWordExport.CreateRatingTable(supplied.Ratings,suppliedProfile);
            var suppliedDoc=Document(suppliedExport);
            Check(suppliedDoc.Descendants(W+"tbl").Count()==4,"Supplied project exports total plus three saved sectors");
            Check(suppliedDoc.Descendants(W+"tbl").All(t=>t.Elements(W+"tr").Count()==14),"All thirteen levels exported for every supplied sector");
            Check(JsonSerializer.Serialize(supplied)==snapshot,"Supplied project remains unchanged");
            RatingWordExport.Save(Path.Combine(output,"Графики-все-секторы.docx"),suppliedExport);
            RatingWordExport.Save(Path.Combine(output,"Графики-расчётные-уровни.docx"),RatingWordExport.CreateDesignLevels(supplied.Ratings,suppliedProfile));
        }

        var app=new App();app.InitializeComponent();
        var window=new RatingWindow(data,profile);window.Show();window.UpdateLayout();
        window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var grid=Field<DataGrid>(window,"table");grid.SelectedItem=grid.Items[1];grid.CurrentCell=new DataGridCellInfo(grid.Items[1],grid.Columns[1]);
        Check(grid.BeginEdit(),"Begin live table edit");window.UpdateLayout();
        var editor=Descendants(grid.Columns[1].GetCellContent(grid.Items[1])).OfType<TextBox>().FirstOrDefault()
            ?? grid.Columns[1].GetCellContent(grid.Items[1]) as TextBox;
        Check(editor!=null,"Live editor found");editor!.Text="0.002";
        cells=Cells(Document(Create(window,false)));Check(cells[2][1]=="0,002","Active table edit committed before export");
        Field<TextBox[]>(window,"designInputs")[0].Text="0.9";
        cells=Cells(Document(Create(window,true)));Check(cells[1][1]=="0,90","Unsaved design input used and rounded");
        var sourceLevel=Field<TextBox>(window,"sectionLevel");sourceLevel.Text="36.56587160334922";
        Check(NumericPresentation.GetDisplay(sourceLevel)=="36.57"&&sourceLevel.Text=="36.56587160334922","Rounded input display preserves original editor text");
        sourceLevel.ApplyTemplate();
        var rounded=(TextBlock)sourceLevel.Template.FindName("RoundedNumber",sourceLevel);
        Check(rounded.Text=="36.57"&&rounded.Visibility==Visibility.Visible,"Unfocused level uses rounded presentation");
        sourceLevel.Text="invalid";Check(!NumericPresentation.GetHasValue(sourceLevel),"Invalid text stays visible for correction");
        var flowInput=Field<TextBox[]>(window,"designInputs")[0];flowInput.Text="0.912345";flowInput.BringIntoView();flowInput.Focus();window.UpdateLayout();
        var roundedFlow=(TextBlock)flowInput.Template.FindName("RoundedNumber",flowInput);
        Check(flowInput.IsKeyboardFocusWithin&&roundedFlow.Visibility==Visibility.Collapsed&&flowInput.Text=="0.912345","Focused input exposes original precision for editing");
        Field<TextBox[]>(window,"designInputs")[1].Focus();window.UpdateLayout();
        Check(roundedFlow.Visibility==Visibility.Visible&&roundedFlow.Text=="0.91"&&flowInput.Text=="0.912345","Leaving input restores rounded display without changing data");
        Check(data.Points[1].Discharge==.001&&data.DesignDischarges.Q1==.7,"Export leaves accepted project data unchanged");
        foreach(bool dark in new[]{true,false})
        {
            UiTheme.SetDark(dark);window.Width=1050;window.Height=760;window.UpdateLayout();window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            foreach(string id in new[]{"ExportRatingWord","ExportDesignWord"})
            {
                var button=Descendants(window).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)==id);
                var point=button.TransformToAncestor(window).Transform(new Point(0,0));
                Check(button.IsVisible&&point.X>=0&&point.X+button.ActualWidth<=window.ActualWidth,"Word button fits at minimum width: "+id);
            }
            var designButton=Descendants(window).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="ExportDesignWord");
            designButton.BringIntoView();window.UpdateLayout();window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            var position=designButton.TransformToAncestor(window).Transform(new Point(0,0));
            Check(position.Y>=0&&position.Y+designButton.ActualHeight<window.ActualHeight-20,"Design export scrolls into the viewport");
            var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var outputStream=File.Create(Path.Combine(output,dark?"ui-dark.png":"ui-light.png"));encoder.Save(outputStream);
        }
        window.Hide();app.Shutdown();
        Console.WriteLine($"PASS: {checks} Word export checks. Evidence: {output}");
    }
}
