using System.Text.Json;
using GidrNext;

int assertions = 0;
void Check(bool condition, string message) { assertions++; if (!condition) throw new Exception(message); }
void Near(double actual, double expected, string message) => Check(Math.Abs(actual - expected) < 1e-8, $"{message}: {actual} != {expected}");
void Invalid(Action action, string message) { try { action(); } catch (ValidationException) { assertions++; return; } throw new Exception(message); }
FieldBook Book(VerticalVelocityMethod method = VerticalVelocityMethod.OnePoint06) => new()
{
    Method = method,
    Profile = new() { WaterLevel = 10, Datum = 7, Points = [new() { Distance = 0, Elevation = 8 }, new() { Distance = 10, Elevation = 8 }] }
};
VelocityObservation Direct(double station, double fraction, double? velocity) => new() { Station = station, DepthFraction = fraction, Velocity = velocity };
var book = Book(); book.Observations = [Direct(0, .6, 2), Direct(10, .6, 4)];
string original = JsonSerializer.Serialize(book);
var result = FieldEngine.Compute(book);
Near(result.Stations[0].AverageVelocity!.Value, 2, "0.6 method uses the measured local velocity");
Near(result.Metrics.Discharge!.Value, 60, "Explicit trapezoidal depth × local velocity integration");
Check(JsonSerializer.Serialize(book) == original, "Computation preserves all source observations and profile");
Check(book.Profile.Points.All(p => p.Velocity == null), "Computed velocity does not mutate source points");
var two = Book(VerticalVelocityMethod.TwoPoint02_08);
two.Observations = [Direct(0, .2, 1), Direct(0, .8, 3), Direct(10, .2, 2), Direct(10, .8, 6)];
Near(FieldEngine.Compute(two).Stations[0].AverageVelocity!.Value, 2, "Two-point arithmetic average");
var three = Book(VerticalVelocityMethod.ThreePoint02_06_08);
three.Observations = [Direct(0, .2, 1), Direct(0, .6, 4), Direct(0, .8, 3)];
var threeResult = FieldEngine.Compute(three);
Near(threeResult.Stations[0].AverageVelocity!.Value, 3, "Three-point method weights the 0.6-depth measurement twice");
Check(threeResult.Stations[1].AverageVelocity == null && threeResult.Metrics.Discharge == null, "Unmeasured station and total discharge remain unknown");
three.Observations.RemoveAt(1);
Check(FieldEngine.Compute(three).Stations[0].AverageVelocity == null, "Missing required fraction is not inferred from neighbours");
Check(FieldEngine.Compute(three).Stations[0].MissingFractions.SequenceEqual(new[] { .6 }), "Reports exact missing measurement");
var calibration = Book();
calibration.Observations = [new() { Station = 0, DepthFraction = .6, Turns = 20, Seconds = 10, CalibrationA = .5, CalibrationB = .2, CosineAngleDeg = 60 }];
Near(FieldEngine.Compute(calibration).Observations[0].EffectiveVelocity!.Value, .6, "Explicit rate calibration and cosine correction");
calibration.Observations[0].CalibrationA = 0; calibration.Observations[0].CalibrationB = 0;
Near(FieldEngine.Compute(calibration).Observations[0].EffectiveVelocity!.Value, 0, "Explicit zero coefficients are valid");
calibration.Observations[0].Seconds = double.Epsilon;
Near(FieldEngine.Compute(calibration).Observations[0].EffectiveVelocity!.Value, 0, "Zero coefficient does not produce 0 times overflowing rate");
calibration.Observations[0].Seconds = 10;
calibration.Observations[0].CalibrationA = null;
Check(FieldEngine.Compute(calibration).Observations[0].EffectiveVelocity == null, "No default calibration coefficient");
calibration.Observations[0].Velocity = 2; calibration.Observations[0].CosineAngleDeg = 0;
Near(FieldEngine.Compute(calibration).Observations[0].EffectiveVelocity!.Value, 2, "Direct velocity retained; optional zero angle valid");
calibration.Observations[0].Seconds = 0;
Invalid(() => FieldEngine.Compute(calibration), "Zero seconds rejected rather than silently substituted");
calibration.Observations[0].Seconds = null;
calibration.Observations[0].Station = 5;
Invalid(() => FieldEngine.Compute(calibration), "Unmatched station not silently snapped to nearest profile point");
calibration.Observations[0].Station = 0; calibration.Observations[0].DepthFraction = 1.01;
Invalid(() => FieldEngine.Compute(calibration), "Fraction outside water depth rejected");
book.Observations.Add(Direct(0, .6, 1));
Invalid(() => FieldEngine.Compute(book), "Ambiguous repeat measurement rejected"); book.Observations.RemoveAt(2);
book.Profile.Points[0].Velocity = 99; book.Observations.Clear();
Check(FieldEngine.Compute(book).ComputedProfile.Points[0].Velocity == null, "Does not pass source Profile velocities off as field-derived measurements");
book.Observations = [Direct(0, .2, 1), Direct(0, .6, null), Direct(0, .8, 2), Direct(10, .2, 2), Direct(10, .8, 4)];
var epure = EpureDrawing.Build(book, 20);
Check(epure.Entities.OfType<ScenePolyline>().Any(e => e.Layer == "BED"), "Composed drawing retains profile");
Check(epure.Entities.Any(e => e.Layer == "WATER"), "Composed drawing retains water");
Check(epure.Entities.OfType<ScenePolyline>().Count(e => e.Layer == "EPURE") == 1, "Unknown middle reading breaks polyline instead of bridging it");
Check(epure.Entities.Any(e => e.Layer == "EPURE_POINTS"), "Single known observations are plotted");
string cleanEpureDxf=DxfExport.ToDxf(epure);
SectorMarkup.Mark(book.Profile,0,0,TerrainKind.Channel);SectorMarkup.Mark(book.Profile,1,1,TerrainKind.Floodplain);
var markedEpure=EpureDrawing.Build(book,20);
Check(markedEpure.Entities.OfType<SceneText>().Count(t=>t.Text.StartsWith("Б. Эпюра скоростей на вертикали СВ-"))==2,"Two observed stations have exactly two panels regardless of terrain sectors");
Check(DxfExport.ToDxf(markedEpure)==cleanEpureDxf,"Field export keeps profile, water callout and epures while excluding sector overlays");
Check(markedEpure.Entities.OfType<SceneText>().Any(t=>t.Layer=="WATER_LEVEL_TEXT"&&t.Text.Contains("10.00")),"Section sheet identifies the actual absolute water level");
foreach (var entity in epure.Entities)
{
    void Finite(ScenePoint p) => Check(double.IsFinite(p.X) && double.IsFinite(p.Y), "Finite drawing geometry");
    switch (entity) { case SceneLine l: Finite(l.Start); Finite(l.End); break; case ScenePolyline p: foreach (var pt in p.Points) Finite(pt); break; case SceneText t: Finite(t.Position); Check(t.Height > 0 && double.IsFinite(t.Height), "Finite positive text height"); break; }
}
Check(double.IsFinite(epure.Bounds.Width) && epure.Bounds.Width > 0 && double.IsFinite(epure.Bounds.Height) && epure.Bounds.Height > 0, "Finite positive drawing bounds");
Invalid(() => EpureDrawing.Build(book, 0), "Reject invalid velocity scale");
string roundtrip = JsonSerializer.Serialize(book); var restored = JsonSerializer.Deserialize<FieldBook>(roundtrip)!;
Check(JsonSerializer.Serialize(restored) == roundtrip, "FieldBook preserves source readings and optional values through serialization");
var csv = ObservationCsv.Parse("Дистанция;Доля;Скорость;Обороты;Секунды;A;B;Угол\n0;0,6;;20;10;0,5;0,2;60\n10;0,6;0;;;;;\n");
Near(csv[0].DepthFraction, .6, "Observation CSV decimal comma");
Check(csv[0].Velocity == null && csv[1].Velocity == 0 && csv[1].CalibrationA == null, "CSV preserves explicit zero and missing inputs");
Near(csv[0].CalibrationA!.Value, .5, "CSV retains explicit calibration");
Invalid(() => ObservationCsv.Parse("Station,Fraction,Velocity\n0,0.6,NaN"), "Observation CSV rejects non-finite values");
Invalid(() => ObservationCsv.Parse("Station,Fraction,Velocity,mystery\n0,0.6,1,7"), "Observation CSV rejects unknown columns rather than dropping them");
Invalid(() => ObservationCsv.Parse("Station,Дистанция,Fraction,Velocity\n0,0,0.6,1"), "Observation CSV rejects duplicate semantic columns");
Invalid(() => ObservationCsv.Parse("Station,Fraction\n0,0.6"), "Observation CSV requires explicit Velocity column");
Invalid(() => ObservationCsv.Parse("Station,Fraction,Velocity\n0,0.6,1,2"), "Observation CSV rejects extra values");
Invalid(() => ObservationCsv.Parse("Station,Fraction,Velocity\n0,0.6,1\n\n10,0.6,2"), "Observation CSV rejects blank data rows");
Invalid(() => ObservationCsv.Parse("Station,Fraction,Velocity\n0,\"0.6,1"), "Observation CSV rejects malformed quoted values");
Invalid(() => ObservationCsv.Parse("Station,Fraction,Velocity\n0,,1"), "Observation CSV rejects missing station/depth identity");
int notified = 0; var observedPoint = csv[0]; observedPoint.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(VelocityObservation.Velocity)) notified++; };
observedPoint.Velocity = 2; observedPoint.Velocity = 2; observedPoint.Velocity = null;
Check(notified == 2, "Observation edits notify exactly on changed values");
if(args.Length>0) DxfExport.Save(epure,args[0]);
Console.WriteLine($"PASS: {assertions} field assertions. USGS averaging; explicit linear calibration; approximate discharge; source preservation; epure geometry. No Gidr83 equivalence or AutoCAD runtime claim.");

// Reference-style sheet: station identities, interpolation support and source safety.
FieldBook SheetBook(int count) => new()
{
    Method=VerticalVelocityMethod.ThreePoint02_06_08,
    Profile=new(){Title="Контрольный створ",WaterLevel=10,SmoothCurves=true,Points=Enumerable.Range(0,count+2).Select(i=>new SurveyPoint{Distance=i*5,Elevation=i==0||i==count+1?10:8}).ToList()},
    Observations=Enumerable.Range(1,count).SelectMany(i=>new[]{Direct(i*5,.2,.2+i*.1),Direct(i*5,.6,.5+i*.1),Direct(i*5,.8,.3+i*.1)}).ToList()
};
foreach(int count in new[]{0,1,2,5,7})
{
    var fixture=SheetBook(count);string before=JsonSerializer.Serialize(fixture);
    var drawing=EpureDrawing.Build(fixture);
    Check(drawing.Entities.OfType<SceneText>().Count(t=>t.Text.StartsWith("Б. Эпюра скоростей на вертикали СВ-"))==count,$"Exactly {count} panels for {count} speed verticals");
    Check(drawing.Entities.OfType<ScenePolyline>().Count(t=>t.Layer=="EPURE_POINTS")==count*3,"Every source observation has exactly one plotted marker");
    Check(drawing.Entities.OfType<ScenePolyline>().Count(t=>t.Layer=="MEAN_POINTS")==count,"Each complete vertical has exactly one mean marker");
    Check(JsonSerializer.Serialize(fixture)==before,"Building sheet does not alter source data or smoothing preference");
    Check(drawing.Entities.OfType<SceneText>().Any(t=>t.Text.StartsWith("В. Средние скорости")),"Mean-width graph is always present");
    Check(double.IsFinite(drawing.Bounds.Height)&&drawing.Bounds.Height>0,"Multirow sheet has finite nonempty bounds");
}
var five=SheetBook(5);var full=EpureDrawing.Build(five);
Check(full.Entities.OfType<ScenePolyline>().Any(p=>p.Layer=="ISOTACHS"),"Sufficient variable depth measurements produce isovels");
Check(full.Entities.OfType<SceneText>().Any(p=>p.Layer=="ISOTACH_LABEL"),"Isovels have velocity labels");
Check(full.Entities.OfType<ScenePolyline>().Where(p=>p.Layer=="EPURE").All(p=>p.Points.Count>3),"Enabled PCHIP smooths vertical curves");
Check(full.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="MEAN_VELOCITY").Points.Count>5,"Mean curve is smoothed in width order");
var panelTitles=full.Entities.OfType<SceneText>().Where(t=>t.Text.StartsWith("Б. Эпюра")).ToArray();
Check(panelTitles.Select(t=>t.Position).Distinct().Count()==5,"Every vertical has a separate panel position");
five.Observations.Single(o=>o.Station==15&&o.DepthFraction==.6).Velocity=null;
var gap=EpureDrawing.Build(five);
Check(gap.Entities.OfType<ScenePolyline>().Count(p=>p.Layer=="MEAN_POINTS")==4,"Incomplete vertical does not acquire a fictitious mean");
Check(gap.Entities.OfType<ScenePolyline>().Count(p=>p.Layer=="MEAN_VELOCITY")==2,"Unknown middle mean breaks the width curve");
Check(gap.Entities.OfType<SceneText>().Count(t=>t.Text.StartsWith("Б. Эпюра"))==5,"Incomplete vertical still retains its panel");
var blank=SheetBook(2);foreach(var o in blank.Observations)o.Velocity=null;
var blankScene=EpureDrawing.Build(blank);
Check(blankScene.Entities.OfType<SceneText>().Count(t=>t.Text=="Нет измеренных скоростей")==2,"Blank verticals remain visible with an explanation");
Check(!blankScene.Entities.OfType<ScenePolyline>().Any(p=>p.Layer is "ISOTACHS" or "MEAN_VELOCITY" or "EPURE"),"No curves are invented for blank measurements");
var oneDepth=SheetBook(3);oneDepth.Observations.RemoveAll(o=>o.DepthFraction!=.6);
Check(!EpureDrawing.Build(oneDepth).Entities.Any(p=>p.Layer=="ISOTACHS"),"One-point measurements do not invent a depth field");
var reverse=SheetBook(3);foreach(var o in reverse.Observations)o.Velocity=o.DepthFraction==.2?-.5:o.DepthFraction==.6?0:.5;
var reverseScene=EpureDrawing.Build(reverse);
Check(reverseScene.Entities.OfType<ScenePolyline>().Count(p=>p.Layer=="EPURE_POINTS")==9,"Reverse flow and exact zero remain valid source markers");
Check(reverseScene.Entities.OfType<ScenePolyline>().Where(p=>p.Filled).All(p=>p.Points.Count>=3),"All hatch boundaries have at least three vertices");
var island=SheetBook(3);island.Profile.Points[2].Elevation=11;island.Observations.RemoveAll(o=>o.Station==10);
var islandScene=EpureDrawing.Build(island);
Check(!islandScene.Entities.Any(p=>p.Layer=="ISOTACHS"||p.Layer=="MEAN_VELOCITY"),"Neither isovels nor mean curves cross a dry island");
Check(islandScene.Entities.OfType<ScenePolyline>().Count(p=>p.Layer=="BED")==2,"Separate water bodies retain separate bed traces");
var shuffled=SheetBook(5);shuffled.Observations.Reverse();
Check(DxfExport.ToDxf(EpureDrawing.Build(shuffled))==DxfExport.ToDxf(full),"Vertical numbering and layout follow station order rather than input row order");
var hatched=DxfExport.ToDxf(full);
Check(hatched.Contains("\nHATCH\n")&&hatched.Contains("\nAcDbHatch\n"),"DXF exports filled areas as native solid hatches");
Check(hatched.Contains("\nISOTACHS\n")&&hatched.Contains("\nMEAN_VELOCITY\n"),"DXF contains all three chart types");
var analytic=Book(VerticalVelocityMethod.TwoPoint02_08);
analytic.Observations=[Direct(0,.2,.2),Direct(0,.8,.8),Direct(10,.2,1.2),Direct(10,.8,1.8)];
var analyticScene=EpureDrawing.Build(analytic);
var bed=analyticScene.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="BED");
var surface=analyticScene.Entities.OfType<SceneLine>().First(p=>p.Layer=="WATER");
double ax=(bed.Points[^1].X-bed.Points[0].X)/10,ay=(surface.Start.Y-bed.Points[0].Y)/2;
foreach(var contour in analyticScene.Entities.OfType<ScenePolyline>().Where(p=>p.Layer=="ISOTACHS"))
{
 double Expected(ScenePoint p)=>(surface.Start.Y-p.Y)/ay/2+.1*(p.X-bed.Points[0].X)/ax;
 double level=Expected(contour.Points[0]);
 Check(new[]{.5,1,1.5}.Any(v=>Math.Abs(v-level)<1e-8),"Contour matches an independently computed level of the analytic velocity field");
 foreach(var p in contour.Points)
 {
  Near(Expected(p),level,"Both ends of every triangle contour have the same analytic velocity");
  double d=(surface.Start.Y-p.Y)/ay;
  Check(d>=.4-1e-8&&d<=1.6+1e-8,"Isovels stay within measured depth support without reaching surface or bed");
 }
}
Console.WriteLine($"PASS: {assertions} total field and reference-sheet assertions.");
