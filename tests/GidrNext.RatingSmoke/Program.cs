using System.Text.Json;
using GidrNext;

int assertions = 0;
void Check(bool condition, string message) { assertions++; if (!condition) throw new Exception(message); }
void Near(double actual, double expected, string message) => Check(Math.Abs(actual - expected) <= 1e-9 * Math.Max(1, Math.Abs(expected)), $"{message}: {actual:R} != {expected:R}");
void Invalid(Action action, string message) { try { action(); } catch (ValidationException) { assertions++; return; } throw new Exception(message); }
var profile = new Project
{
    WaterLevel = 2, Datum = 0, Title = "Аналитический треугольный створ", River = "Контрольный профиль",
    Points = [new() { Distance = 0, Elevation = 10 }, new() { Distance = 10, Elevation = 0 }, new() { Distance = 20, Elevation = 10 }]
};
const double n = .05, slope = .001;
var before = JsonSerializer.Serialize(profile);
var generated = RatingEngine.Manning(profile, 1, 3, 1, n, slope);
Check(generated.Count == 3, "Manning includes both aligned range endpoints");
for (int i = 0; i < generated.Count; i++)
{
    double h = i + 1, area = h * h, perimeter = 2 * Math.Sqrt(2) * h;
    double velocity = Math.Pow(area / perimeter, 2.0 / 3) * Math.Sqrt(slope) / n;
    Near(generated[i].Level, h, "Requested stage");
    Near(generated[i].Area!.Value, area, "Analytic triangle area clips both banks at waterline");
    Near(generated[i].Width!.Value, 2 * h, "Analytic triangle water width");
    Near(generated[i].Discharge, area * velocity, "Analytic SI Manning discharge");
    Near(generated[i].MeanVelocity!.Value, velocity, "Mean velocity Q / area");
    Check(generated[i].Source.Contains("Маннинг") && generated[i].Source.Contains("n=") && generated[i].Source.Contains("S="), "Generated rows retain model source and explicit parameters");
}
Check(JsonSerializer.Serialize(profile) == before, "Stage sweep preserves the original profile and water level");
var dry = RatingEngine.Manning(profile, -1, 1, 1, n, slope);
Near(dry[0].Discharge, 0, "Below-bed stage is dry"); Near(dry[1].Discharge, 0, "Bed-contact stage is dry");
Check(dry[0].MeanVelocity == null && dry[1].MeanVelocity == null, "Dry area does not fabricate mean velocity");
var unaligned = RatingEngine.Manning(profile, 1, 2, .4, n, slope);
Check(unaligned.Count == 3, "Unaligned endpoint is not extrapolated to a fourth stage");
Near(unaligned[^1].Level, 1.8, "Unaligned sweep remains inside requested range");
Invalid(() => RatingEngine.Manning(profile, 1, 11, 1, n, slope), "Reject stage beyond the surveyed bank heights");
Invalid(() => RatingEngine.Manning(profile, 1, 3, 0, n, slope), "Reject zero step");
Invalid(() => RatingEngine.Manning(profile, 3, 1, 1, n, slope), "Reject reversed range");
Invalid(() => RatingEngine.Manning(profile, 1, 3, 10, n, slope), "Reject a one-point sweep");
Invalid(() => RatingEngine.Manning(profile, 1, 3, .001, n, slope), "Bound stage count before allocation");
Invalid(() => RatingEngine.Manning(profile, 1, 3, 1, 0, slope), "Do not infer missing roughness");
Invalid(() => RatingEngine.Manning(profile, 1, 3, 1, n, 0), "Do not infer missing energy slope");
Invalid(() => RatingEngine.Manning(profile, 1, 3, 1, n, double.NaN), "Reject nonfinite model parameter");
var curve = new RatingData
{
    Title = "Контрольная таблица H,Q,ω,B", LevelScale = 100, DischargeScale = 1000, AreaScale = 100, VelocityScale = 10,
    Points = [new() { Level = 1, Discharge = 10, Area = 5, Width = 4 }, new() { Level = 2, Discharge = 30, Area = 10, Width = 6 }, new() { Level = 4, Discharge = 50, Area = 15, Width = 10 }]
};
var curveBefore = JsonSerializer.Serialize(curve);
Near(RatingEngine.Interpolate(curve, 1), 10, "First measured endpoint");
Near(RatingEngine.Interpolate(curve, 4), 50, "Last measured endpoint");
Near(RatingEngine.Interpolate(curve, 3), 40, "Linear interpolation on a nonuniform stage grid");
Invalid(() => RatingEngine.Interpolate(curve, .99), "Reject extrapolation below measured range");
Invalid(() => RatingEngine.Interpolate(curve, 4.01), "Reject extrapolation above measured range");
Invalid(() => RatingEngine.Interpolate(curve, double.PositiveInfinity), "Reject nonfinite query");
Near(RatingEngine.InterpolateLevel(curve,10),1,"Inverse: exact lower endpoint");
Near(RatingEngine.InterpolateLevel(curve,30),2,"Inverse: exact interior knot is counted only once");
Near(RatingEngine.InterpolateLevel(curve,50),4,"Inverse: exact upper endpoint");
Near(RatingEngine.InterpolateLevel(curve,20),1.5,"Inverse: first interval");
Near(RatingEngine.InterpolateLevel(curve,40),3,"Inverse: nonuniform stage interval");
foreach(double q in new[]{10.001,17.3,29.999,30.001,49.999})
    Near(RatingEngine.Interpolate(curve,RatingEngine.InterpolateLevel(curve,q)),q,"Forward/inverse roundtrip on nonuniform monotone curve");
foreach(double q in new[]{-1,0,9.999,50.001,double.NaN,double.PositiveInfinity,1e12+1})
    Invalid(()=>RatingEngine.InterpolateLevel(curve,q),"Inverse rejects invalid/out-of-range discharge without extrapolation");
Invalid(()=>RatingEngine.InterpolateLevel(new(){Points=[curve.Points[0]]},10),"Inverse requires a curve");
var inverseBranches=new RatingData{Points=[new(){Level=1,Discharge=10},new(){Level=2,Discharge=50},new(){Level=3,Discharge=30}]};
Invalid(()=>RatingEngine.InterpolateLevel(inverseBranches,40),"Two segment crossings are ambiguous; sorting by discharge is forbidden");
Invalid(()=>RatingEngine.InterpolateLevel(inverseBranches,30),"An exact vertex plus another segment crossing is ambiguous");
Near(RatingEngine.InterpolateLevel(inverseBranches,50),2,"Single extremum remains a unique exact vertex");
Near(RatingEngine.InterpolateLevel(inverseBranches,20),1.25,"A unique crossing on a nonmonotone curve is usable");
var plateau=new RatingData{Points=[new(){Level=0,Discharge=0},new(){Level=1,Discharge=0},new(){Level=2,Discharge=10}]};
Invalid(()=>RatingEngine.InterpolateLevel(plateau,0),"Zero discharge over a dry plateau cannot determine a level");
Near(RatingEngine.InterpolateLevel(plateau,5),1.5,"Plateau elsewhere does not prevent a unique wet-level result");
var descending=new RatingData{Points=[new(){Level=1,Discharge=20},new(){Level=2,Discharge=10}]};
Near(RatingEngine.InterpolateLevel(descending,15),1.5,"Unique descending branch keeps source H ordering");
Near(RatingEngine.InterpolateLevel(new(){SmoothCurves=true,Points=curve.Points},40),3,"Graph smoothing does not change inverse interpolation");
foreach(double q in new[]{double.NaN,double.NegativeInfinity,-.1,1e12+1})
{
    Invalid(()=>new DesignDischarges{Q1=q}.Validate(),"Persisted target discharges have numeric bounds");
    Invalid(()=>new DesignDischarges{Q3=q}.Validate(),"Q3 has the same numeric bounds as the other design discharges");
}
var all = RatingDrawing.Build(curve, "Контрольная река");
Check(all.Entities.OfType<ScenePolyline>().Count(p => p.Layer == "CURVE") == 3, "Known area yields Q, area and mean-velocity curves");
Check(all.Entities.OfType<SceneText>().Count(t => t.Text == HeightReference.LevelAxis) == 3, "All engineering rating curves explicitly place H on the vertical axis");
Check(all.Notes.Count == curve.Points.Count + 1 && all.Notes.Skip(1).All(note => note.Contains("source=")), "Drawing retains per-row provenance and the user title");
Check(all.Entities.OfType<SceneLine>().Count(l=>l.Layer=="FOOTER")==15,"Three plots have complete five-edge footer bands");
Check(all.Entities.OfType<SceneText>().Count(t=>t.Layer=="LEGEND"&&t.Text=="Условные обозначения")==1,"Combined plots share one legend");
Check(all.Entities.OfType<SceneText>().Any(t=>t.Text=="Система высот — БС 77 г."),"Requested exact height-system caption is retained");
Check(!all.Entities.Any(t=>t.Layer=="GRID"),"Hydraulic plots use ticks rather than a full rectangular grid");
Check(all.Entities.OfType<ScenePolyline>().Count(p=>p.Layer=="MARKERS")==9,"Every known sample has its own marker");
var footers=all.Entities.OfType<SceneLine>().Where(l=>l.Layer=="FOOTER"&&l.Start.Y==l.End.Y).ToArray();
Check(footers.Select(l=>Math.Round(l.Start.Y,10)).Distinct().Count()==2,"All footer bands and H axes share the same baseline");
var manningScene = RatingDrawing.Build(new RatingData { Points = generated }, "Контрольный профиль");
Check(manningScene.Notes.Any(note => note.Contains("n=0.05") && note.Contains("S=0.001")), "Calculated drawing preserves explicit Manning roughness and energy slope");
var qCurve = RatingDrawing.Build(curve, "Контрольная река", 1).Entities.OfType<ScenePolyline>().Single(p => p.Layer == "CURVE");
Near(qCurve.Points[1].Y - qCurve.Points[0].Y, (2 - 1) * 1000.0 / curve.LevelScale, "Q(H) stage difference maps to Y at the requested physical scale");
Near(qCurve.Points[1].X - qCurve.Points[0].X, (30 - 10) * 1000.0 / curve.DischargeScale, "Q(H) discharge difference maps to X at the requested physical scale");
Check(JsonSerializer.Serialize(curve) == curveBefore, "Interpolation and drawing preserve source rows, order and optional data");
var unknown = JsonSerializer.Deserialize<RatingData>(curveBefore)!; unknown.Points[1].Area = null;
Check(unknown.Points[1].MeanVelocity == null, "Missing area leaves velocity unknown");
var unknownCombined = RatingDrawing.Build(unknown, "");
Check(unknownCombined.Entities.OfType<ScenePolyline>().Count(p => p.Layer == "CURVE") == 1, "Unknown middle values do not create extra continuous area/velocity polylines");
Check(unknownCombined.Entities.OfType<SceneText>().Count(t => t.Text == HeightReference.LevelAxis) == 3, "Two separated known area/velocity points still make both panels available");
foreach (int selected in new[] { 2, 3 })
{
    var separated = RatingDrawing.Build(unknown, "", selected);
    Check(!separated.Entities.OfType<ScenePolyline>().Any(p => p.Layer == "CURVE"), "An unknown middle value must not be bridged by a polyline");
    Check(separated.Entities.OfType<SceneLine>().Count(l => l.Layer == "CURVE") == 4, "Two isolated known observations are drawn as two cross markers");
    Check(separated.Entities.OfType<SceneText>().Any(t => t.Text.StartsWith("Неизвестных точек: 1.")), "Legend reports the unknown point without substituting zero");
}
var insufficient = JsonSerializer.Deserialize<RatingData>(curveBefore)!;
insufficient.Points[0].Area = null; insufficient.Points[1].Area = null;
Invalid(() => RatingDrawing.Build(insufficient, "", 2), "Explicit area graph requires two known values");
Invalid(() => RatingDrawing.Build(insufficient, "", 3), "Explicit velocity graph requires two known values");
Check(RatingDrawing.Build(insufficient, "").Entities.OfType<SceneText>().Count(t => t.Text == HeightReference.LevelAxis) == 1, "Combined drawing omits a panel only when fewer than two values are known");
var dryFirst = new RatingData { Points = RatingEngine.Manning(profile, 0, 3, 1, n, slope) };
Check(dryFirst.Points[0].Area == 0 && dryFirst.Points[0].MeanVelocity == null, "Dry leading row has unknown velocity rather than a fabricated zero");
var dryVelocityScene = RatingDrawing.Build(dryFirst, "", 3);
var dryVelocity = dryVelocityScene.Entities.OfType<ScenePolyline>().Single(p => p.Layer == "CURVE");
Check(dryVelocity.Points.Count == 3, "Leading dry row does not suppress the remaining three known velocity points");
Near(dryVelocity.Points[1].Y - dryVelocity.Points[0].Y, 1000 / dryFirst.LevelScale, "Known velocity stages retain their true H spacing after a dry leading row");
Check(RatingDrawing.Build(dryFirst, "").Entities.OfType<ScenePolyline>().Count(p => p.Layer == "CURVE") == 3, "Combined dry-leading table still renders all three available curves");
var dryBeforeBoundary=JsonSerializer.Serialize(dryFirst);
var boundaryScene=RatingDrawing.Build(dryFirst,"",3,sourceProfile:profile);
var boundaryCurve=boundaryScene.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE");
var boundaryAxis=boundaryScene.Entities.OfType<SceneLine>().Where(l=>l.Layer=="AXES"&&l.Start.X==l.End.X).OrderByDescending(l=>Math.Abs(l.End.Y-l.Start.Y)).First();
Check(boundaryCurve.Points.Count==4,"Verified bed-contact row adds one plotting endpoint");
Near(boundaryCurve.Points[0].X,boundaryAxis.Start.X,"Velocity starts at the true zero axis");
Near(boundaryCurve.Points[1].Y-boundaryCurve.Points[0].Y,1000/dryFirst.LevelScale,"Boundary endpoint preserves its bed level and the first wet stage");
Check(boundaryScene.Entities.OfType<SceneText>().Any(t=>t.Text.Contains("Начало V(H)")),"Legend identifies the bed value as a plotting limit");
Check(JsonSerializer.Serialize(dryFirst)==dryBeforeBoundary&&dryFirst.Points[0].MeanVelocity==null,"Drawing does not replace 0/0 in calculation or persisted source data");
Check(RatingDrawing.CurveValue(new(){Level=-1,Discharge=0,Area=0},RatingQuantity.MeanVelocity,0)==null,"A dry row below the bed is not changed into a zero sample");
Check(RatingDrawing.CurveValue(new(){Level=0,Discharge=0,Area=null},RatingQuantity.MeanVelocity,0)==null,"Unknown area at the bed is never changed into a zero sample");
var wrongBed=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(profile))!;foreach(var point in wrongBed.Points)point.Elevation+=10;
Check(RatingDrawing.Build(dryFirst,"",3,sourceProfile:wrongBed).Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE").Points.Count==3,"A changed survey bed cannot zero an unrelated accepted dry row");
var withGap=JsonSerializer.Deserialize<RatingData>(dryBeforeBoundary)!;withGap.Points[2].Area=null;
Check(RatingDrawing.Build(withGap,"",3,sourceProfile:profile).Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE").Points.Count==2,"An internal missing area still breaks the line after the initial zero-to-wet segment");
var smoothBoundary=JsonSerializer.Deserialize<RatingData>(dryBeforeBoundary)!;smoothBoundary.SmoothCurves=true;
var smoothBoundaryCurve=RatingDrawing.Build(smoothBoundary,"",3,sourceProfile:profile).Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE");
Near(smoothBoundaryCurve.Points[0].X,boundaryAxis.Start.X,"Smoothing preserves the zero-velocity endpoint");
var combinedBoundary=RatingDrawing.Build(dryFirst,"",sourceProfile:profile);
Check(combinedBoundary.Entities.OfType<ScenePolyline>().Where(p=>p.Layer=="CURVE").Last().Points.Count==4,"Combined Q-area-velocity sheet includes the same bed limit");
Check(DxfExport.ToDxf(boundaryScene).Contains("H=0; Q=0; area=0"),"DXF keeps original dry-row provenance while drawing the boundary endpoint");
var brokenRuns = new RatingData
{
    Points = Enumerable.Range(1, 5).Select(i => new RatingPoint { Level = i, Discharge = i * 10, Area = i == 3 ? null : i * 2 }).ToList()
};
var splitArea = RatingDrawing.Build(brokenRuns, "", 2);
var areaRuns = splitArea.Entities.OfType<ScenePolyline>().Where(p => p.Layer == "CURVE").ToArray();
Check(areaRuns.Length == 2 && areaRuns.All(run => run.Points.Count == 2), "A missing middle area splits two known contiguous runs instead of joining across the gap");
Near(areaRuns[1].Points[0].Y - areaRuns[0].Points[^1].Y, 2 * 1000 / brokenRuns.LevelScale, "Gap preserves the missing stage rather than compressing the H axis");
var branches = new RatingData { Points = [new() { Level = 1, Discharge = 10 }, new() { Level = 1, Discharge = 20 }] };
var branchesBefore = JsonSerializer.Serialize(branches);
Invalid(() => RatingEngine.Validate(branches), "Different discharges at the same H require an explicit separate branch");
Check(JsonSerializer.Serialize(branches) == branchesBefore, "Branch ambiguity does not silently merge or sort source measurements");
Invalid(() => RatingEngine.Interpolate(branches, 1), "Do not choose a branch by table ordering");
var backtracking = JsonSerializer.Deserialize<RatingData>(curveBefore)!;
backtracking.Points[0].Discharge = 20; backtracking.Points[1].Discharge = 10;
RatingEngine.Validate(backtracking);
Near(RatingEngine.Interpolate(backtracking, 1.5), 15, "Explicit table preserves a falling Q segment without silently forcing monotonicity");

void CheckScene(DrawingScene scene)
{
    Check(double.IsFinite(scene.Bounds.Width) && double.IsFinite(scene.Bounds.Height) && scene.Bounds.Width > 0 && scene.Bounds.Height > 0, "Finite positive scene bounds");
    void Point(ScenePoint p) => Check(double.IsFinite(p.X) && double.IsFinite(p.Y), "Finite scene point");
    foreach (var e in scene.Entities)
        switch (e)
        {
            case SceneLine l: Point(l.Start); Point(l.End); break;
            case ScenePolyline p: foreach (var pt in p.Points) Point(pt); break;
            case SceneText t: Point(t.Position); Check(double.IsFinite(t.Height) && t.Height > 0, "Finite positive text height"); break;
        }
}
CheckScene(all);
CheckScene(dryVelocityScene); CheckScene(splitArea);
string dxf = DxfExport.ToDxf(all);
Check(dxf.Contains("AC1015") && dxf.EndsWith("0\nEOF\n"), "Combined rating drawing exports as complete DXF 2000");
Check(dxf.Contains("\\U+0411\\U+0421 77") && !dxf.Any(c => c > 127), "Combined DXF uses ASCII Unicode escapes for BS-77 labels");
Check(dxf.Contains("999\n") && dxf.Contains("source="), "DXF persists provenance as comments rather than discarding it");
if (args.FirstOrDefault(a => !a.StartsWith("--")) is string output)
{
    Directory.CreateDirectory(output);
    DxfExport.Save(all, Path.Combine(output, "rating-all.dxf"));
}

var falling = new RatingData { Points = [new() { Level = 1, Discharge = 10, Area = 1 }, new() { Level = 2, Discharge = 10, Area = 2 }, new() { Level = 3, Discharge = 10, Area = 3 }] };
var fallingScene = RatingDrawing.Build(falling, "", 3);
foreach (var point in fallingScene.Entities.OfType<ScenePolyline>().SelectMany(p => p.Points))
    Check(point.X >= fallingScene.Bounds.MinX && point.X <= fallingScene.Bounds.MaxX && point.Y >= fallingScene.Bounds.MinY && point.Y <= fallingScene.Bounds.MaxY, "Decreasing V(H) geometry must remain inside layout bounds");
var editable = new RatingPoint { Discharge = 10, Area = 5 }; int velocityNotifications = 0;
editable.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(RatingPoint.MeanVelocity)) velocityNotifications++; };
editable.Discharge = 20; editable.Area = 4;
Near(editable.MeanVelocity!.Value, 5, "Edited table recomputes mean velocity");
Check(velocityNotifications == 2, "Dependent mean velocity cells receive notifications for discharge and area edits");
string editableJson = JsonSerializer.Serialize(editable);
Check(!editableJson.Contains("\"MeanVelocity\""), "Persistence stores source Q and area without persisting derived mean velocity");
Near(JsonSerializer.Deserialize<RatingPoint>(editableJson)!.MeanVelocity!.Value, 5, "Derived mean velocity is recomputed after source-data roundtrip");
// Observed Gidr83 values, retained under analysis/synthetic-check-01/observed-gidr83-04.
// Expected numbers are screenshot transcriptions, not the implementation formula.
var gidrProfile=new Project {
    WaterLevel=101.5,Datum=99,Title="Синтетический контроль Gidr83",
    Points=[new(){Distance=0,Elevation=103},new(){Distance=1,Elevation=102.5},new(){Distance=2,Elevation=102},
        new(){Distance=3,Elevation=101.5},new(){Distance=4,Elevation=101},new(){Distance=5,Elevation=100.5},
        new(){Distance=6,Elevation=100},new(){Distance=14,Elevation=100},new(){Distance=16,Elevation=101},
        new(){Distance=18,Elevation=102},new(){Distance=20,Elevation=103}]
};
var gidrBefore=JsonSerializer.Serialize(gidrProfile);
var gidr=RatingEngine.Generate(gidrProfile,100.5,102.5,.5,.04,.001,RatingCalculationMethod.Gidr83Method1);
double[] observedQ=[1.848821,6.830830,14.848880,26.012113,40.477532];
double[] observedV=[.410849,.683083,.899932,1.083838,1.245463];
double[] observedArea=[4.5,10,16.5,24,32.5];
for(int i=0;i<gidr.Count;i++)
{
    Near(gidr[i].Level,100.5+.5*i,"Gidr83 control stage");
    Check(Math.Round(gidr[i].Discharge,6)==observedQ[i],"Gidr83 Q agrees with observed screenshot precision");
    Check(Math.Round(gidr[i].MeanVelocity!.Value,6)==observedV[i],"Gidr83 V agrees with observed screenshot precision");
    Near(gidr[i].Area!.Value,observedArea[i],"Gidr83 observed area");
    Check(gidr[i].Source.Contains("Gidr83")&&gidr[i].Source.Contains("метод 1")&&gidr[i].Source.Contains("n=0.04")&&gidr[i].Source.Contains("J=0.001"),"Gidr83 row preserves method and explicit inputs");
}
Check(JsonSerializer.Serialize(gidrProfile)==gidrBefore,"Gidr83 sweep does not change source points or water level");
// Independent second profile: exact saved detailed values from 26_QH_corrected.aqu.
// SHA256 d54c682480e72eab2e6fa74f6b3233d9f027a45c348546d3c132983d97f5dab1.
var realProfile=new Project {WaterLevel=127,Points=[new(){Distance=0,Elevation=129.6},new(){Distance=9.7,Elevation=129.34},
    new(){Distance=14.9,Elevation=128.25},new(){Distance=26,Elevation=127.15},new(){Distance=30.1,Elevation=126.65},
    new(){Distance=32.76,Elevation=127},new(){Distance=33.9,Elevation=127.15},new(){Distance=36.32,Elevation=127.4},
    new(){Distance=48.6,Elevation=128.67},new(){Distance=61.9,Elevation=129.03},new(){Distance=74.4,Elevation=129.58}]};
foreach(var (level,q) in new[]{(127.0,.20864425919277527),(127.15,.6073495266823682),(127.4,1.9859014325846658),(128.25,20.307479168422223)})
{
    var at=RatingEngine.Generate(realProfile,level,level+.01,.01,.065,.005554,RatingCalculationMethod.Gidr83Method1)[0];
    Near(at.Discharge,q,"Recovered expression matches exact saved Q from real project");
}
var gidrDry=RatingEngine.Generate(gidrProfile,99.5,100,.5,.04,.001,RatingCalculationMethod.Gidr83Method1);
Check(gidrDry.All(p=>p.Discharge==0&&p.Area==0&&p.MeanVelocity==null),"Dry stages remain dry and have no fabricated velocity");
Invalid(()=>RatingEngine.Generate(gidrProfile,100.5,104,.5,.04,.001,RatingCalculationMethod.Gidr83Method1),"Gidr83 model respects surveyed-bank bounds");
Invalid(()=>RatingEngine.Generate(gidrProfile,100.5,102.5,.0001,.04,.001,RatingCalculationMethod.Gidr83Method1),"Gidr83 sweep is bounded before allocation");
Invalid(()=>RatingEngine.Generate(gidrProfile,100.5,102.5,.5,.04,.001,(RatingCalculationMethod)99),"Unknown method cannot select another operation by ordering");
Invalid(()=>RatingEngine.Generate(gidrProfile,100.5,102.5,.5,0,.001,RatingCalculationMethod.Gidr83Method1),"Gidr83 does not infer roughness");
Invalid(()=>RatingEngine.Generate(gidrProfile,100.5,102.5,.5,.04,0,RatingCalculationMethod.Gidr83Method1),"Gidr83 does not infer slope");
Invalid(()=>RatingEngine.Generate(gidrProfile,100.5,102.5,.5,double.Epsilon,.001,RatingCalculationMethod.Gidr83Method1),"Numeric expansion fails with a domain error");
var unsorted=JsonSerializer.Deserialize<Project>(gidrBefore)!;
(unsorted.Points[2],unsorted.Points[3])=(unsorted.Points[3],unsorted.Points[2]);
var unsortedBefore=JsonSerializer.Serialize(unsorted);
Invalid(()=>RatingEngine.Generate(unsorted,100.5,102.5,.5,.04,.001,RatingCalculationMethod.Gidr83Method1),"Backtracking input is rejected at producer boundary");
Check(JsonSerializer.Serialize(unsorted)==unsortedBefore,"Bad input is not silently sorted or repaired");
var legacy=JsonSerializer.Deserialize<RatingData>("{\"ManningN\":0.04,\"EnergySlope\":0.001}")!;
Check(legacy.CalculationMethod==RatingCalculationMethod.Manning&&legacy.RoughnessN==.04&&legacy.EnergySlope==.001,"Legacy files retain Manning and exact old roughness key");
var compatible=new RatingData {Points=gidr,CalculationMethod=RatingCalculationMethod.Gidr83Method1,RoughnessN=.04,EnergySlope=.001,CalculationFrom=100.5,CalculationTo=102.5,CalculationStep=.5};
var compatibleJson=JsonSerializer.Serialize(compatible);
var compatibleRoundtrip=JsonSerializer.Deserialize<RatingData>(compatibleJson)!;
Check(compatibleJson.Contains("\"ManningN\":0.04")&&compatibleRoundtrip.CalculationMethod==RatingCalculationMethod.Gidr83Method1&&compatibleRoundtrip.CalculationFrom==100.5&&compatibleRoundtrip.CalculationTo==102.5&&compatibleRoundtrip.CalculationStep==.5,"Named model, inputs and range survive project persistence with legacy wire key");
var gidrScene=RatingDrawing.Build(compatible,"Синтетический контроль");
Check(gidrScene.Entities.OfType<ScenePolyline>().Count(p=>p.Layer=="CURVE")==3,"Recovered method uses the same three-curve drawing pipeline");
Check(DxfExport.ToDxf(gidrScene).Contains("Gidr83")&&DxfExport.ToDxf(gidrScene).Contains("J=0.001"),"DXF preserves recovered-method provenance");
var smooth=CurveSmoothing.Interpolate([new(0,0),new(1,1),new(4,2)]);
Near(smooth.Single(p=>p.Y==.5).X,.3125,"PCHIP independent Hermite midpoint before the middle observation");
Near(smooth.Single(p=>p.Y==1.5).X,2.1875,"PCHIP independent Hermite midpoint after the middle observation");
var uneven=CurveSmoothing.Interpolate([new(0,0),new(1,1),new(9,3)]);
Near(uneven.Single(p=>p.Y==2).X,3.875,"Weighted PCHIP derivatives respect nonuniform H intervals");
Check(smooth.Contains(new ScenePoint(0,0))&&smooth.Contains(new ScenePoint(1,1))&&smooth.Contains(new ScenePoint(4,2)),"Smoothing passes exactly through every supplied node");
foreach(var p in smooth)Check(p.X>=0&&p.X<=4&&p.Y>=0&&p.Y<=2,"Smoothing stays within the observed extent");
var turning=CurveSmoothing.Interpolate([new(1,0),new(3,1),new(3,2),new(1,3)]);
var capacity=CurveSmoothing.Interpolate(Enumerable.Range(0,10000).Select(i=>new ScenePoint(i*i*.01,i*.01)).ToArray());
Check(capacity.Count<=100000&&capacity[0]==new ScenePoint(0,0)&&capacity[^1]==new ScenePoint(9999*9999*.01,9999*.01),"Largest supported main-window table has bounded display geometry and exact endpoints");
Check(turning.All(p=>p.X>=1&&p.X<=3),"Plateau and local extrema do not overshoot or invent negative values");
var reversed=CurveSmoothing.Interpolate([new(4,2),new(1,1),new(0,0)]);
Check(reversed.SequenceEqual(smooth.Reverse()),"Descending H is rendered in its original order");
Invalid(()=>CurveSmoothing.Interpolate([new(0,0),new(1,1),new(2,1)]),"Duplicate H cannot silently choose a smoothed branch");
Invalid(()=>CurveSmoothing.Interpolate([new(0,0),new(1,2),new(2,1)]),"Unordered H cannot be silently sorted for smoothing");
var smoothData=JsonSerializer.Deserialize<RatingData>(curveBefore)!;smoothData.SmoothCurves=true;
var observedBefore=JsonSerializer.Serialize(smoothData.Points);var smoothScene=RatingDrawing.Build(smoothData,"",1);
var dense=smoothScene.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE");
Check(dense.Points.Count>smoothData.Points.Count,"Enabled smoothing reaches the production drawing pipeline");
Check(JsonSerializer.Serialize(smoothData.Points)==observedBefore,"Smoothing does not change source measurements or row provenance");
Near(RatingEngine.Interpolate(smoothData,3),40,"Visual smoothing does not change numeric linear interpolation");
Check(smoothScene.Entities.OfType<ScenePolyline>().Count(p=>p.Layer=="MARKERS")==3,"Only source observations get markers, not interpolated display vertices");
Check(JsonSerializer.Deserialize<RatingData>(JsonSerializer.Serialize(smoothData))!.SmoothCurves,"Smoothing preference persists in the project");
var gapped=new RatingData{SmoothCurves=true,Points=Enumerable.Range(1,7).Select(i=>new RatingPoint{Level=i,Discharge=i*i,Area=i==4?null:i*2}).ToList()};
var gapLines=RatingDrawing.Build(gapped,"",2).Entities.OfType<ScenePolyline>().Where(p=>p.Layer=="CURVE").ToArray();
Check(gapLines.Length==2&&gapLines.All(p=>p.Points.Count>3),"Two smoothed runs remain separated by an unknown area");
Check(gapLines[0].Points.Max(p=>p.Y)<gapLines[1].Points.Min(p=>p.Y),"Smoothing never bridges the missing observation");
if(args.FirstOrDefault(a=>!a.StartsWith("--")) is string smoothOutput)DxfExport.Save(smoothScene,Path.Combine(smoothOutput,"rating-smooth.dxf"));
// Analytic compound-section cases: boundaries 3 and 11 fall between survey stations.
var compound = new Project { WaterLevel=2, Points=[new(){Distance=0,Elevation=4},new(){Distance=2,Elevation=1},new(){Distance=4,Elevation=1},new(){Distance=6,Elevation=0},new(){Distance=8,Elevation=0},new(){Distance=10,Elevation=1},new(){Distance=12,Elevation=1},new(){Distance=14,Elevation=4}] };
List<CalculationSection> Zones(double ln=.05,double cn=.05,double rn=.05) => [new(){Name="Левая пойма",Kind=SectionKind.LeftFloodplain,Left=0,Right=3,RoughnessN=ln},new(){Name="Русло",Kind=SectionKind.Channel,Left=3,Right=11,RoughnessN=cn},new(){Name="Правая пойма",Kind=SectionKind.RightFloodplain,Left=11,Right=14,RoughnessN=rn}];
foreach(var method in new[]{RatingCalculationMethod.Manning,RatingCalculationMethod.Gidr83Method1})
{
    var one = new List<CalculationSection>{new(){Name="Русло",Kind=SectionKind.Channel,Left=0,Right=20,RoughnessN=n}};
    var oldRows=RatingEngine.Generate(profile,1,3,1,n,slope,method);
    var oneRows=RatingEngine.Generate(profile,1,3,1,n,slope,method,one);
    var emptyRows=RatingEngine.Generate(profile,1,3,1,n,slope,method,[]);
    for(int i=0;i<oldRows.Count;i++) {
        Near(oneRows[i].Discharge,oldRows[i].Discharge,"Single explicit sector retains existing Q");
        Near(oneRows[i].Area!.Value,oldRows[i].Area!.Value,"Single explicit sector retains geometry");
        Near(emptyRows[i].Discharge,oldRows[i].Discharge,"Empty sectors retain legacy Q");
        Check(oneRows[i].SectionResults.Count==1,"Generated rows retain sector evidence");
    }
    var zones=Zones();var result=SectionCalculation.Calculate(compound,2,slope,method,zones);
    Near(result.Sections[0].Area,4.0/3,"Left sector interpolated area");Near(result.Sections[1].Area,12,"Channel analytic area");Near(result.Sections[2].Area,4.0/3,"Right sector interpolated area");
    Near(result.Sections[0].Width,5.0/3,"Left waterline and section-boundary width");Near(result.Sections[1].Width,8,"Channel width");
    Near(result.Sections[0].WettedPerimeter,1+Math.Sqrt(13)/3,"Floodplain perimeter follows bed only");
    Near(result.Sections[1].WettedPerimeter,4+2*Math.Sqrt(5),"No artificial vertical division perimeter");
    Near(result.Area,44.0/3,"No duplicate area at shared boundaries");Near(result.Width,34.0/3,"No duplicate width at shared boundaries");
    Near(result.MeanDepth,result.Area/result.Width,"Total mean depth area / width");Near(result.Discharge,result.Sections.Sum(x=>x.Discharge),"Total discharge is sector sum");Near(result.MeanVelocity!.Value,result.Discharge/result.Area,"Total velocity Q / area");
    var different=SectionCalculation.Calculate(compound,2,slope,method,Zones(.03,.04,.08));
    Check(different.Sections[0].Discharge>different.Sections[2].Discharge,"Symmetric floodplains respect separate roughness");Near(different.Area,result.Area,"Roughness preserves geometry");
    foreach(var part in different.Sections) {
        Near(part.MeanDepth,part.Area/part.Width,"Sector mean depth area / width");
        double h=part.Area/part.Width,sqrtN=Math.Sqrt(part.RoughnessN);
        double exponent=2.5*sqrtN-.13-.75*Math.Sqrt(h)*(sqrtN-.1);
        double expected=method==RatingCalculationMethod.Manning ? Math.Pow(part.Area/part.WettedPerimeter,2.0/3)*Math.Sqrt(slope)/part.RoughnessN : Math.Pow(h,exponent+.5)*Math.Sqrt(slope)/part.RoughnessN;
        Near(part.Velocity,expected,"Independent sector velocity formula");Near(part.Discharge,part.Area*expected,"Independent sector discharge formula");
    }
    var atBed=SectionCalculation.Calculate(compound,1,slope,method,zones);
    Check(atBed.Sections[0].Area==0&&atBed.Sections[2].Area==0,"Floodplains at bed equality are dry");Check(atBed.Sections[0].Discharge==0&&atBed.Sections[2].Discharge==0,"Dry floodplains contribute no Q");Check(atBed.Sections[0].Velocity==0&&atBed.Sections[2].Velocity==0,"Dry floodplain velocity contributes zero");
    var below=SectionCalculation.Calculate(compound,.5,slope,method,zones);Near(below.Area,1.5,"Dry floodplain retains channel-only area");
    var contact=Zones();contact[0].Right=4;contact[1].Left=4;
    Near(SectionCalculation.Calculate(compound,1,slope,method,contact).Area,atBed.Area,"Water at shared-boundary elevation conserves area");
    var allDry=SectionCalculation.Calculate(compound,-1,slope,method,zones);Check(allDry.Area==0&&allDry.Discharge==0&&allDry.MeanVelocity==null,"Completely dry compound profile retains unknown velocity");
}
var isolated=new Project{WaterLevel=1,Points=[new(){Distance=0,Elevation=3},new(){Distance=2,Elevation=0},new(){Distance=4,Elevation=3},new(){Distance=6,Elevation=0},new(){Distance=8,Elevation=3}]};
var isolatedZones=new List<CalculationSection>{new(){Name="Русло",Kind=SectionKind.Channel,Left=0,Right=8,RoughnessN=n}};
var pools=SectionCalculation.Calculate(isolated,1,slope,RatingCalculationMethod.Gidr83Method1,isolatedZones);
Near(pools.Area,4.0/3,"Disconnected depressions included geometrically at common H");Near(pools.Width,8.0/3,"Disconnected depressions actual water width");Check(pools.Sections[0].IsolatedPools==1,"Two wet components report one additional isolated pool");
var touching=SectionCalculation.Calculate(isolated,3,slope,RatingCalculationMethod.Gidr83Method1,isolatedZones);Check(touching.Sections[0].IsolatedPools==1,"Wet intervals touching only at H are still disconnected");
void BadZones(Action<List<CalculationSection>> edit,string message){var z=Zones();edit(z);Invalid(()=>SectionCalculation.Validate(compound,z),message);}
BadZones(z=>z[0].Right=2.9,"Reject gap");BadZones(z=>z[0].Right=3.1,"Reject overlap");BadZones(z=>z[0].Left=-1,"Reject left extent");BadZones(z=>z[^1].Right=15,"Reject right extent");BadZones(z=>z[0].Left=1,"Reject uncovered edge");BadZones(z=>z[1].Right=z[1].Left,"Reject zero width");BadZones(z=>z[1].RoughnessN=double.NaN,"Reject NaN n");BadZones(z=>z[1].RoughnessN=0,"Reject zero n");BadZones(z=>z[1].Left=double.NaN,"Reject NaN bound");BadZones(z=>z[1].Kind=SectionKind.LeftFloodplain,"Reject duplicate kind / missing channel");BadZones(z=>z[0].Kind=(SectionKind)99,"Reject unknown kind");BadZones(z=>(z[0],z[1])=(z[1],z[0]),"Reject unordered sectors");
Check(legacy.Sections.Count==0,"Old project without sections remains single-sector");
var zonedData=new RatingData{Sections=Zones(.03,.04,.08),CalculationMethod=RatingCalculationMethod.Gidr83Method1,Points=RatingEngine.Generate(compound,1,2,.5,n,slope,RatingCalculationMethod.Gidr83Method1,Zones(.03,.04,.08))};
var zonedRoundtrip=JsonSerializer.Deserialize<RatingData>(JsonSerializer.Serialize(zonedData))!;
Check(zonedRoundtrip.Sections.Count==3&&zonedRoundtrip.Sections[0].Name=="Левая пойма"&&zonedRoundtrip.Sections[2].RoughnessN==.08,"Sector settings persist");Near(zonedRoundtrip.Sections[1].Left,3,"Left bound persists");Near(zonedRoundtrip.Sections[1].Right,11,"Right bound persists");Near(zonedRoundtrip.Points[2].SectionResults[1].Discharge,zonedData.Points[2].SectionResults[1].Discharge,"Sector evidence persists");
string acceptedRows=JsonSerializer.Serialize(zonedData.Points);zonedData.Sections[1].RoughnessN=.07;Check(JsonSerializer.Serialize(zonedData.Points)==acceptedRows,"Configuration edit does not replace accepted Q(H)");zonedData.SmoothCurves=true;RatingDrawing.Build(zonedData,"",1);Check(JsonSerializer.Serialize(zonedData.Points)==acceptedRows,"Smoothing leaves multisector Q(H) and evidence unchanged");
var asymmetric=new Project{WaterLevel=1.5,Points=[new(){Distance=0,Elevation=4},new(){Distance=2,Elevation=1},new(){Distance=4,Elevation=1},new(){Distance=6,Elevation=0},new(){Distance=8,Elevation=0},new(){Distance=10,Elevation=2},new(){Distance=12,Elevation=2},new(){Distance=14,Elevation=4}]};
var asymmetricResult=SectionCalculation.Calculate(asymmetric,1.5,slope,RatingCalculationMethod.Gidr83Method1,Zones());
Check(asymmetricResult.Sections[0].Area>0&&asymmetricResult.Sections[1].Area>0&&asymmetricResult.Sections[2].Area==0,"One dry floodplain does not suppress the wet opposite floodplain or channel");
var tinyN=Zones();tinyN[1].RoughnessN=double.Epsilon;
Invalid(()=>SectionCalculation.Calculate(compound,2,slope,RatingCalculationMethod.Gidr83Method1,tinyN),"Sector numeric expansion fails as domain error");
BadZones(z=>z[1].RoughnessN=1.1,"Reject section n above valid range");
BadZones(z=>z[1].RoughnessN=-.01,"Reject negative section n");
Check(zonedRoundtrip.Sections[0].Kind==SectionKind.LeftFloodplain&&zonedRoundtrip.Sections[1].Kind==SectionKind.Channel&&zonedRoundtrip.Sections[2].Kind==SectionKind.RightFloodplain,"Section types persist exactly");
// User-run compound section: analysis/gidr83-multisector-check/observed-2026-10-20.
// The following values are transcribed from screenshots, independently of the formula.
// The accompanying unchanged AQU additionally agrees within floating-point rounding.
var observedCompoundProfile=new Project {WaterLevel=103,Points=new[]{(0d,104d),(2d,103d),(4d,102d),(8d,102d),(9d,101d),(10d,100d),(18d,100d),(19d,101d),(20d,102d),(24d,102d),(26d,103d),(28d,104d)}.Select(v=>new SurveyPoint{Distance=v.Item1,Elevation=v.Item2}).ToList()};
var observedZones=new List<CalculationSection>{new(){Name="Левая пойма",Kind=SectionKind.LeftFloodplain,Left=0,Right=8,RoughnessN=.06},new(){Name="Русло",Kind=SectionKind.Channel,Left=8,Right=20,RoughnessN=.04},new(){Name="Правая пойма",Kind=SectionKind.RightFloodplain,Left=20,Right=28,RoughnessN=.08}};
var observedCompound=RatingEngine.Generate(observedCompoundProfile,101,104,1,.04,.001,RatingCalculationMethod.Gidr83Method1,observedZones);
// H, sector index, B, F, h, n, Y, J, V, Q, percentage. Digits follow displayed columns.
double[,] observedSectorCells={
    {103,0,6,5,.833333,.060,.383133,.00100000,.448664,2.243320,3.97},
    {104,0,8,12,1.500000,.060,.349228,.00100000,.743687,8.924249,8.49},
    {101,1,10,9,.900000,.040,.298849,.00100000,.726753,6.540775,100.00},
    {102,1,12,20,1.666667,.040,.273175,.00100000,1.173459,23.469185,100.00},
    {103,1,12,32,2.666667,.040,.247526,.00100000,1.645745,52.663835,93.10},
    {104,1,12,44,3.666667,.040,.226386,.00100000,2.031509,89.386414,84.99},
    {103,2,6,5,.833333,.080,.451923,.00100000,.332304,1.661520,2.94},
    {104,2,8,12,1.500000,.080,.409155,.00100000,.571484,6.857811,6.52}
};
int[] displayedDigits=[2,2,3,6,3,6,8,6,6,2];
for(int row=0;row<observedSectorCells.GetLength(0);row++)
{
    double h=observedSectorCells[row,0];int sector=(int)observedSectorCells[row,1];
    var total=observedCompound.Single(p=>p.Level==h);var part=total.SectionResults[sector];
    double y=2.5*Math.Sqrt(part.RoughnessN)-.13-.75*Math.Sqrt(part.MeanDepth)*(Math.Sqrt(part.RoughnessN)-.1);
    double[] actual=[h,part.Width,part.Area,part.MeanDepth,part.RoughnessN,y,.001,part.Velocity,part.Discharge,part.Discharge/total.Discharge*100];
    for(int cell=0;cell<actual.Length;cell++)
    {
        int expectedColumn=cell==0?0:cell+1;
        Check(Math.Round(actual[cell],displayedDigits[cell])==observedSectorCells[row,expectedColumn],$"Observed Gidr83 sector {sector+1} H={h}, column {cell} at screenshot precision");
    }
}
foreach(var (h,q,digits) in new[]{(101d,6.540775,6),(102d,23.469185,6),(103d,56.568675,6),(104d,105.16847,5)})
    Check(Math.Round(observedCompound.Single(p=>p.Level==h).Discharge,digits)==q,"Observed total Q at displayed precision");
foreach(var dryRow in observedCompound.Take(2))
{
    Check(dryRow.SectionResults[0].Area==0&&dryRow.SectionResults[2].Area==0,"No floodplain area at or below its bench elevation");
    Check(dryRow.SectionResults[0].Discharge==0&&dryRow.SectionResults[2].Discharge==0,"Missing dry floodplain rows add no modeled Q; missing source rows are not claimed as observed zeros");
}
// Independent observed isolated-depression run, saved method 1.
// AQU SHA256 a3022fe08b2aea09d8babb07ad275963234f98d95cfdf13f1921d765c4afac67.
// H=2/3 were predicted before the user run; H=1 is an additional observed row.
var observedPocketsProfile=new Project{WaterLevel=2,Points=new[]{(0d,3d),(2d,0d),(4d,3d),(5d,2d),(6d,1d),(7d,2d),(8d,3d)}.Select(p=>new SurveyPoint{Distance=p.Item1,Elevation=p.Item2}).ToList()};
var observedPocketsRows=RatingEngine.Generate(observedPocketsProfile,1,3,1,.04,.001,RatingCalculationMethod.Gidr83Method1,[new(){Name="Весь профиль",Kind=SectionKind.Channel,Left=0,Right=8,RoughnessN=.04}]);
foreach(var (h,b,a,depth,v,q,poolsCount) in new[]{
    (1d,1.3333333333333333,.6666666666666666,.5,.44875410960386986,.2991694064025799,0),
    (2d,4.666666666666666,3.6666666666666665,.7857142857142858,.6513030338012695,2.388111123937988,1),
    (3d,8d,10d,1.25,.9421619661617111,9.421619661617111,1)})
{
    var row=observedPocketsRows.Single(r=>r.Level==h);var section=row.SectionResults.Single();
    Near(section.Width,b,"Observed isolated-pool width");Near(section.Area,a,"Observed isolated-pool area");Near(section.MeanDepth,depth,"Observed isolated-pool mean depth");
    Near(section.Velocity,v,"Observed isolated-pool velocity");Near(section.Discharge,q,"Observed isolated-pool discharge");
    Check(section.IsolatedPools==poolsCount,"Only wet intervals count; point contact at H=3 keeps two intervals");
}
// Observed cut at x=9 and x=19, absent from the sparse input: original used explicit collinear stations.
// Source SHA256 021b97be9110113a5b5e2a76b50dc9875345251bc300a6b68a13110f85958d59.
var observedBetweenProfile=new Project{WaterLevel=103,Points=new[]{(0d,104d),(4d,102d),(8d,102d),(10d,100d),(18d,100d),(20d,102d),(24d,102d),(28d,104d)}.Select(p=>new SurveyPoint{Distance=p.Item1,Elevation=p.Item2}).ToList()};
var observedBetweenZones=new List<CalculationSection>{new(){Name="Левая пойма",Kind=SectionKind.LeftFloodplain,Left=0,Right=9,RoughnessN=.06},new(){Name="Русло",Kind=SectionKind.Channel,Left=9,Right=19,RoughnessN=.04},new(){Name="Правая пойма",Kind=SectionKind.RightFloodplain,Left=19,Right=28,RoughnessN=.08}};
var observedBetween=RatingEngine.Generate(observedBetweenProfile,101,104,1,.04,.001,RatingCalculationMethod.Gidr83Method1,observedBetweenZones);
foreach(var(h,index,b,a,depth,v,q)in new[]{
    (102d,0,1d,.5,.5,.2813620999893852,.1406810499946926),
    (103d,0,7d,6.5,.9285714285714286,.4938590112535778,3.2100835731482555),
    (104d,0,9d,14.5,1.6111111111111112,.7883924095875702,11.431689939019767),
    (101d,1,10d,9d,.9,.7267527677664151,6.540774909897736),
    (102d,1,10d,19d,1.9,1.2931175094516651,24.56923267958164),
    (103d,1,10d,29d,2.9,1.7424832443687912,50.53201408669494),
    (104d,1,10d,39d,3.9,2.1116492688080353,82.35432148351337),
    (102d,2,1d,.5,.5,.20038192127883536,.10019096063941768),
    (103d,2,7d,6.5,.9285714285714286,.3685502215115533,2.3955764398250965),
    (104d,2,9d,14.5,1.6111111111111112,.6080703111058212,8.817019511034408)})
{
    var part=observedBetween.Single(p=>p.Level==h).SectionResults[index];
    Near(part.Width,b,"Observed between-point cut width");Near(part.Area,a,"Observed between-point cut area");Near(part.MeanDepth,depth,"Observed between-point mean depth");
    Near(part.Velocity,v,"Observed between-point velocity");Near(part.Discharge,q,"Observed between-point discharge");
}
foreach(var(h,q,a,storedV)in new[]{(101d,6.540774909897736,9d,.726752758026123f),(102d,24.81010469021575,20d,1.2405052185058594f),(103d,56.137674099668295,42d,1.336611270904541f),(104d,102.60303093356754,68d,1.5088680982589722f)})
{
    var total=observedBetween.Single(p=>p.Level==h);Near(total.Discharge,q,"Observed combined Q");Near(total.Area!.Value,a,"Observed combined area");
    Check((float)total.MeanVelocity!.Value==storedV,"Combined Q/area agrees with original float32 velocity storage");
}
// Independent 80-digit Decimal evaluation of the user's literal formula:
// analysis/zheleznyakov-0.9.3/decimal_reference.py and decimal-reference.json.
foreach(var(h,roughness,c,v,q)in new[]{
    (1d,.035,22.578334381971743,.42454077056790901,.42454077056790901),
    (2.999,.035,28.941984910588417,.94241903385030568,8.4761177328686834),
    (3d,.035,28.944104330645871,.94264516776982898,8.4838065099284599),
    (3.001,.035,28.946223154207907,.94287127908326318,8.4914996822951476),
    (6d,.035,33.580464239504394,1.5466420881134766,55.679115172085162),
    (9d,.065,21.98679960548824,1.2402543990520467,100.46060632321579)})
{
    var row=RatingEngine.Generate(profile,h,h+.01,.01,roughness,slope,RatingCalculationMethod.Zheleznyakov)[0];
    Check(Math.Abs(row.Discharge-q)<=1e-12*Math.Max(1,q),"Zheleznyakov Q matches independent Decimal reference below/at/above 3 m");
    Near(row.MeanVelocity!.Value,v,"Zheleznyakov V matches independent Decimal reference");
    Near(SectionCalculation.ZheleznyakovCoefficient(h/(2*Math.Sqrt(2)),roughness),c,"Chezy C uses R=A/P, not mean depth A/B");
    Check(row.Source.Contains("Железнякова")&&row.Source.Contains("R=ω/P")&&row.Source.Contains("g=9.81")&&row.Source.Contains("S=0.001"),"Zheleznyakov source preserves formula and slope units");
    var singleSection=new[]{new CalculationSection{Name="Русло",Kind=SectionKind.Channel,Left=0,Right=20,RoughnessN=roughness}};
    var partitioned=RatingEngine.Generate(profile,h,h+.01,.01,roughness,slope,RatingCalculationMethod.Zheleznyakov,singleSection)[0];
    Near(partitioned.Discharge,q,"Explicit whole-profile partition shares the same Zheleznyakov calculation");
}
var zZones=Zones(.03,.04,.08);
var zParts=SectionCalculation.Calculate(compound,2,slope,RatingCalculationMethod.Zheleznyakov,zZones);
double[] zVelocities=[.7410498219005951,1.0218957905313912,.25684371193855204];
double[] zDischarges=[.9880664292007934,12.262749486376695,.34245828258473604];
for(int i=0;i<3;i++)
{
    Near(zParts.Sections[i].Velocity,zVelocities[i],"Partition V matches independent Decimal reference with its own R and n");
    Near(zParts.Sections[i].Discharge,zDischarges[i],"Partition Q matches independent Decimal reference without artificial wall perimeters");
}
Near(zParts.Discharge,zDischarges.Sum(),"Compound Zheleznyakov discharge sums its three partitions");
var zDry=RatingEngine.Generate(profile,-1,1,1,.035,slope,RatingCalculationMethod.Zheleznyakov);
Check(zDry[0].Discharge==0&&zDry[1].Discharge==0&&zDry[1].MeanVelocity==null,"Dry Zheleznyakov rows skip log(0) and preserve unknown mean velocity");
var zDryParts=SectionCalculation.Calculate(compound,.5,slope,RatingCalculationMethod.Zheleznyakov,zZones);
Check(zDryParts.Sections[0].Discharge==0&&zDryParts.Sections[2].Discharge==0&&zDryParts.Sections[1].Discharge>0,"Dry floodplains do not block a wet Zheleznyakov channel");
foreach(double radius in new[]{0d,-1,double.NaN,double.PositiveInfinity})
    Invalid(()=>SectionCalculation.ZheleznyakovCoefficient(radius,.035),"Invalid hydraulic radius fails explicitly");
Invalid(()=>SectionCalculation.ZheleznyakovCoefficient(1e-20,1),"Nonpositive Chezy branch fails instead of switching methods");
Invalid(()=>RatingEngine.Generate(profile,1,2,.5,double.Epsilon,slope,RatingCalculationMethod.Zheleznyakov),"Zheleznyakov numerical overflow fails explicitly");
var zData=new RatingData{CalculationMethod=RatingCalculationMethod.Zheleznyakov,RoughnessN=.035,EnergySlope=slope,Points=zDry};
var zJson=JsonSerializer.Serialize(zData);
Check(zJson.Contains("\"CalculationMethod\":\"Zheleznyakov\"")&&JsonSerializer.Deserialize<RatingData>(zJson)!.CalculationMethod==RatingCalculationMethod.Zheleznyakov,"Zheleznyakov persists its own named identity");
Check((int)RatingCalculationMethod.Manning==0&&(int)RatingCalculationMethod.Gidr83Method1==1,"Existing numeric method identities retain their meaning");
var zDrawing=RatingDrawing.Build(new RatingData{Points=RatingEngine.Generate(profile,1,3,1,.035,slope,RatingCalculationMethod.Zheleznyakov)},"");
Check(zDrawing.Notes.Any(note=>note.Contains("Железнякова")&&note.Contains("R=ω/P")),"Zheleznyakov provenance reaches drawing notes and DXF comments");
var autoProfile=new Project{WaterLevel=4,Points=[
    new(){Distance=0,Elevation=8},new(){Distance=2,Elevation=-2},
    new(){Distance=4,Elevation=4},new(){Distance=6,Elevation=2},
    new(){Distance=8,Elevation=4},new(){Distance=10,Elevation=7}]};
var autoSections=new[]{
    new CalculationSection{Name="Левая пойма",Kind=SectionKind.LeftFloodplain,Left=0,Right=4,RoughnessN=.05},
    new CalculationSection{Name="Русло",Kind=SectionKind.Channel,Left=4,Right=8,RoughnessN=.04},
    new CalculationSection{Name="Правая пойма",Kind=SectionKind.RightFloodplain,Left=8,Right=10,RoughnessN=.06}};
var range=ProfileLevelRange.FromProfile(autoProfile,autoSections);
Near(range.Minimum,2,"Automatic minimum belongs to channel, not the lower floodplain pocket");
Near(range.Maximum,7,"Automatic maximum uses the lower surveyed edge, not highest elevation");
Check(!range.WholeProfileAsChannel&&range.LimitingSide=="справа","Explicit channel identity and limiting side are retained");
var interpolatedSections=new[]{
    new CalculationSection{Name="Левая пойма",Kind=SectionKind.LeftFloodplain,Left=0,Right=3,RoughnessN=.05},
    new CalculationSection{Name="Русло",Kind=SectionKind.Channel,Left=3,Right=5,RoughnessN=.04},
    new CalculationSection{Name="Правая пойма",Kind=SectionKind.RightFloodplain,Left=5,Right=10,RoughnessN=.06}};
Near(ProfileLevelRange.FromProfile(autoProfile,interpolatedSections).Minimum,1,"Bed minimum includes interpolated channel boundaries between survey points");
var wholeRange=ProfileLevelRange.FromProfile(autoProfile);
Check(wholeRange.WholeProfileAsChannel&&wholeRange.Minimum==-2,"Whole-profile channel assumption is explicit when no partitions exist");
range.EnsureCovered(7);
void CoverageFailure(Action action,string side)
{
    try{action();}catch(ValidationException ex){Check(ex.Message.Contains(side)&&ex.Message.Contains("добавьте точки")&&ex.Message.Contains("не выполнен"),"Coverage failure explains side, remedy and incomplete calculation");return;}
    throw new Exception("Expected insufficient surveyed coverage");
}
CoverageFailure(()=>range.EnsureCovered(Math.BitIncrement(7)),"справа");
CoverageFailure(()=>range.EnsureCovered(9),"с обеих сторон");
var mirrored=new Project{Points=autoProfile.Points.AsEnumerable().Reverse().Select(p=>new SurveyPoint{Distance=10-p.Distance,Elevation=p.Elevation}).ToList()};
Check(ProfileLevelRange.FromProfile(mirrored).LimitingSide=="слева","Reversed cross-section reports its lower left edge");
CoverageFailure(()=>RatingEngine.Generate(autoProfile,2,7.1,1,.04,slope,RatingCalculationMethod.Manning,autoSections),"справа");
CoverageFailure(()=>SectionCalculation.Calculate(autoProfile,7.1,slope,RatingCalculationMethod.Manning,autoSections),"справа");
string autoBefore=JsonSerializer.Serialize(autoProfile),sectionsBefore=JsonSerializer.Serialize(autoSections);
foreach(var formula in Enum.GetValues<RatingCalculationMethod>())
{
    var automaticRows=RatingEngine.GenerateAutomatic(autoProfile,2,.04,slope,formula,autoSections);
    Check(automaticRows.Select(p=>p.Level).SequenceEqual(new[]{2d,4,6,7}),"Automatic sweep includes exact unaligned upper boundary for each formula");
    var edge=SectionCalculation.Calculate(autoProfile,7,slope,formula,autoSections);
    Near(automaticRows[^1].Discharge,edge.Discharge,"Upper automatic row matches calculation at surveyed limit");
    var wideStep=RatingEngine.GenerateAutomatic(autoProfile,20,.04,slope,formula,autoSections);
    Check(wideStep.Count==2&&wideStep[0].Level==2&&wideStep[^1].Level==7,"Automatic range smaller than step retains its two exact boundaries");
}
Check(JsonSerializer.Serialize(autoProfile)==autoBefore&&JsonSerializer.Serialize(autoSections)==sectionsBefore,"Automatic range and generation preserve survey and section inputs");
Check(RatingEngine.GenerateAutomatic(profile,10d/999,n,slope,RatingCalculationMethod.Manning).Count==1000,"Automatic table allows the exact 1000-row capacity");
Invalid(()=>RatingEngine.GenerateAutomatic(profile,.009,n,slope,RatingCalculationMethod.Manning),"Automatic rows remain bounded before allocation");
var flat=new Project{Points=[new(){Distance=0,Elevation=1},new(){Distance=10,Elevation=1}]};
Invalid(()=>RatingEngine.GenerateAutomatic(flat,1,n,slope,RatingCalculationMethod.Manning),"Flat survey cannot establish a wet automatic range");
Invalid(()=>RatingEngine.GenerateAutomatic(autoProfile,1,n,slope,RatingCalculationMethod.Manning,autoSections.Take(2).ToArray()),"Automatic minimum never ignores malformed section coverage");
Check(new RatingData().UsesAutomaticLevelRange,"New calculations default to automatic range");
var legacyRange=JsonSerializer.Deserialize<RatingData>("{\"CalculationFrom\":1,\"CalculationTo\":3}")!;
Check(!legacyRange.UsesAutomaticLevelRange,"Legacy explicit range stays manual");
legacyRange.AutomaticLevelRange=true;
Check(JsonSerializer.Deserialize<RatingData>(JsonSerializer.Serialize(legacyRange))!.UsesAutomaticLevelRange,"Explicit automatic mode survives serialization alongside displayed limits");
legacyRange.AutomaticLevelRange=false;
Check(!JsonSerializer.Deserialize<RatingData>(JsonSerializer.Serialize(legacyRange))!.UsesAutomaticLevelRange,"Explicit manual mode survives serialization");
var marked=new Project{WaterLevel=2,Datum=0,DefaultSlope=.001,Points=Enumerable.Range(0,7).Select(i=>new SurveyPoint{Label=(i+1).ToString(),Distance=i*10,Elevation=i is 0 or 6?5:i==3?3:0}).ToList()};
SectorMarkup.Mark(marked,0,0,TerrainKind.Floodplain);
SectorMarkup.Mark(marked,1,1,TerrainKind.Channel);
SectorMarkup.Mark(marked,2,2,TerrainKind.Island);
SectorMarkup.Mark(marked,4,4,TerrainKind.Channel);
SectorMarkup.Mark(marked,5,5,TerrainKind.Floodplain);
foreach(var p in marked.Points.Where(p=>p.SectionStart!=null))p.SectionStart!.RoughnessN=.04;
var mapped=ProfileSectors.Read(marked);
Check(mapped.Count==5&&mapped.Count(s=>s.Kind==SectionKind.Channel)==2,"Row markers support two channels around an island and two floodplains");
Near(ProfileLevelRange.FromProfile(marked,mapped).Minimum,0,"Automatic bed minimum considers every marked channel");
var lowerChannel=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(marked))!;lowerChannel.Points[4].Elevation=-2;
Near(ProfileLevelRange.FromProfile(lowerChannel,ProfileSectors.Read(lowerChannel)).Minimum,-2,"Deeper second channel determines automatic H minimum");
Check(ReferenceEquals(marked.Points[2].Sector,marked.Points[3].Sector),"Rows share the sector marker rather than duplicate its inputs");
marked.Points[3].Sector!.RoughnessN=.07;Near(marked.Points[2].SectionStart!.RoughnessN!.Value,.07,"Editing an interior row updates the owning sector n");
marked.Points[0].SectionStart!.Slope=.004;marked.Points[5].SectionStart!.Slope=.00025;
mapped=ProfileSectors.Read(marked);
foreach(var formula in Enum.GetValues<RatingCalculationMethod>())
{
    var distinct=SectionCalculation.Calculate(marked,2,.001,formula,mapped);
    var uniform=mapped.Select(s=>new CalculationSection{Name=s.Name,Kind=s.Kind,Left=s.Left,Right=s.Right,RoughnessN=s.RoughnessN,Slope=.001}).ToArray();
    var uniformResult=SectionCalculation.Calculate(marked,2,.001,formula,uniform);
    Near(distinct.Sections[0].Discharge,uniformResult.Sections[0].Discharge*2,"Left floodplain own slope changes Q by square-root ratio");
    Near(distinct.Sections[4].Discharge,uniformResult.Sections[4].Discharge*.5,"Right floodplain own slope participates in Q calculation");
    Near(distinct.Sections[1].Discharge,uniformResult.Sections[1].Discharge,"Floodplain slope does not change channel discharge");
    Near(distinct.Discharge,distinct.Sections.Sum(s=>s.Discharge),"Distinct sector slopes retain total Q as sum of sector Q");
    Near(distinct.Sections[0].Slope!.Value,.004,"Calculated evidence records absolute sector slope without per-mille conversion");
    var ownSlopes=mapped.Select(s=>new CalculationSection{Name=s.Name,Kind=s.Kind,Left=s.Left,Right=s.Right,RoughnessN=s.RoughnessN,Slope=s.Slope}).ToArray();
    Near(SectionCalculation.Calculate(marked,2,double.NaN,formula,ownSlopes).Discharge,distinct.Discharge,"All explicit sector slopes need no invented shared fallback");
}
marked.Points[1].SectionStart!.EffectiveSlope=.002;Near(marked.Points[1].SectionStart!.Slope!.Value,.002,"Slope entry in fractions is stored directly");
marked.Points[1].SectionStart!.EffectiveSlope=null;SectorMarkup.AttachRows(marked);Near(marked.Points[1].Sector!.EffectiveSlope!.Value,.001,"Clearing a sector override restores the common slope");
var dryIsland=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(marked))!;dryIsland.Points[2].Elevation=dryIsland.Points[3].Elevation=dryIsland.Points[4].Elevation=3;
var dryIslandParts=ProfileSectors.Read(dryIsland);
Near(SectionCalculation.Calculate(dryIsland,2,.001,RatingCalculationMethod.Manning,dryIslandParts).Sections[2].Discharge,0,"Island above the waterline contributes zero Q");
Check(SectionCalculation.Calculate(dryIsland,4,.001,RatingCalculationMethod.Manning,dryIslandParts).Sections[2].Discharge>0,"Flooded island contributes according to its relief and hydraulic parameters");
var partialMarkup=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(marked))!;partialMarkup.Points[0].SectionStart=null;
Invalid(()=>ProfileSectors.Read(partialMarkup),"Unmarked prefix cannot be silently assigned a sector");
ProjectValidator.Validate(partialMarkup); // Incomplete markup can be retained while entering data.
partialMarkup=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(marked))!;partialMarkup.Points[1].SectionStart!.RoughnessN=null;
Invalid(()=>ProfileSectors.Read(partialMarkup),"Unentered n blocks calculation without fabricating a default");
Check(ProfileSectors.Read(partialMarkup,false)[1].KnownRoughnessN==null,"Geometry summary retains unknown n rather than inventing a displayed value");
Invalid(()=>SectionCalculation.Calculate(partialMarkup,2,.001,RatingCalculationMethod.Manning,ProfileSectors.Read(partialMarkup,false)),"Geometry-only sections cannot bypass roughness validation in calculation");
partialMarkup=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(marked))!;partialMarkup.DefaultSlope=null;
Invalid(()=>ProfileSectors.Read(partialMarkup),"Unentered effective slope blocks calculation");
var terminalMarkup=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(marked))!;
SectorMarkup.Mark(terminalMarkup,6,6,TerrainKind.Floodplain);
Check(terminalMarkup.Points[^1].Sector!.Kind==TerrainKind.Floodplain,"Final row accepts a floodplain boundary");
Check(ProfileSectors.Read(terminalMarkup).Count==5,"Final edge marker adds no zero-width calculation section");
Near(SectionCalculation.Calculate(terminalMarkup,2,.001,RatingCalculationMethod.Manning,ProfileSectors.Read(terminalMarkup)).Discharge,
    SectionCalculation.Calculate(marked,2,.001,RatingCalculationMethod.Manning,ProfileSectors.Read(marked)).Discharge,"Edge classification does not move the measured bounds or change discharge");
var bankProfile=new Project{DefaultSlope=.001,Points=Enumerable.Range(0,7).Select(i=>new SurveyPoint{Label=(i+1).ToString(),Distance=i*10,Elevation=i is 0 or 6?5:0}).ToList()};
SectorMarkup.Mark(bankProfile,1,1,TerrainKind.Channel);
Check(bankProfile.Points[0].Sector!.Kind==TerrainKind.Floodplain&&bankProfile.Points.Skip(1).All(p=>p.Sector!.Kind==TerrainKind.Channel),"First bank automatically gives the prefix its floodplain classification");
bankProfile.Points[1].SectionStart!.RoughnessN=.04;bankProfile.Points[1].SectionStart!.Slope=.002;
SectorMarkup.Mark(bankProfile,4,4,TerrainKind.Channel);
Check(bankProfile.Points.Skip(1).Take(3).All(p=>p.Sector!.Kind==TerrainKind.Channel)&&bankProfile.Points.Skip(4).All(p=>p.Sector!.Kind==TerrainKind.Floodplain),"Second bank closes the channel and colors all following floodplain rows");
Check(bankProfile.Points[4].Sector!.RoughnessN==null&&bankProfile.Points[4].Sector!.Slope==null,"Automatic floodplain does not inherit channel-specific hydraulic parameters");
Check(bankProfile.Points[1].Sector!.RoughnessN==.04&&bankProfile.Points[1].Sector!.Slope==.002,"Closing a channel preserves its entered parameters");
SectorMarkup.Mark(bankProfile,6,6,TerrainKind.Floodplain);
foreach(var p in bankProfile.Points.Take(6).Where(p=>p.SectionStart!=null))p.SectionStart!.RoughnessN??=.06;
var bankParts=ProfileSectors.Read(bankProfile);
Check(bankParts.Select(s=>s.Kind).SequenceEqual(new[]{SectionKind.Floodplain,SectionKind.Channel,SectionKind.Floodplain})&&bankParts[1].Left==10&&bankParts[1].Right==40&&bankParts[^1].Right==60,"Both banks and a terminal marker derive complete positive-width sections");
Check(bankProfile.Points[^1].SectionStart==null&&bankProfile.Points[^1].BoundaryMark==PointBoundaryKind.Boundary&&ReferenceEquals(bankProfile.Points[^1].Sector,bankProfile.Points[4].Sector),"Final boundary shares the measured floodplain owner instead of a zero-width n field");
Check(ProfileSectors.Read(bankProfile).Count==3,"Terminal annotation adds no unmeasured outside interval");
Check(bankProfile.Points[1].SectorCaption=="▶ Урез"&&bankProfile.Points[4].SectorCaption=="▶ Урез"&&bankProfile.Points[^1].SectorCaption=="▶ Граница","Both bank rows retain the Water edge label and the end retains Boundary");
string closedOnce=JsonSerializer.Serialize(bankProfile);
SectorMarkup.Mark(bankProfile,4,4,TerrainKind.Channel);SectorMarkup.Mark(bankProfile,4,4,TerrainKind.Channel);
Check(JsonSerializer.Serialize(bankProfile)==closedOnce,"Repeated right water-edge assignment is idempotent instead of toggling the floodplain back to channel");
var banksJson=JsonSerializer.Serialize(bankProfile);
var bankCopy=JsonSerializer.Deserialize<Project>(banksJson)!;SectorMarkup.AttachRows(bankCopy);
Check(bankCopy.Points[^1].Sector!.Kind==TerrainKind.Floodplain&&ProfileSectors.Read(bankCopy)[1].Right==40,"Boundary ownership survives exact serialization and reopening");
var edgeBank=JsonSerializer.Deserialize<Project>(banksJson)!;edgeBank.Points[4].SectionStart=null;edgeBank.Points[^1].SectionStart=null;
SectorMarkup.Mark(edgeBank,6,6,TerrainKind.Channel);
Check(edgeBank.Points[^1].Sector!.Kind==TerrainKind.Floodplain&&ProfileSectors.Read(edgeBank).Count==2&&ProfileSectors.Read(edgeBank)[1].Right==60,"A second channel bank at the final point closes the measured channel there");
var rangedBank=JsonSerializer.Deserialize<Project>(banksJson)!;
SectorMarkup.Mark(rangedBank,1,5,TerrainKind.Channel);
Check(rangedBank.Points[5].Sector!.Kind==TerrainKind.Floodplain&&ProfileSectors.Read(rangedBank,false)[1].Right==50,"Explicit range places the right floodplain at its closing bank");
SectorMarkup.Mark(rangedBank,1,6,TerrainKind.Channel);
Check(rangedBank.Points[^1].Sector!.Kind==TerrainKind.Floodplain&&ProfileSectors.Read(rangedBank,false).Count==2,"Range reaching the final point retains its closing bank without a zero-width section");
var legacyBanks=JsonSerializer.Deserialize<Project>(banksJson)!;legacyBanks.Points[4].SectionStart=new(){Kind=TerrainKind.Channel,RoughnessN=.04};
SectorMarkup.Mark(legacyBanks,4,4,TerrainKind.Channel);
Check(legacyBanks.Points[4].SectionStart!.Kind==TerrainKind.Floodplain,"Repeating the closing bank also corrects a redundant channel marker from the previous version");
Near(legacyBanks.Points[4].SectionStart!.RoughnessN!.Value,.04,"Repairing an explicitly stored older edge preserves its entered parameter");
var oldEnd=JsonSerializer.Deserialize<Project>(banksJson)!;
foreach(var point in oldEnd.Points)point.BoundaryMark=null;
oldEnd.Points[4].SectionStart=new(){Kind=TerrainKind.Channel,RoughnessN=.04};
oldEnd.Points[^1].SectionStart=new(){Kind=TerrainKind.Floodplain,RoughnessN=.08,Slope=.003};
SectorMarkup.Mark(oldEnd,6,6,TerrainKind.Floodplain);
Check(oldEnd.Points.Skip(4).All(p=>p.Sector!.Kind==TerrainKind.Floodplain),"Assigning the final boundary completes the older duplicated channel pair all the way to the end");
Check(oldEnd.Points[4].SectorCaption=="▶ Урез"&&oldEnd.Points[^1].SectorCaption=="▶ Граница","Repair records explicit point roles for both the right edge and end boundary");
Near(oldEnd.Points[4].Sector!.RoughnessN!.Value,.08,"Previously entered end-boundary roughness transfers to the actual right floodplain");
Near(oldEnd.Points[4].Sector!.Slope!.Value,.003,"Previously entered end-boundary slope transfers without changing fractions");
oldEnd.Points[^1].Sector!.RoughnessN=.09;Near(ProfileSectors.Read(oldEnd)[^1].RoughnessN,.09,"Editing n at the final Boundary affects its complete right floodplain in calculation");
var oldEndParts=ProfileSectors.Read(oldEnd);
Check(oldEndParts.Count==3&&oldEndParts[1].Right==40&&oldEndParts[^1].Right==60,"Repaired older markers derive correct measured intervals");
var sameKindParts=JsonSerializer.Deserialize<Project>(banksJson)!;sameKindParts.Points[4].SectionStart=new(){Kind=TerrainKind.Channel,RoughnessN=.07};sameKindParts.Points[4].BoundaryMark=null;
string subdivisions=JsonSerializer.Serialize(sameKindParts);SectorMarkup.AttachRows(sameKindParts);ProfileSectors.Read(sameKindParts);
Check(JsonSerializer.Serialize(sameKindParts)==subdivisions,"Merely reading older same-kind roughness subdivisions never reinterprets them as water-edge pairs");
var selectedRange=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(marked))!;
SectorMarkup.Mark(selectedRange,2,4,TerrainKind.Floodplain);
Check(selectedRange.Points[2].SectionStart!.Kind==TerrainKind.Floodplain&&selectedRange.Points[3].SectionStart==null&&selectedRange.Points[4].SectionStart!.Kind==TerrainKind.Channel,"Selected interval ends at the last selected point and restores the following sector there");
marked.Points[2].Distance=21;Near(ProfileSectors.Read(marked)[1].Right,21,"Editing boundary distance moves both adjacent sectors automatically");
var legacyMarked=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(compound))!;
var legacySettings=new RatingData{Sections=Zones(.03,.04,.08),EnergySlope=.001,RoughnessN=.04,Points=generated};
string legacyRows=JsonSerializer.Serialize(legacySettings.Points);
double originalArea=Hydraulics.Calculate(legacyMarked).Area;
ProfileSectors.MigrateLegacy(legacyMarked,legacySettings);
Check(legacyMarked.Points.Count==compound.Points.Count+2&&legacyMarked.Points.Any(p=>p.Distance==3&&p.Label.Contains("интерп")),"Legacy boundaries between sampled points become explicit interpolation points");
Near(Hydraulics.Calculate(legacyMarked).Area,originalArea,"Legacy marker migration preserves piecewise-linear geometry");
Near(ProfileSectors.Read(legacyMarked)[0].RoughnessN,.03,"Legacy sector roughness transfers to its owning row");
Check(legacySettings.Sections.Count==0&&legacySettings.RoughnessN==null&&legacySettings.EnergySlope==null,"Legacy input copies are removed after migration to the profile");
Check(JsonSerializer.Serialize(legacySettings.Points)==legacyRows,"Migration preserves accepted Q(H) rows and evidence exactly");
string once=JsonSerializer.Serialize(legacyMarked);ProfileSectors.MigrateLegacy(legacyMarked,legacySettings);Check(JsonSerializer.Serialize(legacyMarked)==once,"Legacy migration is idempotent");
Near(RatingEngine.GenerateAutomatic(marked,1,double.NaN,double.NaN,RatingCalculationMethod.Manning)[1].Discharge,
    SectionCalculation.Calculate(marked,ProfileLevelRange.FromProfile(marked).Minimum+1,double.NaN,RatingCalculationMethod.Manning,ProfileSectors.Read(marked)).Discharge,
    "Public rating entry point derives row-owned sectors without duplicate parameter arguments");
var capacityProfile=new Project{Points=Enumerable.Range(0,42).Select(i=>new SurveyPoint{Distance=i,Elevation=i is 0 or 41?2:0}).ToList()};
var capacityParts=Enumerable.Range(0,41).Select(i=>new CalculationSection{Name="Участок "+i,Kind=SectionKind.Channel,Left=i,Right=i+1,RoughnessN=.04,Slope=.001}).ToArray();
Invalid(()=>RatingEngine.Generate(capacityProfile,0,1,1.0/999,.04,.001,RatingCalculationMethod.Manning,capacityParts),"Detailed stage/sector result budget is checked before allocation");
var widthData=new RatingData{Points=[new(){Level=101,Discharge=10,Width=4},new(){Level=102,Discharge=20,Width=6},new(){Level=104,Discharge=30,Width=10}]};
string widthBefore=JsonSerializer.Serialize(widthData);var widthScene=RatingDrawing.Build(widthData,"Река",(int)RatingQuantity.Width);
Check(widthScene.Entities.OfType<SceneText>().Any(t=>t.Text=="Ширина,"&&t.Layer=="FOOTER")&&widthScene.Entities.OfType<SceneText>().Any(t=>t.Text==HeightReference.LevelAxis),"Width view has its own quantity axis and H vertically");
var widthLine=widthScene.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE");
Near((widthLine.Points[2].X-widthLine.Points[0].X)/(widthLine.Points[1].X-widthLine.Points[0].X),3,"Width plot uses actual accepted B values");
Near((widthLine.Points[2].Y-widthLine.Points[0].Y)*widthData.LevelScale/1000,3,"Width plot retains nonuniform source levels");
widthData.Points[1].Width=null;var widthGap=RatingDrawing.Build(widthData,"Река",4);
Check(!widthGap.Entities.OfType<ScenePolyline>().Any(p=>p.Layer=="CURVE")&&widthGap.Entities.OfType<SceneLine>().Count(l=>l.Layer=="CURVE")==4,"Unknown width splits the line and retains isolated observations");
Check(widthGap.Notes.Any(n=>n.Contains("H=102")&&n.Contains("width=unknown")),"Width export retains unknown source values and evidence");
widthData.Points[1].Width=6;Check(JsonSerializer.Serialize(widthData)==widthBefore,"Building width curves preserves all source data");
Console.WriteLine($"PASS: {assertions} rating assertions (linked width curves, row-owned sectors, independent floodplain slopes in fractions, multiple channels, island inundation, legacy migration, automatic limits, prior formula references and export).");
