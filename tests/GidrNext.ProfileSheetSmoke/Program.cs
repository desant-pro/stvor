using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GidrNext;
using Drawing=GidrNext.Drawing;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        int checks=0;
        void Check(bool condition,string message){checks++;if(!condition)throw new Exception(message);}
        void Near(double actual,double expected,string message)=>Check(Math.Abs(actual-expected)<1e-9,message+$": {actual:R} != {expected:R}");
        object? Call(object o,string name,params object[] args)=>o.GetType().GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(o,args);
        T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(o)!;
        IEnumerable<T> Visuals<T>(DependencyObject o) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++){var c=VisualTreeHelper.GetChild(o,i);if(c is T t)yield return t;foreach(var child in Visuals<T>(c))yield return child;}
        }
        void Render(FrameworkElement element,string file,int width=1400,int height=900)
        {
            element.Measure(new(width,height));element.Arrange(new(0,0,width,height));element.UpdateLayout();
            var b=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);b.Render(element);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(b));using var stream=File.Create(file);encoder.Save(stream);
        }
        var app=new App();app.InitializeComponent();app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        string output=Path.GetFullPath("analysis/profile-sheet-"+typeof(Project).Assembly.GetName().Version!.ToString(3));Directory.CreateDirectory(output);
        var p=new Project{WaterLevel=2,Datum=0,HorizontalScale=50,VerticalScale=25,Points=[new(){Distance=0,Elevation=3,SectionStart=new(){Kind=TerrainKind.Channel,RoughnessN=.04}},new(){Distance=2,Elevation=1},new(){Distance=8,Elevation=1},new(){Distance=10,Elevation=3}],DefaultSlope=.00024};
        var legacy=Drawing.Build(p);
        Check(legacy.Entities.Any(e=>e.Layer=="TABLE")&&!legacy.Entities.Any(e=>e.Layer=="PROFILE_FOOTER"),"Legacy layout is preserved until configured");
        p.ProfileSheet=new(){Rows=Enum.GetValues<ProfileFooterRow>().ToList(),Situations=[new(){From=0,To=5,Text="Лес"},new(){From=5,To=10,Text="Русло"}]};
        var rating=new RatingData{Points=[new(){Level=1,Discharge=0},new(){Level=3,Discharge=100}],DesignDischarges=new(){Q1=100,Q2=75,Q3=50,Q5=25,Q10=0}};
        string original=JsonSerializer.Serialize(rating);
        var sections=ProfileSheetDrawing.Sections(p,rating,2);
        Near(sections.Single().Area!.Value,7,"Trapezoid clipped area");Near(sections.Single().Width!.Value,8,"Wetted width");Near(sections.Single().MeanDepth!.Value,7.0/8,"Mean depth");
        double velocity=Math.Pow(7/(6+2*Math.Sqrt(2)),2.0/3)*Math.Sqrt(.00024)/.04;
        Near(sections.Single().Velocity!.Value,velocity,"Manning speed at exact requested level");Near(sections.Single().Discharge!.Value,7*velocity,"Discharge");
        var expected=SectionCalculation.Calculate(p,2,.00024,RatingCalculationMethod.Manning,ProfileSectors.Read(p));
        Near(sections.Single().Discharge!.Value,expected.Discharge,"Footer uses same hydraulic expression as Q(H)");
        var scene=Drawing.Build(p,ratings:rating);
        Check(scene.Entities.OfType<SceneText>().Count(t=>t.Layer=="DESIGN_WATER_TEXT")==5,"All five valid probabilities are labelled");
        Check(scene.Entities.OfType<SceneText>().Any(t=>t.Text=="0.00024"),"Small slope is not rounded to zero");
        Check(scene.Entities.OfType<SceneText>().Any(t=>t.Text=="Лес")&&scene.Entities.OfType<SceneText>().Any(t=>t.Text=="Русло"),"Manual situation intervals appear");
        Check(!scene.Entities.Any(e=>e.Layer=="TABLE"),"Fixed point schedule can be hidden");
        Check(JsonSerializer.Serialize(rating)==original&&p.WaterLevel==2,"Drawing preserves accepted data and measured water");
        var withoutWater=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(p))!;withoutWater.WaterLevel=null;
        var withoutWaterScene=Drawing.Build(withoutWater,ratings:rating);
        Check(withoutWaterScene.Entities.OfType<SceneText>().Count(t=>t.Layer=="DESIGN_WATER_TEXT")==5,"Calculated design stages remain visible without entered current water");
        Check(!withoutWaterScene.Entities.Any(e=>e.Layer.StartsWith("WATER")),"Design water stack does not invent an additional measured water level");
        Check(ProfileSheetDrawing.Sections(withoutWater,rating,withoutWater.WaterLevel).All(s=>s.Area==null&&s.Width==null&&s.Discharge==null),"Current-level footer keeps hydraulic values unknown without water");
        withoutWater.ProfileSheet!.FooterProbability=3;
        Check(Drawing.Build(withoutWater,ratings:rating).Entities.OfType<SceneText>().Any(t=>t.Text.Contains("Подвал: УВВ 3%")&&t.Text.Contains("H = 2.00 ")),"A design-stage footer works independently of optional current water");
        withoutWater.ProfileSheet=null;withoutWater.Points.ForEach(pt=>pt.Elevation-=100);ChartScale.Apply(withoutWater);
        Check(ChartScale.Recommend(withoutWater).Vertical<100,"Negative-elevation profile scale does not include an absent zero stage");
        bool unknownRejected=false;try{Hydraulics.Calculate(withoutWater);}catch(ValidationException){unknownRejected=true;}
        Check(unknownRejected,"Missing water cannot yield invented zero hydraulic metrics");
        var levels=ProfileSheetDrawing.Levels(p,rating);Near(levels.Single(l=>l.Probability==3).Level,2,"3% inverse interpolation");
        rating.DesignDischarges!.Q3=70;Near(ProfileSheetDrawing.Levels(p,rating).Single(l=>l.Probability==3).Level,2.4,"Changing input recomputes level");
        rating.DesignDischarges.Q3=500;Check(ProfileSheetDrawing.Levels(p,rating).All(l=>l.Probability!=3),"Out-of-range level is omitted without extrapolation");
        rating.Points=[new(){Level=1,Discharge=0},new(){Level=2,Discharge=100},new(){Level=3,Discharge=0}];rating.DesignDischarges.Q3=50;
        Check(ProfileSheetDrawing.DesignLevel(rating,3)==null,"Ambiguous inverse is omitted");
        rating.Points=[new(){Level=1,Discharge=100},new(){Level=3,Discharge=100}];rating.DesignDischarges.Q3=100;
        Check(ProfileSheetDrawing.DesignLevel(rating,3)==null,"Plateau does not invent a level");
        rating.Points=[new(){Level=1,Discharge=0},new(){Level=3,Discharge=100}];rating.DesignDischarges.Q3=50;
        p.ProfileSheet.FooterProbability=3;var high=Drawing.Build(p,ratings:rating);
        Check(high.Entities.OfType<SceneText>().Any(t=>t.Text.Contains("Подвал: УВВ 3%")&&t.Text.Contains("H = 2.00 ")),"Footer level is selected independently of measured water");
        p.Points[0].SectionStart!.RoughnessN=null;
        var unknown=ProfileSheetDrawing.Sections(p,rating,2).Single();Near(unknown.Area!.Value,7,"Geometry available without roughness");Check(unknown.Discharge==null&&unknown.Velocity==null,"Missing n does not become zero or guessed Q");
        Check(ProfileSheetDrawing.Sections(p,rating,4).Single().Area==null,"Level above surveyed banks has unknown full geometry");
        Check(ProfileSheetDrawing.Sections(p,rating,null).Single().Area==null,"Unavailable design level does not fall back to measured level");
        p.Points[0].SectionStart!.RoughnessN=.04;
        var doc=new WorkspaceFile{Charts=new(){{0,p}},Ratings=rating};string wire=WorkspaceFiles.Serialize(doc);
        Check(JsonDocument.Parse(wire).RootElement.GetProperty("Version").GetInt32()==6&&doc.Version==1,"Envelope v6 advertises new metadata without mutating state");
        string file=Path.Combine(output,"example.gidro");WorkspaceFiles.Save(file,doc);var reopened=WorkspaceFiles.Load(file);
        Check(reopened.Charts[0].ProfileSheet!.Situations[1].Text=="Русло"&&reopened.Charts[0].ProfileSheet!.FooterProbability==3,"Rows, selected level and manual situation persist");
        var invalid=new ProfileSheetOptions{Situations=[new(){From=0,To=5},new(){From=4,To=6}]};
        try{invalid.Validate();throw new Exception("Overlaps accepted");}catch(ValidationException){checks++;}
        var main=new MainWindow();main.Show();var workspace=Field<WorkspaceFile>(main,"workspace");workspace.Charts[0]=p;workspace.Ratings=rating;Call(main,"SetCurrent",0);Call(main,"RefreshDrawing");
        Check(((Button)main.FindName("ProfileSheetButton")).Visibility==Visibility.Visible,"Profile exposes settings button");
        app.Dispatcher.BeginInvoke(new Action(()=>
        {
            var dialog=app.Windows.OfType<ProfileSheetWindow>().Single();dialog.UpdateLayout();
            Check(Visuals<CheckBox>(dialog).Count(c=>AutomationProperties.GetAutomationId(c).StartsWith("FooterRow"))==13,"Every footer row has a checkbox");
            var width=Visuals<CheckBox>(dialog).Single(c=>AutomationProperties.GetAutomationId(c)=="FooterRowWidth");width.IsChecked=false;
            var three=Visuals<CheckBox>(dialog).Single(c=>AutomationProperties.GetAutomationId(c)=="DesignWater3");three.IsChecked=false;
            Render(dialog,Path.Combine(output,"settings.png"),(int)dialog.ActualWidth,(int)dialog.ActualHeight);
            Visuals<Button>(dialog).Single(b=>AutomationProperties.GetAutomationId(b)=="ApplyProfileSheet").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }),DispatcherPriority.ApplicationIdle);
        Call(main,"OpenProfileSheet",main,new RoutedEventArgs());
        Check(!p.ProfileSheet.Rows.Contains(ProfileFooterRow.Width)&&!p.ProfileSheet.Probabilities.Contains(3),"Checkbox changes apply to profile");
        var preview=(DrawingPreview)main.FindName("Preview");Check(preview.Scene!.Entities.OfType<SceneText>().All(t=>t.Text!=ProfileSheetDrawing.Title(ProfileFooterRow.Width)),"Unselected row is removed from scene");
        var exported= (DrawingScene)Call(main,"BuildCurrentScene")!;
        Check(JsonSerializer.Serialize(preview.Scene)==JsonSerializer.Serialize(exported),"Preview and export use identical configured scene");
        var undo=Field<Stack<string>>(main,"undo");Check(undo.Count>0,"Applying settings records an undo snapshot");
        var snapshot=JsonSerializer.Deserialize<EditorSnapshot>(undo.Peek())!;Check(snapshot.Chart.ProfileSheet!.Rows.Contains(ProfileFooterRow.Width),"Undo retains previous footer selection");
        string unchanged=JsonSerializer.Serialize(p.ProfileSheet);
        app.Dispatcher.BeginInvoke(new Action(()=>{app.Windows.OfType<ProfileSheetWindow>().Single().Close();}),DispatcherPriority.ApplicationIdle);
        Call(main,"OpenProfileSheet",main,new RoutedEventArgs());Check(JsonSerializer.Serialize(p.ProfileSheet)==unchanged,"Cancel preserves profile options");
        var drawing=new Project{Title="Поперечный профиль — пример подвала",River="Демонстрационный створ",WaterLevel=28.13,Datum=24,HorizontalScale=2400,VerticalScale=100,DefaultSlope=.00024,
            Points=new[]{(0d,33.3),(50d,31d),(243d,30.5),(250d,28d),(260d,25.5),(274.6,28d),(300d,30d),(497.6,29.5),(504.3,28d),(510d,30d),(560d,30.4),(600d,32d)}.Select(v=>new SurveyPoint{Distance=v.Item1,Elevation=v.Item2}).ToList(),ProfileSheet=new(){Rows=Enum.GetValues<ProfileFooterRow>().Where(r=>r!=ProfileFooterRow.Depth).ToList(),FooterProbability=1,Situations=[new(){From=0,To=243,Text="Лес: лиственница, ель, берёза (H=20 м)"},new(){From=243,To=274.6,Text="Русло"},new(){From=274.6,To=497.6,Text="Лес: берёза, кедр"},new(){From=497.6,To=504.3,Text="Протока"},new(){From=504.3,To=600,Text="Лес"}]}};
        foreach(var (i,n,kind) in new[]{(0,.2,TerrainKind.Floodplain),(2,.08,TerrainKind.Channel),(5,.2,TerrainKind.Floodplain),(7,.1,TerrainKind.Channel),(8,.14,TerrainKind.Floodplain)})drawing.Points[i].SectionStart=new(){Kind=kind,RoughnessN=n};
        var demoRating=new RatingData{Points=[new(){Level=30,Discharge=100},new(){Level=32,Discharge=1000}],DesignDischarges=new(){Q1=725.5,Q2=640,Q3=568,Q5=505,Q10=450}};
        var drawingScene=Drawing.Build(drawing,ratings:demoRating);
        var bed=drawingScene.Entities.OfType<ScenePolyline>().Single(e=>e.Layer=="BED");
        var measuredLabel=drawingScene.Entities.OfType<SceneText>().Single(t=>t.Layer=="WATER_LEVEL_TEXT");
        var designLabels=drawingScene.Entities.OfType<SceneText>().Where(t=>t.Layer=="DESIGN_WATER_TEXT").ToArray();
        Check(designLabels.Length==5&&measuredLabel.RightAligned&&designLabels.All(t=>t.RightAligned&&t.Position.X==measuredLabel.Position.X),"Measured and all five design water labels share a right-aligned stack left of one leader");
        Check(measuredLabel.Position.Y<designLabels.Min(t=>t.Position.Y),"Lower measured water is labelled below the design levels in the shared stack");
        Check(!drawingScene.Entities.OfType<ScenePolyline>().Any(t=>t.Layer=="WATER_LEVEL"),"Shared stack replaces the separate raised measured-water callout");
        double leftEdge=bed.Points.Min(v=>v.X),rightEdge=bed.Points.Max(v=>v.X);
        var plotAxes=drawingScene.Entities.OfType<SceneLine>().Where(e=>e.Layer=="AXES").ToArray();
        double bottomEdge=plotAxes.Min(v=>Math.Min(v.Start.Y,v.End.Y)),topEdge=plotAxes.Max(v=>Math.Max(v.Start.Y,v.End.Y));
        foreach(var boundary in drawingScene.Entities.OfType<SceneLine>().Where(l=>l.Layer=="MORPH_SECTORS"))
        {
            var ground=bed.Points.Single(v=>Math.Abs(v.X-boundary.End.X)<1e-9);
            Near(boundary.End.Y,ground.Y,"Sector boundary stops exactly at the terrain contour");
            Near(boundary.Start.Y,bottomEdge,"Sector boundary starts at the lower plot axis");
        }
        foreach(var t in drawingScene.Entities.OfType<SceneText>().Where(t=>t.Layer=="DESIGN_WATER_TEXT"))
        {
            double textLeft=t.Position.X-(t.RightAligned?t.Text.Length*t.Height*.65:0),textRight=t.Position.X+(t.RightAligned?0:t.Text.Length*t.Height*.65);
            Check(textLeft>=leftEdge&&textRight<=rightEdge&&t.Position.Y>=bottomEdge&&t.Position.Y+t.Height*1.3<=topEdge,"Every design label stays inside the morphostvor");
            var shelf=drawingScene.Entities.OfType<SceneLine>().Single(l=>l.Layer=="DESIGN_WATER"&&Math.Abs(l.Start.Y-(t.Position.Y-1))<1e-9&&l.Start.Y==l.End.Y);
            double pointerX=t.RightAligned?shelf.End.X:shelf.Start.X;
            Near(Math.Abs(t.Position.X-pointerX),2,"Text edge is anchored 2 mm from its vertical leader");
        }
        foreach(var l in drawingScene.Entities.OfType<SceneLine>().Where(l=>l.Layer=="DESIGN_WATER"))
            Check(new[]{l.Start,l.End}.All(v=>v.X>=leftEdge&&v.X<=rightEdge&&v.Y>=bottomEdge&&v.Y<=topEdge),"All water leaders stay inside the morphostvor");
        Render(new DrawingPreview{Scene=drawingScene},Path.Combine(output,"profile.png"),1600,1000);
        DxfExport.Save(drawingScene,Path.Combine(output,"profile.dxf"));WorkspaceFiles.Save(Path.Combine(output,"Подвал-и-УВВ.gidro"),new(){Charts=new(){{0,drawing}},Ratings=demoRating});
        var velocitySheet = EpureDrawing.Build(new()
        {
            Profile = drawing,
            Observations = [new() { Station = 250, DepthFraction = .6, Velocity = .4 },
                            new() { Station = 260, DepthFraction = .6, Velocity = .8 }]
        }, ratings: demoRating);
        Check(velocitySheet.Entities.OfType<SceneText>().Any(t => t.Layer == "WATER_LEVEL_TEXT" && t.Text.StartsWith("УВ 28.13 ")),
            "Velocity sheet shows the measured water level");
        Check(!velocitySheet.Entities.Any(e => e.Layer is "DESIGN_WATER" or "DESIGN_WATER_TEXT" or "PROFILE_FOOTER"),
            "Velocity sheet excludes design levels and the profile footer");
        string velocityDxf = DxfExport.ToDxf(velocitySheet);
        Check(velocityDxf.Contains("\n8\nWATER_LEVEL_TEXT\n")
            && !velocityDxf.Contains("\n8\nDESIGN_WATER") && !velocityDxf.Contains("\n8\nPROFILE_FOOTER"),
            "Velocity DXF exports the measured water label without design levels or the profile footer");
        foreach(var text in drawingScene.Entities.OfType<SceneText>())Check(double.IsFinite(text.Position.X)&&double.IsFinite(text.Position.Y),"Finite drawing coordinates");
        string dxf=File.ReadAllText(Path.Combine(output,"profile.dxf"));Check(dxf.Contains("DESIGN_WATER")&&dxf.Contains("PROFILE_FOOTER"),"DXF contains editable footer and water layers");
        Check(drawingScene.Entities.OfType<SceneText>().Where(t=>t.Layer=="DESIGN_WATER_TEXT").All(t=>t.RightAligned),"Left-side labels are aligned by their edge nearest the leader");
        Check(dxf.Split("72\n2\n").Length-1==6,"DXF retains right alignment for the five design labels and measured water");
        // A narrow, deep channel reproduces labels falling below high banks.
        var valley=new Project{Title="Узкое русло",WaterLevel=36.08,Datum=35,HorizontalScale=500,VerticalScale=20,
            Points=[new(){Distance=0,Elevation=37.4},new(){Distance=63.5,Elevation=36.08},new(){Distance=64,Elevation=35.73},new(){Distance=64.5,Elevation=36.08},new(){Distance=125,Elevation=37.3}]};
        var valleyRating=new RatingData{Points=[new(){Level=35.73,Discharge=0},new(){Level=36.9,Discharge=2}],DesignDischarges=new(){Q1=1.02,Q2=.94,Q3=.86,Q5=.79,Q10=.68}};
        void CheckWaterLayout(Project source,RatingData sourceRating,string prefix)
        {
            string before=JsonSerializer.Serialize(source),beforeRatings=JsonSerializer.Serialize(sourceRating);
            var full=Drawing.Build(source,ratings:sourceRating);
            var contour=full.Entities.OfType<ScenePolyline>().Single(e=>e.Layer=="BED");
            var labels=full.Entities.OfType<SceneText>().Where(t=>t.Layer is "DESIGN_WATER_TEXT" or "WATER_LEVEL_TEXT").ToArray();
            Check(labels.Length==6&&labels.Count(t=>t.Layer=="DESIGN_WATER_TEXT")==5,prefix+": measured and all five design levels without footer configuration");
            Check(labels.All(t=>t.Position.Y>contour.Points.Max(p=>p.Y)+6),prefix+": every label clears the highest terrain point");
            double center=(64-SourceStart(source))*1000/source.HorizontalScale;
            var measured=labels.Single(t=>t.Layer=="WATER_LEVEL_TEXT");Near(measured.Position.X+2,center,prefix+": shared leader centered between measured shorelines");
            double waterY=(source.WaterLevel!.Value-source.Datum)*1000/source.VerticalScale;
            var arrows=full.Entities.OfType<SceneLine>().Where(l=>l.Layer=="DESIGN_WATER"&&l.Start.X!=l.End.X&&l.Start.Y!=l.End.Y).ToArray();
            Check(arrows.Length==2&&arrows.All(l=>Math.Abs(l.End.X-center)<1e-9&&Math.Abs(l.End.Y-waterY)<1e-9),prefix+": both arrow arms end at the middle of current water");
            var plain=Drawing.Build(source);
            var singleLeader=plain.Entities.OfType<ScenePolyline>().First(l=>l.Layer=="WATER_LEVEL");
            Near(singleLeader.Points[0].X,center,prefix+": standalone water has the same centered anchor");
            Check(singleLeader.Points[1].Y>=contour.Points.Max(p=>p.Y)+8,prefix+": standalone shelf clears all terrain");
            foreach(bool sheet in new[]{true,false})
            {
                var view=new DrawingPreview{Scene=full,SheetMode=sheet,SourcePoints=source.Points,WaterLevel=source.WaterLevel,Caption=source.Title};
                Render(view,Path.Combine(output,prefix+(sheet?"-sheet.png":"-working.png")),1600,1050);
            }
            string exportedDxf=DxfExport.ToDxf(full);
            var groups=exportedDxf.Split('\n');int designTexts=0;
            for(int i=0;i+1<groups.Length;i+=2)if(groups[i]=="0"&&groups[i+1]=="TEXT")
            {
                for(int j=i+2;j+1<groups.Length&&groups[j]!="0";j+=2)
                    if(groups[j]=="8"&&groups[j+1]=="DESIGN_WATER_TEXT")designTexts++;
            }
            Check(designTexts==5,prefix+": all five design labels exported as native DXF text");
            DxfExport.Save(full,Path.Combine(output,prefix+".dxf"));
            Check(JsonSerializer.Serialize(source)==before&&JsonSerializer.Serialize(sourceRating)==beforeRatings,prefix+": building and export preserve project and accepted ratings");
            var noDesign=JsonSerializer.Deserialize<Project>(before)!;noDesign.ProfileSheet=new(){Rows=[],Probabilities=[]};
            Check(!Drawing.Build(noDesign,ratings:sourceRating).Entities.Any(e=>e.Layer=="DESIGN_WATER_TEXT"),prefix+": explicit deselection of all design levels is respected");
            var noMeasured=JsonSerializer.Deserialize<Project>(before)!;noMeasured.WaterLevel=null;
            Check(Drawing.Build(noMeasured,ratings:sourceRating).Entities.OfType<SceneText>().Count(t=>t.Layer=="DESIGN_WATER_TEXT")==5,prefix+": design levels remain without current water");
        }
        double SourceStart(Project source)=>AxisGrid.Horizontal(source.Points[0].Distance,source.Points[^1].Distance).Minimum;
        CheckWaterLayout(valley,valleyRating,"narrow-channel");
        foreach(string input in args)
        {
            var inputBytes=File.ReadAllBytes(input);var loaded=WorkspaceFiles.Load(input);
            CheckWaterLayout(loaded.Charts[0],loaded.Ratings,"supplied-project");
            Check(File.ReadAllBytes(input).SequenceEqual(inputBytes),"Supplied file remains unchanged");
            var host=new MainWindow();host.Show();Call(host,"LoadWorkspace",input);
            var actual=(DrawingPreview)host.FindName("Preview");
            Check(actual.Scene!.Entities.Count(e=>e.Layer=="DESIGN_WATER_TEXT")==5,"Main window displays supplied project's five design levels");
            Check(JsonSerializer.Serialize(actual.Scene)==JsonSerializer.Serialize(Call(host,"BuildCurrentScene")),"Main preview and exported scene include identical water geometry");
            host.Hide();
        }
        Console.WriteLine($"PASS: {checks} profile sheet assertions. Artifacts: {output}");
        app.Shutdown();
    }
}
