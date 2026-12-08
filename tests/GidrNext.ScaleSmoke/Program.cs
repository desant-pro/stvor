using System.Text.Json;
using GidrNext;
int assertions=0;
void Check(bool ok,string reason){assertions++;if(!ok)throw new Exception(reason);}
void Near(double a,double b,string reason)=>Check(Math.Abs(a-b)<1e-8,reason);
foreach(var (min,max) in new[]{(112.37,118.92),(-1.37,2.91),(0.00017,0.00089),(840.0,840.0)})
{
    var axis=AxisGrid.Create(min,max);Check(axis.Minimum<=min+1e-10&&axis.Maximum>=max-1e-10,"Tick bounds cover absolute values");
    Check(axis.Values.Count<=11&&axis.Values.Count>=3,"Tick count bounded and readable");
    foreach(var tick in axis.Values)Check(axis.Format(tick).Length>0,"Every grid tick is printable");
    for(int i=1;i<axis.Values.Count;i++)Near(axis.Values[i]-axis.Values[i-1],axis.Step,"Equal major grid intervals");
    Check(axis.Values.All(v=>v>=axis.Minimum-1e-10&&v<=axis.Maximum+1e-10),"Rounded ticks remain inside cropped axes");
    if(max>min){Near(axis.Minimum,min-(max-min)*.03,"Lower end has only a 3% margin");Near(axis.Maximum,max+(max-min)*.03,"Upper end has only a 3% margin");}
}
var points=new List<SurveyPoint>{new(){Distance=17.5,Elevation=117.8},new(){Distance=57.5,Elevation=112.37},new(){Distance=127.5,Elevation=118.92}};
var profile=new Project{Points=points,WaterLevel=117.43,Datum=0,PaperSize="A3"};
string original=JsonSerializer.Serialize(profile);var recommendation=ChartScale.Recommend(profile);
Check(original==JsonSerializer.Serialize(profile),"Computing a scale recommendation must not modify caller-selected data/settings");
ChartScale.Apply(profile);Check(profile.Datum>110&&profile.Datum<=112.37,"Drawing horizon is near the bed in absolute BS-77 heights, rather than zero");
Check(JsonSerializer.Serialize(profile.Points)==JsonSerializer.Serialize(points),"Scale selection does not transform or round source elevations");
var drawing=Drawing.Build(profile);
Check(drawing.Entities.OfType<SceneText>().Any(t=>t.Text==HeightReference.ElevationAxis),"Profile elevation axis explicitly uses BS-77");
Check(drawing.Entities.OfType<SceneText>().Any(t=>t.Layer=="WATER_LEVEL_TEXT"&&t.Text.Contains("117.43 м БС 77 г.")),"Water annotation uses absolute BS-77 elevation");
Check(drawing.Entities.OfType<SceneText>().Any(t=>t.Text=="Глубина, м"),"Depths remain metres without the absolute height-system label");
var bed=drawing.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="BED");
Check(bed.Points.Max(p=>p.X)-bed.Points.Min(p=>p.X)<=250+1e-8,"A3 profile horizontal plot fits the requested physical drawing field");
Check(bed.Points.Max(p=>p.Y)-bed.Points.Min(p=>p.Y)<=100+1e-8,"A3 profile vertical plot fits the requested physical drawing field");
Near((bed.Points[1].Y-bed.Points[0].Y)*profile.VerticalScale/1000,112.37-117.8,"CAD coordinates preserve source vertical differences");
var manual=JsonSerializer.Deserialize<Project>(original)!;
var manualScene=Drawing.Build(manual);
var manualAxes=manualScene.Entities.OfType<SceneLine>().Where(l=>l.Layer=="AXES").ToArray();
Check(manualAxes.Min(l=>l.Start.Y)*manual.VerticalScale/1000>110&&manualAxes.Max(l=>l.End.Y)*manual.VerticalScale/1000<122,"Manual datum at zero keeps the absolute elevation axis near the measured range, with room above terrain for the water label");
var noWaterManual=JsonSerializer.Deserialize<Project>(original)!;noWaterManual.WaterLevel=null;
var noWaterAxes=Drawing.Build(noWaterManual).Entities.OfType<SceneLine>().Where(l=>l.Layer=="AXES").ToArray();
Near((noWaterAxes.Max(l=>l.End.Y)-noWaterAxes.Min(l=>l.Start.Y))*noWaterManual.VerticalScale/1000,(118.92-112.37)*1.06,"Without water annotations the original cropped elevation range is preserved");
Check(manualScene.Entities.All(e=>e.Layer!="DATUM"),"Drawing horizon outside the graph does not create an outlying datum line");
foreach(double firstStation in new[]{0d,20.1,-19.9})
{
    var originProfile=new Project{WaterLevel=74,Datum=70,HorizontalScale=50,VerticalScale=100,
        Points=[new(){Distance=firstStation,Elevation=77},new(){Distance=firstStation+47.5,Elevation=71.5},new(){Distance=firstStation+101.4,Elevation=76}]};
    string beforeOrigin=JsonSerializer.Serialize(originProfile);
    foreach(bool automatic in new[]{false,true})
    {
        var rendered=JsonSerializer.Deserialize<Project>(beforeOrigin)!;if(automatic)ChartScale.Apply(rendered);
        var originScene=Drawing.Build(rendered);
        var yAxis=originScene.Entities.OfType<SceneLine>().Single(l=>l.Layer=="AXES"&&l.Start.X==l.End.X);
        var startPoint=originScene.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="BED").Points[0];
        Near(startPoint.X-yAxis.Start.X,firstStation*1000/rendered.HorizontalScale,"Y axis represents true zero rather than a padded or rebased first station at either scale");
        Check(originScene.Entities.OfType<SceneLine>().Where(l=>l.Layer=="GRID").All(l=>l.Start.X>=0&&l.End.X>=0),"Grid stays inside the drawing field; negative observations remain on the left of Y");
        if(firstStation==0)
            Check(originScene.Entities.OfType<SceneText>().Any(t=>t.Layer=="ANNOTATION"&&t.Text=="0"&&Math.Abs(t.Position.X+2-yAxis.Start.X)<1e-10),"Zero distance label is aligned with the Y axis");
        var dxfLines=DxfExport.ToDxf(originScene).Split('\n');var exportedAxes=new List<Dictionary<int,string>>();
        for(int i=0;i+1<dxfLines.Length;i+=2)
        {
            if(dxfLines[i]!="0"||dxfLines[i+1]!="LINE")continue;
            var entity=new Dictionary<int,string>();
            for(int j=i+2;j+1<dxfLines.Length&&dxfLines[j]!="0";j+=2)entity[int.Parse(dxfLines[j],System.Globalization.CultureInfo.InvariantCulture)]=dxfLines[j+1];
            if(entity.GetValueOrDefault(8)=="AXES")exportedAxes.Add(entity);
        }
        var exportedY=exportedAxes.Single(a=>a[10]==a[11]);
        Near(double.Parse(exportedY[10],System.Globalization.CultureInfo.InvariantCulture),yAxis.Start.X,"Exported DXF LINE places the Y axis at true zero too");
        Check(JsonSerializer.Serialize(rendered.Points)==JsonSerializer.Serialize(originProfile.Points),"Axis placement preserves entered station and elevation values");
    }
    Check(JsonSerializer.Serialize(originProfile)==beforeOrigin,"Drawing and DXF preserve the source profile");
}
foreach(var panel in new[]{Drawing.Build(new Project{Kind="Curve",Datum=0,Points=new(){new(){Distance=245.3,Elevation=112.37},new(){Distance=247.8,Elevation=118.92}}}),Drawing.Build(new Project{Kind="Curve",Points=new(){new(){Distance=7,Elevation=112.37},new(){Distance=7,Elevation=118.92}}})})
{
    var axes=panel.Entities.OfType<SceneLine>().Where(l=>l.Layer=="AXES").ToArray();
    var curve=panel.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE");
    Check(curve.Points.All(p=>p.X>=axes[0].Start.X&&p.X<axes[0].End.X&&p.Y>axes[1].Start.Y&&p.Y<axes[1].End.Y),"Horizontal range includes zero and measured points, while absolute vertical range retains its small margin");
}
foreach(var (lo,hi) in new[]{(0d,10d),(5d,10d),(-5d,10d),(-10d,-5d),(0d,0d),(7d,7d)})
{
    var horizontal=AxisGrid.Horizontal(lo,hi);
    Check(horizontal.Minimum<=Math.Min(0,lo)&&horizontal.Maximum>=Math.Max(0,hi)&&horizontal.Span>0,"Horizontal range covers zero and every input, including constant and negative X");
    Check(horizontal.Values.Contains(0)&&horizontal.Values.All(v=>v>=horizontal.Minimum&&v<=horizontal.Maximum),"Zero tick exists and all horizontal ticks remain inside the field");
    if(lo>=0)Near(horizontal.Minimum,0,"Nonnegative horizontal data have no fictitious interval left of zero");
    if(hi<=0&&lo<0)Near(horizontal.Maximum,0,"Entirely negative data terminate at their true zero axis");
}
foreach(string kind in new[]{"Curve","Profile"})
foreach(double left in new[]{0d,7d,-7d})
{
    var generic=new Project{Kind=kind,XAxisTitle="X",YAxisTitle="Y",HorizontalScale=50,Points=[new(){Distance=left,Elevation=2},new(){Distance=left+20,Elevation=7}]};
    var genericScene=Drawing.Build(generic);var axis=genericScene.Entities.OfType<SceneLine>().Single(l=>l.Layer=="AXES"&&l.Start.X==l.End.X);
    var first=genericScene.Entities.OfType<ScenePolyline>().Single(p=>p.Layer==(kind=="Profile"?"BED":"CURVE")).Points[0];
    Near(first.X-axis.Start.X,left*20,"Profile and arbitrary/longitudinal/velocity graphs share true X=0 and physical units");
}
foreach(string quantity in new[]{"Расход Q, м³/с","Площадь ω, м²","Скорость Vср, м/с","Ширина B, м"})
foreach(bool startsAtZero in new[]{false,true})
{
    double left=startsAtZero?0:3;
    var hydraulic=new Project{Kind="Curve",XAxisTitle=quantity,YAxisTitle=HeightReference.LevelAxis,HorizontalScale=50,VerticalScale=100,Datum=100,
        Points=[new(){Distance=left,Elevation=101},new(){Distance=10,Elevation=103}]};
    var hydraulicScene=Drawing.Build(hydraulic);
    var axis=hydraulicScene.Entities.OfType<SceneLine>().Single(l=>l.Layer=="AXES"&&l.Start.X==l.End.X&&Math.Abs(l.End.Y-l.Start.Y)>2);
    Near(hydraulicScene.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE").Points[0].X-axis.Start.X,left*20,"Each hydraulic quantity is measured from its true zero Y axis");
    Check(hydraulicScene.Entities.OfType<SceneText>().Any(t=>t.Layer=="FOOTER"&&t.Text=="0"&&Math.Abs(t.Position.X+1.5-axis.Start.X)<1e-10),"Every hydraulic footer aligns its zero with Y even when measured values start above zero");
}
var data=new RatingData{Title="Контроль БС-77",AutomaticScale=true,Points=new(){new(){Level=112.37,Discharge=0,Area=0},new(){Level=115.18,Discharge=125.8,Area=156.2},new(){Level=118.92,Discharge=286.7,Area=310.4}}};
string measured=JsonSerializer.Serialize(data.Points);RatingDrawing.AutoFit(data);
var curves=RatingDrawing.Build(data,"Контрольный створ");
Check(curves.Entities.OfType<SceneText>().Count(t=>t.Text==HeightReference.LevelAxis)==3,"All three rating axes explicitly use BS-77");
Check(curves.Bounds.Width<=380&&curves.Bounds.Height<=257,"Combined three-curve A3 drawing fits the usable sheet on representative BS-77 data");
Check(JsonSerializer.Serialize(data.Points)==measured,"Autoscale leaves original H,Q,area and unknown values unchanged");
Check(curves.Entities.OfType<ScenePolyline>().Count(p=>p.Layer=="CURVE")==3,"A dry starting row does not remove the available speed curve");
data.PaperSize="A4";RatingDrawing.AutoFit(data,1);var single=RatingDrawing.Build(data,"Контрольный створ",1);
Check(single.Bounds.Width<=257&&single.Bounds.Height<=170,"Individual A4 chart fits the usable landscape sheet on representative data");
var legacy=JsonSerializer.Deserialize<Project>("{\"HorizontalScale\":750,\"VerticalScale\":125,\"Datum\":103.123456789}")!;
Check(legacy.AutomaticScale==null&&legacy.HorizontalScale==750&&legacy.VerticalScale==125&&legacy.Datum==103.123456789,"Old project settings remain manual and exact until automatic scale is requested");
Check(HeightReference.AxisLabel("Уровень H, м")==HeightReference.LevelAxis&&HeightReference.AxisLabel("Моя ось")=="Моя ось","Built-in legacy titles gain BS-77 while custom axis titles are preserved");
var oldCurve=new Project{Kind="Curve",XAxisTitle="Отметка уровня воды H, м БС-77",YAxisTitle="Расход Q, м³/с",HorizontalScale=50,VerticalScale=500,Datum=0,
    Points=[new(){Distance=101.123456789,Elevation=12.3456789,Label="А"},new(){Distance=102.75,Elevation=8.5,Label="Б"}]};
var oldCurveJson=JsonSerializer.Serialize(oldCurve);var oriented=HydraulicCharts.Orient(oldCurve);
Check(JsonSerializer.Serialize(oldCurve)==oldCurveJson,"Legacy axis migration never mutates the supplied source object");
Check(oriented.Points[0].Distance==12.3456789&&oriented.Points[0].Elevation==101.123456789&&oriented.Points[1].Distance==8.5&&oriented.Points[1].Elevation==102.75,"Axis swap retains exact pairs, row order and a falling quantity");
Check(oriented.HorizontalScale==500&&oriented.VerticalScale==50&&oriented.Points[0].Label=="А","Migration transposes the physical scales and retains observation labels");
Check(oriented.YAxisTitle==HeightReference.LevelAxis&&oriented.XAxisTitle=="Расход Q, м³/с","Legacy H is placed on Y with the requested height-system caption");
Check(ReferenceEquals(HydraulicCharts.Orient(oriented),oriented),"Migrated charts are not transposed again on reopen");
var swappedDrawing=Drawing.Build(oldCurve).Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE");
Near(swappedDrawing.Points[1].Y-swappedDrawing.Points[0].Y,(102.75-101.123456789)*1000/50,"Drawing old standalone charts also places true stage differences on Y");
var custom=JsonSerializer.Deserialize<Project>(oldCurveJson)!;custom.XAxisTitle="Моя ось";
Check(ReferenceEquals(HydraulicCharts.Orient(custom),custom),"Custom X/Y axes are not inferred from chart position");
Check(DxfExport.ToDxf(curves).Contains("\\U+0411\\U+0421 77"),"DXF carries BS-77 labels as Unicode text");
if(args.Length>0){Directory.CreateDirectory(args[0]);DxfExport.Save(profile,Path.Combine(args[0],"profile-bs77.dxf"));DxfExport.Save(curves,Path.Combine(args[0],"rating-bs77.dxf"));}
Console.WriteLine($"PASS: {assertions} BS-77 and autoscale assertions. Physical field/sheet checks cover representative A3 combined and A4 individual charts; no AutoCAD plot verification.");
