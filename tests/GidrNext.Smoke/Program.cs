using System.Globalization;
using GidrNext;

int assertions = 0;
void Check(bool condition, string message) { assertions++; if (!condition) throw new Exception(message); }
void Near(double actual, double expected, string message) => Check(Math.Abs(actual - expected) < 1e-8, $"{message}: {actual} != {expected}");
void Invalid(Action action, string message) { try { action(); } catch (ValidationException) { assertions++; return; } throw new Exception(message); }
Project Profile(params (double x, double z)[] points) => new() { WaterLevel = 10, Datum = 8, HorizontalScale = 500, VerticalScale = 100, Points = points.Select(p => new SurveyPoint { Distance = p.x, Elevation = p.z }).ToList() };
var p = Profile((0, 12), (5, 8), (10, 12));
var m = Hydraulics.Calculate(p);
Near(m.Area, 5, "Clipped triangular area"); Near(m.WetWidth, 5, "Clipped width"); Near(m.WettedPerimeter, 2 * Math.Sqrt(2.5 * 2.5 + 2 * 2), "Wetted bed length"); Near(m.MeanDepth, 1, "Mean depth"); Near(m.MaxDepth, 2, "Max depth"); Check(m.Discharge == null, "Unknown velocities must not yield discharge");
foreach (var pt in p.Points) pt.Velocity = 2;
Near(Hydraulics.Calculate(p).Discharge!.Value, 10, "Constant velocity discharge");
var pools = Profile((0, 8), (2, 12), (4, 8));
Near(Hydraulics.Calculate(pools).WetWidth, 2, "Separate wet pools exclude dry gap"); Near(Hydraulics.Calculate(pools).Area, 2, "Separate triangular pools");
var dry = Profile((0, 12), (5, 10)); Near(Hydraulics.Calculate(dry).Area, 0, "Dry section");
var csv = "точка;расстояние;отметка;скорость\r\n\"А;\"\"1\"\"\";0;8,5;\r\nБ;5,5;9,5;1,2\r\n";
var imported = CsvImport.Parse(csv, 10); Check(imported[0].Label == "А;\"1\"", "Quoted delimiter and doubled quotes"); Near(imported[1].Distance, 5.5, "Decimal comma"); Check(imported[0].Velocity == null, "Missing velocity remains unknown");
var depths = CsvImport.Parse("distance\tdepth\n0\t2,5\n3\t1,2\n", 10, true); Near(depths[0].Elevation, 7.5, "Explicit depth conversion");
Invalid(() => CsvImport.Parse("distance;depth\n0;2\n3;1", 10), "Depth must require explicit mode");
Invalid(() => CsvImport.Parse("distance,elevation\n0,8\n0,9", 10), "Duplicate station");
Invalid(() => CsvImport.Parse("distance,elevation\n5,8\n0,9", 10), "No silent sorting");
Invalid(() => CsvImport.Parse("distance,elevation\n0,NaN\n5,9", 10), "No NaN");
Invalid(() => CsvImport.Parse("distance,elevation\n0,8\n\n5,9", 10), "No silent blank rows");
Invalid(() => CsvImport.Parse("distance,elevation\n0,8,9\n5,9", 10), "No extra fields");
Invalid(() => CsvImport.Parse("distance,elevation\n\"0,8\n5,9", 10), "Reject unterminated quotes");
Invalid(() => CsvImport.Parse("distance,distance,elevation\n0,0,8\n5,5,9", 10), "Reject duplicate semantic headers");
var scene = Drawing.Build(p); var bed = scene.Entities.OfType<ScenePolyline>().Single(s => s.Layer == "BED");
Near(bed.Points[1].X, 10, "1:500 horizontal scale converts meters to mm"); Near(bed.Points[1].Y, 0, "Datum origin"); Near(bed.Points[0].Y, 40, "1:100 vertical scale converts meters to mm");
var water = scene.Entities.OfType<SceneLine>().Where(e => e.Layer == "WATER").ToArray(); Check(water.Length == 2, "Water clipped per wet segment"); Near(water[0].Start.X, 5, "Water begins at shore"); Near(water[^1].End.X, 15, "Water ends at shore");
var leader=scene.Entities.OfType<ScenePolyline>().First(e=>e.Layer=="WATER_LEVEL");
Near(leader.Points[0].X,10,"Water callout starts at the middle of the joined water surface");Near(leader.Points[0].Y,20,"Water callout points to the correct absolute stage in drawing coordinates");
var stageLabel=scene.Entities.OfType<SceneText>().Single(e=>e.Layer=="WATER_LEVEL_TEXT");
Check(stageLabel.Text=="УВ 10.00 м БС 77 г."&&stageLabel.Position.Y>leader.Points[^1].Y,"Absolute stage is readable above the leader shelf");
Near(leader.Points[0].X,leader.Points[1].X,"Stage leader rises vertically from water");Near(leader.Points[1].Y,leader.Points[2].Y,"Stage label shelf is horizontal");
Check(leader.Points[2].X<leader.Points[1].X&&stageLabel.Position.X<leader.Points[1].X,"Stage label shelf extends left of the water leader");
Check(stageLabel.RightAligned,"Measured water label is aligned by its right edge");Near(leader.Points[1].X-stageLabel.Position.X,2,"Measured water label ends 2 mm left of its vertical leader");
Near(leader.Points[1].Y-bed.Points.Max(p=>p.Y),8,"Standalone water shelf stays 8 mm above the highest terrain point");
Check(scene.Entities.OfType<ScenePolyline>().Count(e=>e.Layer=="WATER_LEVEL")==2,"Callout contains a leader and an arrowhead");
var multiPoolScene=Drawing.Build(pools);var poolAnchor=multiPoolScene.Entities.OfType<ScenePolyline>().First(e=>e.Layer=="WATER_LEVEL").Points[0];
Near(poolAnchor.X,1,"Separate pools anchor the callout at the midpoint of one continuous water interval");
Check(!Drawing.Build(dry).Entities.OfType<ScenePolyline>().Any(e=>e.Layer=="WATER_LEVEL"),"A dry profile has no arrow pointing to fictitious water");
Check(Drawing.Build(dry).Entities.OfType<SceneText>().Single(e=>e.Layer=="WATER_LEVEL_TEXT").Text.Contains("сухой профиль"),"Dry profile retains the entered stage with an explicit dry label");
var exportProfile=Profile((0,12),(2,10),(5,8),(8,10),(10,12));
string cleanDxf=DxfExport.ToDxf(exportProfile);
SectorMarkup.Mark(exportProfile,1,1,TerrainKind.Channel);SectorMarkup.Mark(exportProfile,3,3,TerrainKind.Channel);SectorMarkup.Mark(exportProfile,4,4,TerrainKind.Floodplain);
exportProfile.Points[1].SectionStart!.RoughnessN=.04;exportProfile.DefaultSlope=.001;
string markedSource=System.Text.Json.JsonSerializer.Serialize(exportProfile);var markedScene=Drawing.Build(exportProfile);
Check(markedScene.Entities.Any(e=>e.Layer=="MORPH_SECTORS")&&markedScene.Entities.Where(e=>e.Layer.StartsWith("MORPH_SECTOR",StringComparison.Ordinal)).All(e=>e.PreviewOnly),"Editor sector boundaries and colored bed remain preview overlays");
Check(DxfExport.ToDxf(exportProfile)==cleanDxf,"Marked project exports exactly the same geometry as its unmarked profile");
Check(DxfExport.ToDxf(markedScene)==cleanDxf,"Exporting a preview scene also excludes all sector overlays and their layer records");
Check(System.Text.Json.JsonSerializer.Serialize(exportProfile)==markedSource,"DXF export retains all sector parameters and boundaries in the project");
var savedCulture = CultureInfo.CurrentCulture; CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
string dxf = DxfExport.ToDxf(p); CultureInfo.CurrentCulture = savedCulture;
if (args.Length > 0) DxfExport.Save(p, args[0]);
Check(dxf.Contains("AC1015") && dxf.Contains("AcDbPolyline") && dxf.Contains("AcDbText") && dxf.Contains("AcDbBlockTableRecord"), "Native DXF structure");
Check(dxf.Contains("\\U+041F") && !dxf.Any(c => c > 127), "DXF Cyrillic encoded as Unicode escapes"); Check(dxf.EndsWith("0\nEOF\n"), "DXF EOF");
var lines = dxf.Split('\n'); Check((lines.Length - 1) % 2 == 0, "DXF code/value parity");
var handles = new HashSet<string>(); var refs = new List<string>();
int seed = 0;
for (int i = 0; i < lines.Length - 1; i += 2)
{
    Check(int.TryParse(lines[i], out int code), "Numeric DXF group codes");
    if (code == 5 && i >= 2 && lines[i - 2] == "9" && lines[i - 1] == "$HANDSEED")
    { seed = int.Parse(lines[i + 1], NumberStyles.HexNumber, CultureInfo.InvariantCulture); continue; }
    if (code == 5) Check(handles.Add(lines[i + 1]), "Unique handles");
    if (code is 330 or 340 or 350 or 390 && lines[i + 1] != "0") refs.Add(lines[i + 1]);
}
Check(refs.All(handles.Contains), "DXF owner references resolve");
Check(seed > handles.Max(h => int.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture)), "AutoCAD defaults allocate above every exported object handle");
Check(dxf.Contains("2\n*ACTIVE\n") && dxf.Contains("9\n$TILEMODE\n70\n1\n"), "Export opens in model space with an active fitted viewport");
var curve = Profile((100, 2), (105, 7)); curve.Kind = "Curve"; curve.XAxisTitle = "Уровень, м"; curve.YAxisTitle = "Расход, м³/с";
var curveScene = Drawing.Build(curve); Check(curveScene.Entities.OfType<ScenePolyline>().Any(e => e.Layer == "CURVE"), "Generic curve"); Check(curveScene.Entities.All(e => e.Layer != "WATER"), "Curve has no invented waterline"); Invalid(() => Hydraulics.Calculate(curve), "No hydraulic interpretation of arbitrary curves");
string temp = Path.Combine(Path.GetTempPath(), "GidrNext-smoke-" + Guid.NewGuid().ToString("N") + ".json");
try { ProjectFiles.Save(p, temp); var reload = ProjectFiles.Load(temp); Near(reload.Points[1].Elevation, p.Points[1].Elevation, "Project round trip"); Check(reload.Points[1].Velocity == 2, "Velocity round trip"); }
finally { if (File.Exists(temp)) File.Delete(temp); }
Console.WriteLine($"PASS: {assertions} assertions (geometry, CSV, serialization, DXF structure). No AutoCAD runtime verification.");
