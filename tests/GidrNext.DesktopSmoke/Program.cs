using System.Globalization;
using System.IO;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using GidrNext;
internal static class Program
{
 [STAThread]
 static void Main(string[] args)
 {
  var assertions=0;
  void Check(bool value,string message){assertions++;if(!value)throw new Exception(message);}
  void Near(double value,double expected,string message)=>Check(Math.Abs(value-expected)<1e-10,$"{message}: {value:R} != {expected:R}");
  object? Call(object obj,string name,params object[] parameters)=>obj.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(obj,parameters);
  T Field<T>(object obj,string name)=>(T)obj.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(obj)!;
  IEnumerable<T> Visuals<T>(DependencyObject node) where T:DependencyObject
  {
   for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);i++)
   {var child=System.Windows.Media.VisualTreeHelper.GetChild(node,i);if(child is T match)yield return match;foreach(var nested in Visuals<T>(child))yield return nested;}
  }
  Grid ParameterTable(object editor)=>(Grid)editor.GetType().GetProperty("Table")!.GetValue(editor)!;
  TextBox ParameterInput(object editor,SectorMarker owner,bool slope)=>Visuals<TextBox>(ParameterTable(editor)).Single(t=>ReferenceEquals(t.DataContext,owner)&&System.Windows.Automation.AutomationProperties.GetAutomationId(t)==(slope?"SectorSlope":"SectorRoughness"));
  void Press(TextBox input,System.Windows.Input.Key key)=>input.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(input),0,key){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent});
  void ChooseCoefficient(TextBox input,double? value,bool cancel=false,bool keyboard=false,bool preview=false)
  {
   input.Dispatcher.BeginInvoke(new Action(()=>
   {
    var picker=Application.Current.Windows.OfType<Window>().Single(w=>System.Windows.Automation.AutomationProperties.GetAutomationId(w)=="RoughnessPicker");
    picker.UpdateLayout();
    var table=Visuals<DataGrid>(picker).Single();
    Check(table.Items.Count==10&&table.Columns.Count==4&&table.IsReadOnly,"Picker has all ten supplied coefficients and three description columns");
    var expected=new[]{.020,.025,.030,.040,.050,.065,.080,.100,.140,.200};
    Check(table.Items.Cast<object>().Select(c=>(double)c.GetType().GetProperty("Coefficient")!.GetValue(c)!).SequenceEqual(expected),"Picker coefficients exactly match table B.9");
    double? previous=(input.DataContext as SectorMarker)!.RoughnessN;
    bool known=previous.HasValue&&expected.Contains(previous.Value);
    Check(known?table.SelectedItem!=null&&(double)table.SelectedItem.GetType().GetProperty("Coefficient")!.GetValue(table.SelectedItem)! == previous:table.SelectedItem==null,"Picker selects the current coefficient only if present in table B.9");
    Check(Visuals<Button>(picker).Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="ApplyRoughness").IsEnabled==known,"Unknown or empty coefficient requires an explicit table choice");
    if(preview)
    {
     var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)picker.ActualWidth,(int)picker.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(picker);
     var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
     string artifactFolder=Environment.GetEnvironmentVariable("STVOR_UI_ARTIFACTS")??"analysis/roughness-0.10.8";
     Directory.CreateDirectory(artifactFolder);using var stream=File.Create(Path.Combine(artifactFolder,"roughness-picker.png"));encoder.Save(stream);
    }
    if(cancel){picker.Close();return;}
    string buttonId=value.HasValue?"ApplyRoughness":"ClearRoughness";
    if(value.HasValue)table.SelectedItem=table.Items.Cast<object>().Single(c=>(double)c.GetType().GetProperty("Coefficient")!.GetValue(c)! == value.Value);
    var button=Visuals<Button>(picker).Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)==buttonId);
    button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
   }),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
   if(keyboard)Press(input,System.Windows.Input.Key.Enter);
   else
   {
    var click=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Right){RoutedEvent=UIElement.PreviewMouseRightButtonUpEvent};
    input.RaiseEvent(click);Check(click.Handled,"Right click opens the roughness picker and consumes the mouse event");
   }
  }
  var app=new App();app.InitializeComponent();
  var window=new MainWindow();
  Check(((TextBox)window.FindName("WaterInput")).Text=="","A new morphology leaves the water level empty instead of inventing zero");
  var noWater=new MainWindow();
  Call(noWater,"ImportText","0\t77\n20\t72\n40\t77");
  var noWaterProfile=Field<WorkspaceFile>(noWater,"workspace").Charts[0];
  var noWaterScene=((DrawingPreview)noWater.FindName("Preview")).Scene;
  Check(noWaterProfile.WaterLevel==null&&noWaterScene!=null,"Station and elevation input builds morphology without water level");
  Check(!noWaterScene!.Entities.Any(e=>e.Layer.StartsWith("WATER")),"Missing level has no water line, label or leader");
  Check(!DxfExport.ToDxf(noWaterScene).Contains("WATER_LEVEL"),"DXF export contains no absent water annotation");
  Check(noWaterScene.Bounds.MaxY-noWaterScene.Bounds.MinY<300,"Absent zero label does not stretch the preview bounds");
  Check(((TextBlock)noWater.FindName("Metric1")).Text=="—"&&((TextBlock)noWater.FindName("Metric2")).Text=="—"&&((TextBlock)noWater.FindName("Metric3")).Text=="—","Missing level has unknown water metrics instead of dry-section zeroes");
  void RenderOptionalWater(DrawingScene scene,string name)
  {
   if(!args.Contains("--optional-water-preview"))return;
   string output=Path.GetFullPath("analysis/optional-water-"+typeof(Project).Assembly.GetName().Version!.ToString(3));Directory.CreateDirectory(output);
   var preview=new DrawingPreview{Scene=scene};preview.Measure(new(1100,650));preview.Arrange(new(0,0,1100,650));preview.Fit();preview.UpdateLayout();
   var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(1100,650,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(preview);
   var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using(var stream=File.Create(Path.Combine(output,name+".png")))encoder.Save(stream);
   DxfExport.Save(scene,Path.Combine(output,name+".dxf"));
  }
  RenderOptionalWater(noWaterScene,"without-water");
  var noWaterPath=Path.Combine(Path.GetTempPath(),"gidro-no-water-"+Guid.NewGuid().ToString("N")+".gidro");
  try
  {
   WorkspaceFiles.Save(noWaterPath,Field<WorkspaceFile>(noWater,"workspace"));
   if(args.Contains("--optional-water-preview"))WorkspaceFiles.Save(Path.GetFullPath("analysis/optional-water-"+typeof(Project).Assembly.GetName().Version!.ToString(3)+"/Без-уровня-воды.gidro"),Field<WorkspaceFile>(noWater,"workspace"));
   Check(JsonDocument.Parse(File.ReadAllText(noWaterPath)).RootElement.GetProperty("Version").GetInt32()==7,"Optional water level is advertised by envelope v7");
   var reopenedNoWater=new MainWindow();Call(reopenedNoWater,"LoadWorkspace",noWaterPath);
   Check(((TextBox)reopenedNoWater.FindName("WaterInput")).Text==""&&((DrawingPreview)reopenedNoWater.FindName("Preview")).Scene!=null,"Saving and reopening keeps water absent and profile visible");
   var waterInput=(TextBox)noWater.FindName("WaterInput");
   waterInput.Text="74,5";Call(noWater,"SettingsChanged",waterInput,new RoutedEventArgs());
   Check(noWaterProfile.WaterLevel==74.5&&((DrawingPreview)noWater.FindName("Preview")).Scene!.Entities.Any(e=>e.Layer=="WATER"),"Entering level draws water with comma decimal support");
   RenderOptionalWater(((DrawingPreview)noWater.FindName("Preview")).Scene!,"with-water");
   waterInput.Text="0";Call(noWater,"SettingsChanged",waterInput,new RoutedEventArgs());
   Check(noWaterProfile.WaterLevel==0&&((DrawingPreview)noWater.FindName("Preview")).Scene!.Entities.OfType<SceneText>().Any(t=>t.Layer=="WATER_LEVEL_TEXT"&&t.Text.StartsWith("УВ 0.00 ")),"Explicit zero remains a valid entered water level");
   WorkspaceFiles.Save(noWaterPath,Field<WorkspaceFile>(noWater,"workspace"));
   Check(WorkspaceFiles.Load(noWaterPath).Charts[0].WaterLevel==0,"Explicit zero survives save and reopen");
   waterInput.Text=" ";Call(noWater,"SettingsChanged",waterInput,new RoutedEventArgs());
   Check(noWaterProfile.WaterLevel==null&&!((DrawingPreview)noWater.FindName("Preview")).Scene!.Entities.Any(e=>e.Layer.StartsWith("WATER")),"Clearing the water input removes the line and label");
   Check(noWaterProfile.Points.Select(p=>p.Elevation).SequenceEqual(new[]{77d,72d,77d}),"Changing or clearing water never changes measured bed elevations");
   waterInput.Text="NaN";Check(!(bool)Call(noWater,"ReadSettings",false,false,true)!&&noWaterProfile.WaterLevel==null,"Invalid nonempty input is rejected and does not invent a level");
   waterInput.Text="";Call(noWater,"SettingsChanged",waterInput,new RoutedEventArgs());
   var noWaterField=new FieldWindow(new FieldBook{Profile=noWaterProfile});Call(noWaterField,"TryCompute");
   Check(Field<TextBox>(noWaterField,"waterInput").Text==""&&Field<DrawingPreview>(noWaterField,"preview").Scene!=null,"Field editor displays measured terrain without an invented water level");
   Call(noWaterField,"ReplacePoints","0\t77\n10\t71\n20\t76");
   Check(noWaterField.Result.Profile.WaterLevel==null&&noWaterField.Result.Profile.Points.Count==3,"Field elevation import works without water level");
   var depthToggle=Field<CheckBox>(noWaterField,"depthMode");depthToggle.IsChecked=true;
   bool missingWaterRejected=false;try{Call(noWaterField,"ReplacePoints","0\t1\n10\t2");}catch(TargetInvocationException ex)when(ex.InnerException is ValidationException){missingWaterRejected=true;}
   Check(missingWaterRejected&&noWaterField.Result.Profile.Points[0].Elevation==77,"Depth import requires water and preserves original points on rejection");
   var ratingWithoutWater=new RatingWindow(new RatingData(),noWaterProfile);
   Check(Field<TextBox>(ratingWithoutWater,"sectionLevel").Text=="","Q(H) does not invent the current water level for section preview");
  }
  finally{File.Delete(noWaterPath);File.Delete(noWaterPath+".bak");}
  Check(((CheckBox)window.FindName("AutomaticScaleCheck")).IsChecked==true,"New projects start with automatic physical scales enabled");
  var emptyDocument=Field<WorkspaceFile>(window,"workspace");
  Check(emptyDocument.Charts.Count==1&&emptyDocument.Charts[0].Points.Count==0&&emptyDocument.Charts[0].IsDraft,"Ordinary startup creates an empty draft without demonstration points");
  Check(emptyDocument.Charts[0].River==""&&emptyDocument.FieldObservations.Count==0&&emptyDocument.Ratings.Points.Count==0,"Startup has no invented river, velocities or rating data");
  Check(((DrawingPreview)window.FindName("Preview")).Scene==null&&((TextBlock)window.FindName("EmptyHint")).Visibility==Visibility.Visible,"Empty startup has a guidance message instead of a drawing");
  Check(((TextBlock)window.FindName("Metric1")).Text=="—"&&((TextBlock)window.FindName("PointCount")).Text=="ТОЧКИ · 0","Empty profile has zero rows and unknown metrics");
  Check((bool)Call(window,"CanDiscard")!,"Unmodified empty startup does not ask to save");
  Call(window,"OpenRating",window,new RoutedEventArgs());
  Check(((TextBlock)window.FindName("StatusText")).Text.Contains("минимум две точки"),"Q(H) from empty startup asks for own profile instead of loading a demonstration");
  var entry=new MainWindow();
  ((TextBox)entry.FindName("WaterInput")).Text="2";Call(entry,"SettingsChanged",entry.FindName("WaterInput"),new RoutedEventArgs());
  Call(entry,"AddPoint",entry,new RoutedEventArgs());
  Check(Field<ObservableCollection<SurveyPoint>>(entry,"points").Count==1&&((DrawingPreview)entry.FindName("Preview")).Scene==null,"First point can be entered from zero without invoking geometry");
  Call(entry,"AddPoint",entry,new RoutedEventArgs());
  Check(Field<WorkspaceFile>(entry,"workspace").Charts[0].IsDraft==false&&((DrawingPreview)entry.FindName("Preview")).Scene!=null,"Second point enables the real drawing and completes the draft");
  for(int count=2;count>0;count--)
  {
   var grid=(DataGrid)entry.FindName("PointsGrid");grid.SelectedItem=Field<ObservableCollection<SurveyPoint>>(entry,"points")[0];Call(entry,"RemovePoint",entry,new RoutedEventArgs());
  }
  Check(Field<WorkspaceFile>(entry,"workspace").Charts[0].Points.Count==0&&((DrawingPreview)entry.FindName("Preview")).Scene==null,"Deleting the last points returns to an empty editable draft");
  var tabsEntry=new MainWindow();
  Check(((ListBox)tabsEntry.FindName("ChartTypes")).Items.Count==7,"Sidebar has seven supported sections and no arbitrary X-Y entry");
  for(int chartId=0;chartId<7;chartId++)
  {
   ((ListBox)tabsEntry.FindName("ChartTypes")).SelectedIndex=chartId;
   Check(Field<WorkspaceFile>(tabsEntry,"workspace").Charts[chartId].Points.Count==0&&Field<int>(tabsEntry,"chartIndex")==chartId,"Every first-visited chart opens empty and permits navigation");
  }
  var emptyPath=Path.Combine(Path.GetTempPath(),"gidro-empty-"+Guid.NewGuid().ToString("N")+".gidro");
  try
  {
   WorkspaceFiles.Save(emptyPath,Field<WorkspaceFile>(tabsEntry,"workspace"));
   var blankReopened=new MainWindow();Call(blankReopened,"LoadWorkspace",emptyPath);
   Check(Field<WorkspaceFile>(blankReopened,"workspace").Charts.Values.All(p=>p.Points.Count==0)&&Field<int>(blankReopened,"chartIndex")==6,"An empty workspace with all visited tabs saves and reopens without synthetic data");
  }
  finally{File.Delete(emptyPath);}
  var fieldEntry=new FieldWindow(new FieldBook{Profile=emptyDocument.Charts[0]});Call(fieldEntry,"TryCompute");
  Check(Field<TextBlock>(fieldEntry,"message").Text.Contains("Введите свои промеры"),"Empty field book gives entry guidance");
  Call(fieldEntry,"AddPoint",fieldEntry,new RoutedEventArgs());Call(fieldEntry,"AddPoint",fieldEntry,new RoutedEventArgs());
  Check(Field<ObservableCollection<SurveyPoint>>(fieldEntry,"points").Count==2,"Field measurement editor accepts the first two points from empty");
  var partialFields=new FieldWindow(new FieldBook{Profile=new Project{IsDraft=true,AutomaticScale=true}});
  Call(partialFields,"AddPoint",partialFields,new RoutedEventArgs());Call(partialFields,"Read",true);
  Check(partialFields.Result.Profile.IsDraft&&partialFields.Result.Profile.Points.Count==1,"Field editor can retain one-point draft without computing or scaling it");
  var cleanNew=new MainWindow();Call(cleanNew,"LoadWorkspace",Path.GetFullPath(args[0]));
  Check((string)Call(cleanNew,"SerializeWorkspace")! == Field<string>(cleanNew,"savedState")&&!(bool)Call(cleanNew,"HasPendingSettings")!,"Legacy labels are normalized before the loaded document's clean baseline");
  Call(cleanNew,"NewProject",cleanNew,new RoutedEventArgs());
  var resetDocument=Field<WorkspaceFile>(cleanNew,"workspace");
  Check(resetDocument.Charts.Count==1&&resetDocument.Charts[0].Points.Count==0&&resetDocument.FieldObservations.Count==0&&resetDocument.Ratings.Points.Count==0&&Field<string>(cleanNew,"filePath")=="","New command resets a saved document, observations, rating rows and file association to blank");
  Check((bool)Call(cleanNew,"CanDiscard")!,"Fresh New command establishes a clean draft baseline");
  if(args.Contains("--empty-start-preview"))
  {
   var previewWindow=new MainWindow();
   // The suite itself starts with an explicit example path. Reset after that normal load.
   previewWindow.Loaded+=(_,_)=>Call(previewWindow,"NewProject",previewWindow,new RoutedEventArgs());
   previewWindow.Show();previewWindow.UpdateLayout();
   var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)previewWindow.ActualWidth,(int)previewWindow.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(previewWindow);
   var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
   using(var stream=File.Create("analysis/empty-start-0.9.6/empty-start-preview.png"))encoder.Save(stream);
   previewWindow.Hide();
  }
  var example=Path.GetFullPath(args[0]);
  Call(window,"LoadWorkspace",example);
  var document=Field<WorkspaceFile>(window,"workspace");
  Check(((CheckBox)window.FindName("AutomaticScaleCheck")).IsChecked==false&&document.Charts[0].AutomaticScale==null,"Legacy project keeps its manual scales when opened");
  Check(document.Charts[0].Title=="Контрольный треугольный створ","Desktop opens the complete workspace file");
  Check(document.FieldObservations.Count==1&&document.Ratings.Points.Count==3,"Field observations and rating rows survive workspace loading");
  var field=new FieldBook{Profile=document.Charts[0],Observations=document.FieldObservations,Method=document.FieldMethod};
  Near(FieldEngine.Compute(field).Metrics.Discharge!.Value,20,"Loaded field materials produce the analytic control discharge");
  Near(RatingEngine.Interpolate(document.Ratings,9.5),11.25,"Loaded rating table preserves its measured values");
  string sourcePoints=JsonSerializer.Serialize(document.Charts[0].Points);
  Call(window,"PickScale",window,new RoutedEventArgs());
  Check(document.Charts[0].AutomaticScale==true&&JsonSerializer.Serialize(document.Charts[0].Points)==sourcePoints,"Scale button enables automatic mode without changing measured levels");
  ((ComboBox)window.FindName("PaperChoice")).SelectedIndex=1;
  Check(document.Charts[0].PaperSize=="A4"&&document.Charts[0].AutomaticScale==true,"Paper choice updates the automatic scale settings");
  double precise=7.1234567890123;
  ((TextBox)window.FindName("DatumInput")).Text=precise.ToString("R",CultureInfo.InvariantCulture);
  Call(window,"SettingsChanged",window.FindName("DatumInput"),new RoutedEventArgs());Call(window,"SetCurrent",0);Call(window,"RefreshDrawing");
  Check(document.Charts[0].AutomaticScale==false,"Changing drawing datum explicitly switches back to manual settings");
  Check(document.Charts[0].Datum==precise,"Desktop editor/rebind/render must not round engineering datum");
  var serialized=(string)Call(window,"SerializeWorkspace")!;
  var restored=JsonSerializer.Deserialize<WorkspaceFile>(serialized)!;
  Check(restored.FieldObservations[0].Velocity==2&&restored.Ratings.Points[1].Discharge==11.25,"All three sections survive a whole-workspace serialization round trip");
  Check(restored.Charts[0].Datum==precise,"Whole-workspace serialization retains exact editor precision");
  var converter=new NumberConverter();
  Near((double)converter.ConvertBack("0,6",typeof(double),null!,CultureInfo.GetCultureInfo("en-US")),.6,"Comma is a decimal separator independent of OS culture");
  Near((double)converter.ConvertBack("0.6",typeof(double),null!,CultureInfo.GetCultureInfo("ru-RU")),.6,"Dot is a decimal separator independent of OS culture");
  foreach(var bad in new[]{"1,234.5","NaN","Infinity","abc"})
  {bool rejected=false;try{converter.ConvertBack(bad,typeof(double),null!,CultureInfo.InvariantCulture);}catch(FormatException){rejected=true;}Check(rejected,"Invalid numeric edit rejected: "+bad);}
  var materials=new FieldWindow(field);
  var calculated=(FieldResult)Call(materials,"Compute")!;
  Near(calculated.Metrics.Area,10,"Field window computes geometry from accepted profile");
  Near(calculated.Metrics.Discharge!.Value,20,"Field window computes discharge from preserved raw observations");
  string rawSpeeds=JsonSerializer.Serialize(materials.Result.Observations);
  var fieldSmooth=Field<CheckBox>(materials,"smooth");fieldSmooth.IsChecked=true;fieldSmooth.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
  Check(materials.Result.Profile.SmoothCurves&&JsonSerializer.Serialize(materials.Result.Observations)==rawSpeeds,"Field smoothing control changes presentation without changing source observations");
  Check(Field<DrawingPreview>(materials,"preview").Scene!.Entities.OfType<SceneText>().Count(t=>t.Text.StartsWith("Б. Эпюра"))==1,"Actual field editor shows exactly one panel for one speed vertical");
  Field<CheckBox>(materials,"automatic").IsChecked=true;Call(materials,"Compute");
  Field<TextBox>(materials,"velocityScale").RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
  Check(Field<CheckBox>(materials,"automatic").IsChecked==true,"Tabbing through unchanged velocity scale keeps automatic mode enabled");
  Field<TextBox>(materials,"waterInput").Text="abc";
  Call(materials,"AddObservation",materials,new RoutedEventArgs());
  Check(Field<ObservableCollection<VelocityObservation>>(materials,"observations").Count==1,"Bad water-level input must not crash the add-observation handler or mutate readings");
  var rating=new RatingWindow(document.Ratings,document.Charts[0]);Call(rating,"TryRefresh");
  var scene=Field<DrawingPreview>(rating,"preview").Scene;
  Check(scene!=null&&scene.Entities.OfType<ScenePolyline>().Count(p=>p.Layer=="CURVE")==3,"Rating window builds all three graphs from the loaded workspace");
  string ratingPoints=JsonSerializer.Serialize(rating.Result.Points);
  var smoothToggle=Field<CheckBox>(rating,"smooth");smoothToggle.IsChecked=true;smoothToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
  Check(rating.Result.SmoothCurves&&JsonSerializer.Serialize(rating.Result.Points)==ratingPoints,"Actual smoothing toggle updates display preference without altering observations");
  Check(Field<DrawingPreview>(rating,"preview").Scene!.Entities.OfType<ScenePolyline>().Any(p=>p.Layer=="CURVE"&&p.Points.Count>rating.Result.Points.Count),"Actual WPF preview contains smoothed geometry");
  Field<CheckBox>(rating,"automatic").IsChecked=true;Call(rating,"TryRefresh");
  Check(rating.Result.AutomaticScale==true&&JsonSerializer.Serialize(rating.Result.Points)==ratingPoints,"Q(H) automatic scale preserves measured H/Q values");
  Check(Field<DrawingPreview>(rating,"preview").Scene!.Entities.OfType<SceneText>().Count(t=>t.Text==HeightReference.LevelAxis)==3,"Rating preview labels all three absolute-height axes in BS-77");
  var legacyMethod=Field<ComboBox>(rating,"method");
  Check(((ComboBoxItem)legacyMethod.SelectedItem).Tag is RatingCalculationMethod.Manning,"Legacy workspace defaults to Manning in the actual method selector");
  var controlProfile=new Project{WaterLevel=101.5,Points=[new(){Distance=0,Elevation=103},new(){Distance=6,Elevation=100},new(){Distance=14,Elevation=100},new(){Distance=20,Elevation=103}]};
  controlProfile.DefaultSlope=.001;SectorMarkup.Mark(controlProfile,0,0,TerrainKind.Channel);controlProfile.Points[0].SectionStart!.RoughnessN=.04;
  var linkedWindow=new MainWindow();
  var linkedData=new RatingData{Points=[new(){Level=101,Discharge=10,Area=5,Width=4},new(){Level=102,Discharge=30,Area=null,Width=null},new(){Level=103,Discharge=50,Area=10,Width=8}]};
  string linkedSourceBefore=JsonSerializer.Serialize(linkedData);
  Call(linkedWindow,"AcceptRating",linkedData,controlProfile);
  foreach(int id in new[]{2,3,4,6})
  {
   ((ListBox)linkedWindow.FindName("ChartTypes")).SelectedIndex=id;
   var resultGrid=(DataGrid)linkedWindow.FindName("LinkedResultsGrid");
   Check(ReferenceEquals(resultGrid.ItemsSource,linkedData.Points)&&resultGrid.IsReadOnly,"Sidebar table reads the accepted rows directly without a second data owner");
   Check(((StackPanel)linkedWindow.FindName("PointActions")).Visibility==Visibility.Collapsed&&((Grid)linkedWindow.FindName("ImportControls")).Visibility==Visibility.Collapsed,"Linked chart has no duplicate point input controls");
   var linkedScene=((DrawingPreview)linkedWindow.FindName("Preview")).Scene!;
   Check(linkedScene!=null&&((TextBlock)linkedWindow.FindName("EmptyHint")).Visibility==Visibility.Collapsed,"Accepted data produces each sidebar curve, including width");
   if(id!=2)Check(!linkedScene!.Entities.OfType<ScenePolyline>().Any(p=>p.Layer=="CURVE"),"Missing middle area/velocity/width breaks the curve instead of connecting across unknown values");
   var exportedLinked=(DrawingScene)Call(linkedWindow,"BuildCurrentScene")!;
   Check(DxfExport.ToDxf(exportedLinked).Contains("H=102; Q=30; area=unknown; width=unknown"),"Linked chart DXF retains current source rows and explicit unknown provenance");
   Check(Field<WorkspaceFile>(linkedWindow,"workspace").Charts[id].Points.Count==0,"Sidebar does not persist derived points as another calculation table");
  }
  Check(JsonSerializer.Serialize(linkedData)==linkedSourceBefore,"Browsing and scaling all linked charts preserves accepted numbers and source evidence");
  var bedWindow=new MainWindow();
  var bedData=new RatingData{Points=[new(){Level=100,Discharge=0,Area=0,Width=0},new(){Level=101,Discharge=10,Area=5,Width=10},new(){Level=102,Discharge=30,Area=10,Width=15}]};
  var bedSourceBefore=JsonSerializer.Serialize(bedData);
  Call(bedWindow,"AcceptRating",bedData,controlProfile);((ListBox)bedWindow.FindName("ChartTypes")).SelectedIndex=4;
  var bedScene=((DrawingPreview)bedWindow.FindName("Preview")).Scene!;
  var bedCurve=bedScene.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE");
  var bedAxis=bedScene.Entities.OfType<SceneLine>().Where(l=>l.Layer=="AXES"&&l.Start.X==l.End.X).OrderByDescending(l=>Math.Abs(l.End.Y-l.Start.Y)).First();
  Check(bedCurve.Points.Count==3,"Main V(H) view includes the zero-limit sample at the profile bed");
  Near(bedCurve.Points[0].X,bedAxis.Start.X,"Main V(H) starts on the zero axis");
  Check(JsonSerializer.Serialize(bedData)==bedSourceBefore&&bedData.Points[0].MeanVelocity==null,"Main display preserves the accepted dry velocity as undefined");
  var bedExport=(DrawingScene)Call(bedWindow,"BuildCurrentScene")!;
  Check(bedExport.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE").Points.SequenceEqual(bedCurve.Points),"Main DXF scene has exactly the same bed endpoint as its preview");
  var bedEditor=new RatingWindow(bedData,controlProfile);Field<ComboBox>(bedEditor,"chart").SelectedIndex=3;Call(bedEditor,"TryRefresh");
  Check(Field<DrawingPreview>(bedEditor,"preview").Scene!.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE").Points.Count==3,"Q(H) editor uses the same boundary endpoint");
  var missingLinked=new MainWindow();var noGeometry=new RatingData{Points=[new(){Level=101,Discharge=10},new(){Level=102,Discharge=20}]};
  Call(missingLinked,"AcceptRating",noGeometry,controlProfile);
  foreach(var (id,expectedHint) in new[]{(3,"столбец ω"),(4,"Vср = Q/ω"),(6,"столбец B")})
  {
   ((ListBox)missingLinked.FindName("ChartTypes")).SelectedIndex=id;
   Check(((DrawingPreview)missingLinked.FindName("Preview")).Scene==null&&((TextBlock)missingLinked.FindName("EmptyHint")).Text.Contains(expectedHint),"Missing derived quantities give specific source instructions instead of a fabricated curve");
  }
  string protectedSource=JsonSerializer.Serialize(noGeometry);Call(missingLinked,"AddPoint",missingLinked,new RoutedEventArgs());
  bool duplicateInputRejected=false;try{Call(missingLinked,"ImportText","0;1\n1;2");}catch(TargetInvocationException ex)when(ex.InnerException is ValidationException){duplicateInputRejected=true;}
  Check(duplicateInputRejected&&JsonSerializer.Serialize(noGeometry)==protectedSource&&Field<WorkspaceFile>(missingLinked,"workspace").Charts[6].Points.Count==0,"Linked views reject duplicate point input and preserve the accepted source");
  var linkedDocument=Field<WorkspaceFile>(linkedWindow,"workspace");
  linkedDocument.FieldObservations=[new(){Station=6,DepthFraction=.6,Velocity=1.2},new(){Station=14,DepthFraction=.6,Velocity=2.4}];
  ((ListBox)linkedWindow.FindName("ChartTypes")).SelectedIndex=5;
  Check(((DrawingPreview)linkedWindow.FindName("Preview")).Scene!.Entities.OfType<SceneText>().Any(t=>t.Text.Contains("Эпюры:")),"Epure sidebar derives a real composed scene from field observations");
  Check(((DataGrid)linkedWindow.FindName("LinkedResultsGrid")).Items.Count==2,"Epure sidebar shows actual observation rows");
  Check(((Expander)linkedWindow.FindName("ChartSettings")).Visibility==Visibility.Collapsed,"Epures expose source formatting rather than irrelevant generic axes");
  var linkedPath=Path.Combine(Path.GetTempPath(),"gidro-linked-"+Guid.NewGuid().ToString("N")+".gidro");
  try
  {
   WorkspaceFiles.Save(linkedPath,linkedDocument);var linkedReopened=new MainWindow();Call(linkedReopened,"LoadWorkspace",linkedPath);
   Check(((DrawingPreview)linkedReopened.FindName("Preview")).Scene!.Entities.Any(e=>e.Layer=="EPURE_POINTS"),"Reopening an active epure tab rebuilds its content from saved field measurements");
   ((ListBox)linkedReopened.FindName("ChartTypes")).SelectedIndex=6;
   Check(((DrawingPreview)linkedReopened.FindName("Preview")).Scene!=null,"Reopening restores automatic B(H) without stored duplicate points");
  }
  finally{File.Delete(linkedPath);}
  linkedData.Points[1].Area=6;linkedData.Points[1].Width=6;
  Call(linkedWindow,"AcceptRating",linkedData,controlProfile);((ListBox)linkedWindow.FindName("ChartTypes")).SelectedIndex=6;
  Check(((DrawingPreview)linkedWindow.FindName("Preview")).Scene!.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE").Points.Count==3,"Accepting updated Q(H) fills a previously missing width and refreshes B(H)");
  linkedData.Points=[];Call(linkedWindow,"AcceptRating",linkedData,controlProfile);
  Check(((DrawingPreview)linkedWindow.FindName("Preview")).Scene==null&&((TextBlock)linkedWindow.FindName("EmptyHint")).Text.Contains("Принять в проект"),"Clearing accepted Q(H) clears an active linked preview with source instructions");
  foreach(int id in new[]{2,3,4,6}){((ListBox)linkedWindow.FindName("ChartTypes")).SelectedIndex=id;Check(((DrawingPreview)linkedWindow.FindName("Preview")).Scene==null,"Every derived curve clears when its accepted source is removed");}
  ((ListBox)linkedWindow.FindName("ChartTypes")).SelectedIndex=5;linkedDocument.FieldObservations=[];Call(linkedWindow,"RefreshDrawing");
  Check(((DrawingPreview)linkedWindow.FindName("Preview")).Scene==null&&((TextBlock)linkedWindow.FindName("EmptyHint")).Text.Contains("Полевые измерения"),"Removing field observations clears epures instead of retaining stale results");
  var inverseSource=new RatingData{Points=[new(){Level=101,Discharge=10},new(){Level=102,Discharge=30},new(){Level=104,Discharge=50}]};
  string inverseBefore=JsonSerializer.Serialize(inverseSource);
  var inverse=new RatingWindow(inverseSource,controlProfile);
  Check(Field<TabControl>(inverse,"ratingTabs").SelectedIndex==0&&((TabItem)Field<TabControl>(inverse,"ratingTabs").SelectedItem).Header.ToString()=="Уровни по расходам","Main rating workflow opens target discharges to levels");
  var targetQ=Field<TextBox[]>(inverse,"designInputs");var targetH=Field<TextBlock[]>(inverse,"designLevels");var targetStates=Field<TextBlock[]>(inverse,"designStates");
  Check(targetQ.All(q=>q.Text=="")&&targetH.All(h=>h.Text=="—"),"No target discharges or levels are fabricated");
  Call(inverse,"SetDesignInputs","30\n25\n20\n10");Call(inverse,"CalculateDesign",inverse,new RoutedEventArgs());
  Check(targetQ.Length==5&&targetH.Length==5&&targetStates.Length==5,"Five probability rows are available");
  foreach(var (expected,i) in new[]{(102.0,0),(101.75,1),(101.5,3),(101.0,4)})Near(double.Parse(targetH[i].Text,CultureInfo.CurrentCulture),expected,"Legacy four-value paste preserves probability identities");
  Check(targetQ[2].Text==""&&targetH[2].Text=="—","Legacy paste leaves Q3 and H3 unknown");
  Check(inverse.Result.DesignDischarges!.Q1==30&&inverse.Result.DesignDischarges.Q2==25&&inverse.Result.DesignDischarges.Q5==20&&inverse.Result.DesignDischarges.Q10==10,"Read captures all four independent inputs");
  Check(JsonSerializer.Serialize(inverseSource)==inverseBefore,"Inverse editor preserves caller's accepted rows and inputs until acceptance");
  Field<CheckBox>(inverse,"smooth").IsChecked=true;Call(inverse,"TryRefresh");Near(double.Parse(targetH[1].Text,CultureInfo.CurrentCulture),101.75,"Smoothing leaves target stages unchanged");
  Field<ObservableCollection<RatingPoint>>(inverse,"rows")[1].Discharge=50;Call(inverse,"TryRefresh");
  Near(double.Parse(targetH[0].Text,CultureInfo.CurrentCulture),101.5,"Updating accepted Q(H) refreshes target H instead of retaining a stale result");
  targetQ[0].Text="50";Check(targetH[0].Text=="—"&&targetStates[0].Text.Contains("диапазон уровней"),"Horizontal plateau clears result and explains ambiguity");
  Field<ObservableCollection<RatingPoint>>(inverse,"rows")[1].Discharge=30;Call(inverse,"TryRefresh");
  Near(double.Parse(targetH[0].Text,CultureInfo.CurrentCulture),104,"An exact measured endpoint above current morphology is accepted without clamping");
  targetQ[0].Text="51";Check(targetH[0].Text=="—"&&targetStates[0].Text.Contains("вне диапазона")&&targetStates[0].Text.Contains("добавьте точки"),"Excess discharge clears previous stage and gives table/survey guidance");
  targetQ[0].Text="abc";Check(targetH[0].Text=="—"&&targetStates[0].Text.Contains("число"),"Invalid input clears previous stage immediately");
  targetQ[0].Text="";Check(targetH[0].Text=="—"&&targetStates[0].Text=="Введите расход","Blank target remains unknown");
  Call(inverse,"SetDesignInputs","10%;10\n5%;20,5\n2%;25\n1%;30");
  Check(targetQ[0].Text=="30"&&double.Parse(targetQ[3].Text,CultureInfo.CurrentCulture)==20.5,"Two-column paste uses probabilities rather than row order and accepts decimal comma");
  Call(inverse,"SetDesignInputs","30\n25\n22,5\n20\n10");Call(inverse,"CalculateDesign",inverse,new RoutedEventArgs());
  Near(double.Parse(targetH[2].Text,CultureInfo.CurrentCulture),101.63,"Q3 independently interpolates H3 and displays centimetres");
  Check(inverse.Result.DesignDischarges!.Q3==22.5&&inverse.Result.DesignDischarges.Q5==20&&inverse.Result.DesignDischarges.Q10==10,"Five-value paste keeps Q3 Q5 Q10 distinct");
  targetQ[2].Text="51";Check(targetH[2].Text=="—"&&targetStates[2].Text.Contains("вне диапазона"),"Out-of-range Q3 clears only its level");
  Call(inverse,"SetDesignInputs","10%;10\n3%;22,5\n5%;20,5\n2%;25\n1%;30");
  Check(double.Parse(targetQ[2].Text,CultureInfo.CurrentCulture)==22.5&&double.Parse(targetQ[3].Text,CultureInfo.CurrentCulture)==20.5,"Labeled shuffled paste maps 3 and 5 percent independently");
  var designExport=((string)Call(inverse,"DesignTableText")!).Split(Environment.NewLine);
  Check(designExport.Length==6&&designExport.Skip(1).Select(line=>line.Split('\t')[0]).SequenceEqual(new[]{"1","2","3","5","10"}),"Copied table contains all five probabilities in order");
  Near(double.Parse(designExport[3].Split('\t')[2],CultureInfo.CurrentCulture),101.63,"Copied 3 percent level uses the displayed centimetre precision");
  var onlyThree=new RatingWindow(new RatingData{Points=inverseSource.Points,DesignDischarges=new(){Q3=22.5}},controlProfile);
  Call(onlyThree,"Read",false,true);
  Check(onlyThree.Result.DesignDischarges?.Q3==22.5&&onlyThree.Result.DesignDischarges.Q1==null&&onlyThree.Result.DesignDischarges.Q5==null,"Q3 alone is preserved as a valid design input");
  var pasteBefore=targetQ.Select(q=>q.Text).ToArray();
  foreach(string invalidPaste in new[]{"1;10\n1;20\n5;30\n10;40","10\n20\n30\nno-number","10\n20\n30","10\n20\n30\n-1","1;30\n2;25\n3;22\n3;21\n10;10","1;30\n2;25\n4;22\n5;20\n10;10","30\n25\n-1\n20\n10"})
  {
   bool rejected=false;try{Call(inverse,"SetDesignInputs",invalidPaste);}catch(TargetInvocationException ex)when(ex.InnerException is ValidationException){rejected=true;}
   Check(rejected&&targetQ.Select(q=>q.Text).SequenceEqual(pasteBefore),"Bad pasted input is rejected atomically without losing prior inputs");
  }
  Call(inverse,"Read",false,true);
  var inversePath=Path.Combine(Path.GetTempPath(),"gidro-inverse-"+Guid.NewGuid().ToString("N")+".gidro");
  try
  {
   WorkspaceFiles.Save(inversePath,new(){Charts=new(){[0]=controlProfile},Ratings=inverse.Result});var roundtrip=WorkspaceFiles.Load(inversePath);
   var inverseReopened=new RatingWindow(roundtrip.Ratings,roundtrip.Charts[0]);
   Near(double.Parse(Field<TextBlock[]>(inverseReopened,"designLevels")[3].Text,CultureInfo.CurrentCulture),101.53,"Real project reopen restores inputs and displays fresh levels to centimetres");
   Near(double.Parse(Field<TextBlock[]>(inverseReopened,"designLevels")[2].Text,CultureInfo.CurrentCulture),101.63,"Reopening restores Q3 and displays H3 to centimetres");
   Near(RatingEngine.InterpolateLevel(inverseReopened.Result,22.5),101.625,"Rounded UI preserves the full precision interpolation");
   Check(Field<TextBox[]>(inverseReopened,"designInputs")[0].Text=="30","Real project reopen restores probability identity");
  }
  finally{File.Delete(inversePath);}
  if(args.Contains("--design-preview"))
  {
   string folder=Path.GetFullPath("analysis/linked-charts-0.10.7");Directory.CreateDirectory(folder);
   foreach(bool warning in new[]{false,true})
   {
    targetQ[0].Text=warning?"51":"30";inverse.Show();inverse.UpdateLayout();
    var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)inverse.ActualWidth,(int)inverse.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(inverse);
    var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
    using(var stream=File.Create(Path.Combine(folder,warning?"design-warning.png":"design-levels.png")))encoder.Save(stream);inverse.Hide();
   }
  }
  var compatible=new RatingWindow(new RatingData{AutomaticLevelRange=false},controlProfile);
  var compatibleMethod=Field<ComboBox>(compatible,"method");
  Check(compatibleMethod.Items.Cast<ComboBoxItem>().Select(item=>item.Tag).SequenceEqual(new object[]{RatingCalculationMethod.Manning,RatingCalculationMethod.Zheleznyakov,RatingCalculationMethod.Gidr83Method1}),"Selector offers Manning first, Zheleznyakov second and the previous mean-depth model separately");
  Check(compatibleMethod.Items.Cast<ComboBoxItem>().Take(2).Select(item=>item.Content.ToString()).SequenceEqual(new[]{"1 — Маннинга (SI)","2 — Железнякова (Шези)"}),"Primary method captions name the actual formulas");
  // Reverse the catalog so this test proves method identity is not its position.
  var items=compatibleMethod.Items.Cast<ComboBoxItem>().ToArray();compatibleMethod.Items.Clear();
  foreach(var item in items.Reverse())compatibleMethod.Items.Add(item);
  compatibleMethod.SelectedItem=items.Single(item=>item.Tag is RatingCalculationMethod.Gidr83Method1);
  Field<TextBox>(compatible,"fromInput").Text="100,50";Field<TextBox>(compatible,"toInput").Text="102,50";Field<TextBox>(compatible,"stepInput").Text="0,50";
  Call(compatible,"Generate",compatible,new RoutedEventArgs());
  Check(compatible.Result.Points.Count==5,"Actual Generate handler produces five stages with comma decimal input");
  Near(compatible.Result.Points[2].Discharge,14.848879626274819,"Actual selected recovered method produces observed Gidr83 control Q");
  Check(Field<DrawingPreview>(compatible,"preview").Scene!.Entities.OfType<ScenePolyline>().Count(p=>p.Layer=="CURVE")==3,"Generated recovered-method curve appears in the WPF preview");
  string acceptedTable=JsonSerializer.Serialize(compatible.Result.Points);
  compatibleMethod.SelectedItem=items.Single(item=>item.Tag is RatingCalculationMethod.Manning);
  Check(JsonSerializer.Serialize(compatible.Result.Points)==acceptedTable&&compatible.Result.Points.All(p=>p.Source.Contains("Gidr83")),"Changing method choice does not recalculate or relabel existing evidence rows");
  compatibleMethod.SelectedItem=items.Single(item=>item.Tag is RatingCalculationMethod.Gidr83Method1);
  var persistedRating=JsonSerializer.Deserialize<RatingData>(JsonSerializer.Serialize(compatible.Result))!;
  var reopened=new RatingWindow(persistedRating,controlProfile);
  Check(((ComboBoxItem)Field<ComboBox>(reopened,"method").SelectedItem).Tag is RatingCalculationMethod.Gidr83Method1,"Reopening restores named recovered method");
  Check(Field<TextBox>(reopened,"fromInput").Text=="100.5"&&Field<TextBox>(reopened,"toInput").Text=="102.5"&&Field<TextBox>(reopened,"stepInput").Text=="0.5","Reopening restores requested range and step");
  string reopenedBefore=JsonSerializer.Serialize(reopened.Result.Points);
  reopened.SourceProfile.Points[0].SectionStart!.RoughnessN=0;
  Call(reopened,"Generate",reopened,new RoutedEventArgs());
  Check(JsonSerializer.Serialize(reopened.Result.Points)==reopenedBefore,"Invalid model input leaves previously accepted table untouched");
  if(args.Length>1)
  {
   var bsWindow=new MainWindow();
   Call(bsWindow,"LoadWorkspace",Path.GetFullPath(args[1]));
   var bs77=Field<WorkspaceFile>(bsWindow,"workspace");
   Check(bs77.Charts[0].WaterLevel==114.37&&bs77.Charts[0].AutomaticScale==true&&bs77.Ratings.AutomaticScale==true,"BS-77 example opens with absolute heights and automatic scales");
   Near(FieldEngine.Compute(new FieldBook{Profile=bs77.Charts[0],Observations=bs77.FieldObservations,Method=bs77.FieldMethod}).Metrics.Discharge!.Value,20,"Changing the synthetic vertical datum preserves the control discharge");
   Check(((DrawingPreview)bsWindow.FindName("Preview")).Scene!.Entities.OfType<SceneText>().Any(t=>t.Text==HeightReference.ElevationAxis),"Loaded BS-77 example produces the height-system label in the main preview");
  }
  if(args.Length>2)
  {
   var shippedWindow=new MainWindow();Call(shippedWindow,"LoadWorkspace",Path.GetFullPath(args[2]));
   var shipped=Field<WorkspaceFile>(shippedWindow,"workspace");
   Check(shipped.Charts[0].Points.Count==11&&shipped.Ratings.Points.Count==5&&shipped.Ratings.CalculationMethod==RatingCalculationMethod.Gidr83Method1,"Actual shipped example loads through the production workspace loader");
   Check(shipped.Charts[0].Points[0].SectionStart!.RoughnessN==.04&&shipped.Charts[0].DefaultSlope==.001&&shipped.Ratings.CalculationFrom==100.5&&shipped.Ratings.CalculationTo==102.5&&shipped.Ratings.CalculationStep==.5,"Actual shipped example moves exact model inputs to the profile");
   var shippedRating=new RatingWindow(shipped.Ratings,shipped.Charts[0]);Call(shippedRating,"TryRefresh");
   Check(((ComboBoxItem)Field<ComboBox>(shippedRating,"method").SelectedItem).Tag is RatingCalculationMethod.Gidr83Method1,"Shipped project opens with recovered method selected");
   Check(Field<DrawingPreview>(shippedRating,"preview").Scene!.Entities.OfType<ScenePolyline>().Count(p=>p.Layer=="CURVE")==3,"Shipped example produces all three curves in the actual preview");
   Near(shippedRating.Result.Points[4].Discharge,40.47753234535185,"Shipped example highest Q matches the observed control");
   var shippedRoundtrip=JsonSerializer.Deserialize<WorkspaceFile>((string)Call(shippedWindow,"SerializeWorkspace")!)!;
   Check(shippedRoundtrip.Ratings.CalculationMethod==RatingCalculationMethod.Gidr83Method1&&shippedRoundtrip.Ratings.Points.All(p=>p.Source.Contains("Gidr83")),"Complete shipped workspace roundtrip retains selected method and row provenance");
  }
  foreach(int chartId in new[]{2,3,4,6})
  {
   var demo=(Project)typeof(MainWindow).GetMethod("CreateChart",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[chartId])!;
   Check(demo.YAxisTitle==HeightReference.LevelAxis&&demo.Points.Count==0,"Empty built-in hydraulic charts put H on Y without source data");
   demo.Points=Enumerable.Range(0,7).Select(i=>new SurveyPoint{Distance=i*i,Elevation=94+i}).ToList();demo.IsDraft=false;
   Check(Drawing.Build(demo).Entities.Any(e=>e.Layer=="FOOTER"),"Every built-in hydraulic chart uses the engineering footer");
   demo.SmoothCurves=true;
   Check(Drawing.Build(demo).Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE").Points.Count>demo.Points.Count,"All four hydraulic chart types support smoothing");
  }
  var smoothMain=new MainWindow();Call(smoothMain,"AcceptRating",new RatingData{Points=Enumerable.Range(0,7).Select(i=>new RatingPoint{Level=94+i,Discharge=i*i}).ToList()},controlProfile);Call(smoothMain,"SetCurrent",2);Call(smoothMain,"RefreshDrawing");
  var mainToggle=(CheckBox)smoothMain.FindName("SmoothCurvesCheck");mainToggle.IsChecked=true;
  mainToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
  var mainSmoothWorkspace=JsonSerializer.Deserialize<WorkspaceFile>((string)Call(smoothMain,"SerializeWorkspace")!)!;
  Check(mainSmoothWorkspace.Charts[2].SmoothCurves,"Main-window smoothing toggle survives whole-workspace serialization");
  Check(((DrawingPreview)smoothMain.FindName("Preview")).Scene!.Entities.OfType<ScenePolyline>().Single(p=>p.Layer=="CURVE").Points.Count>7,"Main-window checkbox refreshes the smoothed preview");
  var legacyPath=Path.Combine(Path.GetTempPath(),"gidr-axis-"+Guid.NewGuid().ToString("N")+".gidrnext");
  try
  {
   var legacy=new WorkspaceFile{ActiveChart=2,Charts=new(){[2]=new(){Kind="Curve",XAxisTitle="Отметка уровня воды H, м БС-77",YAxisTitle="Расход Q, м³/с",Points=[new(){Distance=101.5,Elevation=6.25},new(){Distance=102.5,Elevation=13.75}]}}};
   var legacyText=JsonSerializer.Serialize(legacy);File.WriteAllText(legacyPath,legacyText);
   var migratedWindow=new MainWindow();Call(migratedWindow,"LoadWorkspace",legacyPath);
   var migrated=Field<WorkspaceFile>(migratedWindow,"workspace").Charts[2];
   Check(migrated.Points[0].Elevation==101.5&&migrated.Points[0].Distance==6.25&&migrated.YAxisTitle==HeightReference.LevelAxis,"Actual workspace loader migrates legacy hydraulic coordinate pairs");
   Check(((DataGrid)migratedWindow.FindName("PointsGrid")).Columns[2].Header.ToString()==HeightReference.LevelAxis,"Data editor shows H on its Y column after loading a legacy file");
   Check(File.ReadAllText(legacyPath)==legacyText,"Opening an old project does not rewrite the user's file");
   Check(((DrawingPreview)migratedWindow.FindName("Preview")).Scene==null,"A legacy independent graph is not silently presented as accepted Q(H)");
   Call(migratedWindow,"ToggleLegacyChart",migratedWindow,new RoutedEventArgs());
   Check(((DrawingPreview)migratedWindow.FindName("Preview")).Scene!=null&&((DataGrid)migratedWindow.FindName("PointsGrid")).IsReadOnly,"A saved legacy graph can be explicitly viewed without editing the source table");
   Call(migratedWindow,"ToggleLegacyChart",migratedWindow,new RoutedEventArgs());
   Check(((DrawingPreview)migratedWindow.FindName("Preview")).Scene==null,"Returning to source mode clears the legacy preview when accepted data is absent");
   legacy.ActiveChart=7;legacy.Charts[7]=new(){Kind="Curve",XAxisTitle="X",YAxisTitle="Y",Points=[new(){Distance=1,Elevation=2},new(){Distance=3,Elevation=4}]};
   File.WriteAllText(legacyPath,WorkspaceFiles.Serialize(legacy));var hiddenLegacy=new MainWindow();Call(hiddenLegacy,"LoadWorkspace",legacyPath);
   Check(Field<int>(hiddenLegacy,"chartIndex")==0&&Field<WorkspaceFile>(hiddenLegacy,"workspace").Charts[7].Points[1].Elevation==4,"A legacy active X-Y chart falls back to profile while retaining its original data");
  }
  finally{File.Delete(legacyPath);}
  var multiProfile=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(controlProfile))!;
  SectorMarkup.Mark(multiProfile,0,0,TerrainKind.Floodplain);
  SectorMarkup.Mark(multiProfile,1,1,TerrainKind.Channel);
  SectorMarkup.Mark(multiProfile,2,2,TerrainKind.Floodplain);
  multiProfile.Points[0].SectionStart!.RoughnessN=.06;multiProfile.Points[1].SectionStart!.RoughnessN=.04;multiProfile.Points[2].SectionStart!.RoughnessN=.08;
  multiProfile.Points[0].SectionStart!.Slope=.002;multiProfile.Points[2].SectionStart!.Slope=.0005;
  var multi=new RatingWindow(new RatingData{CalculationMethod=RatingCalculationMethod.Gidr83Method1,CalculationFrom=100.5,CalculationTo=102.5,CalculationStep=.5},multiProfile);
  var sectorRows=Field<ObservableCollection<CalculationSection>>(multi,"sections");
  Check(Field<DataGrid>(multi,"sectionTable").IsReadOnly,"Calculation window displays derived sectors without duplicate editing controls");
  Check(typeof(RatingWindow).GetField("nInput",BindingFlags.Instance|BindingFlags.NonPublic)==null&&typeof(RatingWindow).GetField("sInput",BindingFlags.Instance|BindingFlags.NonPublic)==null,"Redundant roughness and slope inputs are removed");
  Call(multi,"Generate",multi,new RoutedEventArgs());
  Check(multi.Result.Points.Count==5&&multi.Result.Points.All(p=>p.SectionResults.Count==3),"UI Generate persists per-section evidence for all stages");
  Near(multi.Result.Points[0].SectionResults[0].Slope!.Value,.002,"UI calculation uses left floodplain absolute slope directly");
  Near(multi.Result.Points[0].SectionResults[2].Slope!.Value,.0005,"UI calculation uses right floodplain absolute slope directly");
  Call(multi,"RefreshSections",false);
  var sectorScene=Field<DrawingPreview>(multi,"sectionPreview").Scene!;
  Check(sectorScene.Entities.OfType<SceneLine>().Count(p=>p.Layer=="SECTIONS")==4&&sectorScene.Entities.OfType<SceneText>().Count(p=>p.Layer=="SECTIONS")==3,"Profile preview marks unique section boundaries and all section names");
  string originalMulti=JsonSerializer.Serialize(multi.Result.Points);
  multi.SourceProfile.Points[0].SectionStart!.RoughnessN=.07;multi.SourceProfile.Points[1].Distance=5;
  Call(multi,"RefreshSections",true);Call(multi,"Read",false,true);
  Check(JsonSerializer.Serialize(multi.Result.Points)==originalMulti,"Changing morphology settings preserves accepted Q(H) and its saved detail");
  Check(Field<TextBlock>(multi,"sectionSummary").Text.Contains("Предпросчёт"),"Current-settings preview is explicitly distinguished from accepted rows");
  multi.SourceProfile.Points[1].SectionStart=null;multi.SourceProfile.Points[0].SectionStart!.Kind=TerrainKind.Floodplain;
  Call(multi,"RefreshSections",true);
  Check(!string.IsNullOrWhiteSpace(Field<TextBlock>(multi,"sectionError").Text)&&JsonSerializer.Serialize(multi.Result.Points)==originalMulti,"Missing channel shows an inline error while accepted Q(H) is preserved");
  multi.SourceProfile.Points[1].SectionStart=new(){Kind=TerrainKind.Channel,RoughnessN=.04};Call(multi,"Read",false,true);
  var sectorPath=Path.Combine(Path.GetTempPath(),"gidr-sections-"+Guid.NewGuid().ToString("N")+".gidro");
  try
  {
   File.WriteAllText(sectorPath,WorkspaceFiles.Serialize(new WorkspaceFile{Charts=new(){[0]=multi.SourceProfile},Ratings=multi.Result}));
   var loadedSectors=WorkspaceFiles.Load(sectorPath);
   Check(loadedSectors.Ratings.Sections.Count==0&&loadedSectors.Charts[0].Points[0].SectionStart!.RoughnessN==.07&&JsonSerializer.Serialize(loadedSectors.Ratings.Points)==originalMulti,"Production loader retains profile-owned settings and previously accepted evidence separately");
   var reopenedSectors=new RatingWindow(loadedSectors.Ratings,loadedSectors.Charts[0]);
   Check(Field<ObservableCollection<CalculationSection>>(reopenedSectors,"sections").Count==3,"Reopened morphology populates the read-only summary");
  }
  finally{File.Delete(sectorPath);}
  Check(multi.SourceProfile!=multiProfile,"Rating window owns a profile snapshot");
  var sectionClicks=new RatingWindow(new RatingData{CalculationMethod=RatingCalculationMethod.Gidr83Method1},multiProfile);
  Field<TextBox>(sectionClicks,"sectionLevel").Text="99";Call(sectionClicks,"RefreshSections",true);
  Check(Field<TextBlock>(sectionClicks,"sectionSummary").Text.Contains("V=Q/ω=—"),"Completely dry cross-section shows an explicit unknown total velocity");
  var bounded=Field<DrawingPreview>(sectionClicks,"sectionPreview").Scene!;
  Check(bounded.Entities.OfType<SceneText>().Where(t=>t.Layer=="SECTIONS").All(t=>t.Position.Y+t.Height*1.3<=bounded.Bounds.MaxY&&t.Position.X+t.Text.Length*t.Height*.65<=bounded.Bounds.MaxX),"Section label extents remain inside preview bounds");
  var markedWindow=new MainWindow();Call(markedWindow,"ImportText","0;105\n10;103\n20;100\n30;102\n40;100\n50;103\n60;105");
  ((TextBox)markedWindow.FindName("WaterInput")).Text="104";Call(markedWindow,"SettingsChanged",markedWindow.FindName("WaterInput"),new RoutedEventArgs());
  var markGrid=(DataGrid)markedWindow.FindName("PointsGrid");var markEditor=Field<object>(markedWindow,"sectorEditor");
  var markProfile=Field<WorkspaceFile>(markedWindow,"workspace").Charts[0];
  void MarkRows(int first,int last,TerrainKind kind){markGrid.SelectedItems.Clear();for(int i=first;i<=last;i++)markGrid.SelectedItems.Add(markProfile.Points[i]);Call(markEditor,"MarkSelection",kind);}
  MarkRows(0,0,TerrainKind.Floodplain);MarkRows(1,1,TerrainKind.Channel);MarkRows(3,3,TerrainKind.Island);MarkRows(4,4,TerrainKind.Channel);MarkRows(5,5,TerrainKind.Floodplain);
  Check(markGrid.Columns.Count==5&&markGrid.ContextMenu!.Items.OfType<MenuItem>().Take(3).Select(i=>i.Header.ToString()).SequenceEqual(new[]{"Граница","Урез","Остров"}),"Morphology has five columns and the requested Boundary / Water edge menu labels");
  Check(markProfile.Points[2].Sector!.Kind==TerrainKind.Channel&&ReferenceEquals(markProfile.Points[1].Sector,markProfile.Points[2].Sector),"Interior rows resolve to the marker starting their sector");
  Check(markProfile.Points[0].Sector!.Color!=markProfile.Points[1].Sector!.Color&&markProfile.Points[3].Sector!.Color!=markProfile.Points[0].Sector!.Color,"Floodplain, channel and island have distinct row colors");
  markProfile.Points[2].Sector!.RoughnessN=.045;Near(markProfile.Points[1].SectionStart!.RoughnessN!.Value,.045,"Editing n from an interior row updates the entire channel");
  var slopeBox=Field<TextBox>(markEditor,"defaultSlope");slopeBox.Text="0,001";slopeBox.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
  Near(markProfile.DefaultSlope!.Value,.001,"Common slope entry accepts a decimal comma in fractions");
  Near(markProfile.Points[2].Sector!.EffectiveSlope!.Value,.001,"Default slope appears on sector rows");
  markProfile.Points[0].Sector!.EffectiveSlope=.002;Near(markProfile.Points[0].SectionStart!.Slope!.Value,.002,"Floodplain override stores absolute slope without conversion");
  Check(((DrawingPreview)markedWindow.FindName("Preview")).Scene!.Entities.Any(e=>e.Layer=="MORPH_SECTORS"),"Main profile preview includes marked boundaries");
  var markedPreview=((DrawingPreview)markedWindow.FindName("Preview")).Scene!;
  Check(markedPreview.Entities.Any(e=>e.Layer=="WATER_LEVEL_TEXT"),"Main window profile includes the entered water stage annotation");
  string mainProfileDxf=DxfExport.ToDxf(markProfile),previewProfileDxf=DxfExport.ToDxf(markedPreview);
  Check(!mainProfileDxf.Contains("MORPH_SECTOR")&&!previewProfileDxf.Contains("MORPH_SECTOR")&&mainProfileDxf.Contains("WATER_LEVEL"),"Main-window project and preview exports omit all sector lines and retain the callout");
  var beforeRange=JsonSerializer.Serialize(markProfile.Points);MarkRows(1,3,TerrainKind.Floodplain);
  Check(markProfile.Points[1].SectionStart!.Kind==TerrainKind.Floodplain&&markProfile.Points[2].SectionStart==null&&markProfile.Points[3].SectionStart!.Kind==TerrainKind.Island,"Context menu assigns selected intervals and restores the next sector at their endpoint");
  // Check a single atomic undo snapshot directly; no synthetic keyboard state is required.
  Check(Field<Stack<string>>(markedWindow,"undo").Peek().Contains("Channel"),"Range edit records one complete preceding sector state for undo");
  var fieldMarkup=new FieldWindow(new FieldBook{Profile=markProfile});
  Check(Field<DataGrid>(fieldMarkup,"pointTable").Columns.Count==5&&Field<DataGrid>(fieldMarkup,"pointTable").ContextMenu!=null,"Field measurements share the five-column sector editor");
  var livePointGrid=Field<DataGrid>(fieldMarkup,"pointTable");
  var liveEditor=Field<object>(fieldMarkup,"sectorEditor");
  var liveProfile=fieldMarkup.Result.Profile;
  livePointGrid.SelectedItem=liveProfile.Points[0];
  var previousKind=liveProfile.Points[0].SectionStart!.Kind;
  livePointGrid.ContextMenu!.Items.OfType<MenuItem>().First(i=>i.Header.ToString()=="Остров").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
  Check(liveProfile.Points[0].SectionStart!.Kind==TerrainKind.Island&&previousKind!=TerrainKind.Island,"Actual context-menu click assigns the requested terrain type");
  livePointGrid.SelectedItems.Clear();livePointGrid.SelectedItems.Add(liveProfile.Points[0]);livePointGrid.SelectedItems.Add(liveProfile.Points[2]);
  Call(liveEditor,"MarkSelection",TerrainKind.Channel);
  Check(liveProfile.Points[0].SectionStart!.Kind==TerrainKind.Channel&&liveProfile.Points[1].SectionStart==null&&liveProfile.Points[2].Sector!.Kind==TerrainKind.Floodplain,"Two selected boundary rows fill the interval and restore floodplain at its end");
  livePointGrid.SelectedItems.Clear();foreach(int i in new[]{0,2,4})livePointGrid.SelectedItems.Add(liveProfile.Points[i]);
  string beforeDisjoint=JsonSerializer.Serialize(liveProfile);Call(liveEditor,"MarkSelection",TerrainKind.Channel);
  Check(JsonSerializer.Serialize(liveProfile)==beforeDisjoint&&Field<TextBlock>(fieldMarkup,"message").Text.Contains("непрерывный"),"Three disjoint rows remain ambiguous and are rejected without changing markup");
  var undoState=JsonSerializer.Deserialize<EditorSnapshot>(Field<Stack<string>>(markedWindow,"undo").Peek())!;
  Check(JsonSerializer.Serialize(undoState.Chart.Points)==beforeRange,"One undo restores the entire pre-range markup rather than an intermediate mutation");
  var banksWindow=new MainWindow();Call(banksWindow,"ImportText","0;77\n19.2;76\n31.7;75\n40.1;73\n47.2;72.2\n47.3;71.9\n47.4;71.8\n47.5;71.5\n47.6;71.7\n47.7;72\n47.8;72.2\n50.9;73\n56.8;74\n65.2;75\n101.4;76");
  var banksGrid=(DataGrid)banksWindow.FindName("PointsGrid");var banksEditor=Field<object>(banksWindow,"sectorEditor");
  var banksProfile=Field<WorkspaceFile>(banksWindow,"workspace").Charts[0];
  var banksBefore=JsonSerializer.Serialize(banksProfile.Points);
  void ClickBank(int row,TerrainKind kind){banksGrid.SelectedItems.Clear();banksGrid.SelectedItem=banksProfile.Points[row];banksGrid.ContextMenu!.Items.OfType<MenuItem>().Single(i=>Equals(i.Tag,kind)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));}
  ClickBank(4,TerrainKind.Channel);
  Check(banksProfile.Points.Take(4).All(p=>p.Sector?.Kind==TerrainKind.Floodplain),"Screenshot scenario: marking row 5 immediately colors the left floodplain green");
  var beforeClosing=JsonSerializer.Serialize(banksProfile.Points);
  ClickBank(10,TerrainKind.Channel);
  Check(banksProfile.Points.Skip(4).Take(6).All(p=>p.Sector?.Kind==TerrainKind.Channel)&&banksProfile.Points.Skip(10).All(p=>p.Sector?.Kind==TerrainKind.Floodplain),"Screenshot scenario: second Channel choice at row 11 closes the channel and colors the remaining floodplain green");
  Check(JsonSerializer.Serialize(JsonSerializer.Deserialize<EditorSnapshot>(Field<Stack<string>>(banksWindow,"undo").Peek())!.Chart.Points)==beforeClosing,"Closing bank is one undo operation");
  ClickBank(14,TerrainKind.Floodplain);
  Check(banksProfile.Points[^1].BoundaryMark==PointBoundaryKind.Boundary&&banksProfile.Points[^1].Sector?.Color=="#E3F2DF","Last row accepts Boundary and keeps the floodplain green");
  Check(banksProfile.Points[4].SectorCaption=="▶ Урез"&&banksProfile.Points[10].SectorCaption=="▶ Урез"&&banksProfile.Points[14].SectorCaption=="▶ Граница","Actual point captions distinguish both Water edges from the final Boundary");
  var rightEdgeOnce=JsonSerializer.Serialize(banksProfile.Points);ClickBank(10,TerrainKind.Channel);ClickBank(10,TerrainKind.Channel);
  Check(JsonSerializer.Serialize(banksProfile.Points)==rightEdgeOnce,"Actual repeated menu commands keep the right water edge closed");
  Check(ReferenceEquals(banksProfile.Points[14].Sector,banksProfile.Points[10].Sector),"End Boundary edits the same floodplain n and slope as its interior rows");
  // Reproduce the attached screenshot's older encoding: two Channel starts and
  // a separate Floodplain at the last row. The actual end-menu action repairs it.
  foreach(var point in banksProfile.Points)point.BoundaryMark=null;
  banksProfile.Points[10].SectionStart=new(){Kind=TerrainKind.Channel};
  banksProfile.Points[14].SectionStart=new(){Kind=TerrainKind.Floodplain,RoughnessN=.08,Slope=.0005};
  Call(banksWindow,"RefreshDrawing");Call(banksWindow,"RecordChange");
  var beforeEndRepair=JsonSerializer.Serialize(banksProfile.Points);ClickBank(14,TerrainKind.Floodplain);
  Check(banksProfile.Points.Skip(10).All(p=>p.Sector?.Color=="#E3F2DF"),"Final Boundary menu repairs the screenshot's older encoding and colors the complete right floodplain");
  Near(banksProfile.Points[10].Sector!.RoughnessN!.Value,.08,"End-row n is retained on the actual right floodplain during repair");
  Near(banksProfile.Points[10].Sector!.Slope!.Value,.0005,"End-row fractional slope is retained on the actual floodplain");
  Check(JsonSerializer.Serialize(JsonSerializer.Deserialize<EditorSnapshot>(Field<Stack<string>>(banksWindow,"undo").Peek())!.Chart.Points)==beforeEndRepair,"Repair and point-label updates are a single complete undo operation");
  banksProfile.DefaultSlope=.001;foreach(var p in banksProfile.Points.Take(14).Where(p=>p.SectionStart!=null))p.SectionStart!.RoughnessN=.04;
  var banksSections=ProfileSectors.Read(banksProfile);
  Check(banksSections.Count==3&&banksSections[1].Left==47.2&&banksSections[1].Right==47.8&&banksSections[^1].Right==101.4,"Screenshot banks produce exactly three complete positive-width sections");
  Near(ProfileLevelRange.FromProfile(banksProfile).Minimum,71.5,"Automatic minimum still follows the measured bed within the two banks");
  var banksRating=new RatingWindow(new(){CalculationStep=1},banksProfile);Call(banksRating,"Generate",banksRating,new RoutedEventArgs());
  Check(banksRating.Result.Points.Count>1&&banksRating.Result.Points.All(p=>p.SectionResults.Count==3),"Actual WPF calculation accepts the final boundary and retains three sector results");
  var banksPath=Path.Combine(Path.GetTempPath(),"gidr-banks-"+Guid.NewGuid().ToString("N")+".gidro");
  try
  {
   WorkspaceFiles.Save(banksPath,new(){Charts=new(){[0]=banksProfile},Ratings=banksRating.Result});var restoredBanks=WorkspaceFiles.Load(banksPath);
   SectorMarkup.AttachRows(restoredBanks.Charts[0]);
   Check(restoredBanks.Charts[0].Points[^1].Sector?.Kind==TerrainKind.Floodplain&&ProfileSectors.Read(restoredBanks.Charts[0]).Count==3,"Production save/load restores terminal row classification and measured sector ownership");
  }
  finally{File.Delete(banksPath);}
  var ctrlBanks=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(banksProfile))!;
  ctrlBanks.Points=JsonSerializer.Deserialize<List<SurveyPoint>>(banksBefore)!;
  var ctrlWindow=new FieldWindow(new(){Profile=ctrlBanks});var ctrlGrid=Field<DataGrid>(ctrlWindow,"pointTable");
  ctrlGrid.SelectedItems.Add(ctrlWindow.Result.Profile.Points[4]);ctrlGrid.SelectedItems.Add(ctrlWindow.Result.Profile.Points[10]);Call(Field<object>(ctrlWindow,"sectorEditor"),"MarkSelection",TerrainKind.Channel);
  Check(ProfileSectors.Read(ctrlWindow.Result.Profile,false).Count==3&&ctrlWindow.Result.Profile.Points[10].Sector?.Kind==TerrainKind.Floodplain,"Ctrl selection of two banks works in the shared field editor");
  var unmarked=new RatingWindow(new(){Points=[new(){Level=101,Discharge=5},new(){Level=102,Discharge=9}]},new Project{Points=controlProfile.Points.Select(p=>new SurveyPoint{Distance=p.Distance,Elevation=p.Elevation}).ToList()});
  var unmarkedRows=JsonSerializer.Serialize(unmarked.Result.Points);Call(unmarked,"Generate",unmarked,new RoutedEventArgs());
  Check(JsonSerializer.Serialize(unmarked.Result.Points)==unmarkedRows&&Field<TextBlock>(unmarked,"message").Text.Contains("Разметьте"),"Unmarked generation gives actionable instructions and retains accepted rows");
  if(args.Contains("--sectors-preview"))
  {
   string sectorPreviewFolder=Environment.GetEnvironmentVariable("STVOR_UI_ARTIFACTS")??"analysis/roughness-0.10.8";Directory.CreateDirectory(sectorPreviewFolder);
   var shownProfile=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(markProfile))!;
   SectorMarkup.Mark(shownProfile,1,1,TerrainKind.Channel);SectorMarkup.Mark(shownProfile,3,3,TerrainKind.Island);
   foreach(var p in shownProfile.Points.Where(p=>p.SectionStart!=null))p.SectionStart!.RoughnessN=p.SectionStart.Kind==TerrainKind.Channel?.04:.06;
   shownProfile.DefaultSlope=.001;shownProfile.WaterLevel=102;
   shownProfile.Points[0].SectionStart!.Slope=.0008;
   string shownPath=Path.GetFullPath(Path.Combine(sectorPreviewFolder,"Пример-разметки.gidro"));
   WorkspaceFiles.Save(shownPath,new(){Charts=new(){[0]=shownProfile}});
   void Render(Window target,string name)
   {
    target.Show();target.UpdateLayout();
    var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)target.ActualWidth,(int)target.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(target);
    var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
    using(var stream=File.Create(Path.Combine(sectorPreviewFolder,name+".png")))encoder.Save(stream);
    target.Hide();
   }
   var shownMain=new MainWindow();shownMain.Loaded+=(_,_)=>Call(shownMain,"LoadWorkspace",shownPath);
   Render(shownMain,"main-sectors");
   shownMain.Show();shownMain.UpdateLayout();var mainMergedEditor=Field<object>(shownMain,"sectorEditor");
   var mainMergedProfile=Field<WorkspaceFile>(shownMain,"workspace").Charts[0];
   var mainN=ParameterInput(mainMergedEditor,mainMergedProfile.Points[1].Sector!,false);
   int undoBeforeMerged=Field<Stack<string>>(shownMain,"undo").Count;mainN.Focus();ChooseCoefficient(mainN,.065,preview:true);
   Check((bool)Call(shownMain,"ReadSettings",false,true,true)!,"Main form commits a focused merged input before saving");
   Near(mainMergedProfile.Points[1].SectionStart!.RoughnessN!.Value,.065,"Main roughness picker writes the sector owner");
   Check(Field<Stack<string>>(shownMain,"undo").Count==undoBeforeMerged+1&&JsonSerializer.Deserialize<EditorSnapshot>(Field<Stack<string>>(shownMain,"undo").Peek())!.Chart.Points[1].SectionStart!.RoughnessN==.04,"Merged parameter edit records one undo with the preceding sector value");
   string mergedSavePath=Path.GetFullPath(Path.Combine(sectorPreviewFolder,"Проверка-ввода.gidro"));WorkspaceFiles.Save(mergedSavePath,Field<WorkspaceFile>(shownMain,"workspace"));
   Near(WorkspaceFiles.Load(mergedSavePath).Charts[0].Points[1].SectionStart!.RoughnessN!.Value,.065,"Production save/load retains the selected coefficient without per-row copies");shownMain.Hide();
   var shownField=new FieldWindow(new(){Profile=shownProfile});Render(shownField,"field-sectors");
   var actualGrid=Field<DataGrid>(shownField,"pointTable");
   shownField.Show();shownField.UpdateLayout();var actualEditor=Field<object>(shownField,"sectorEditor");
   var mergedInputs=Visuals<TextBox>(ParameterTable(actualEditor)).Where(t=>t.DataContext is SectorMarker).ToArray();
   Check(mergedInputs.Length==10,"Five visible sectors have exactly one n and one slope input each");
   Check(ParameterInput(actualEditor,shownField.Result.Profile.Points[0].Sector!,true).Text=="0.0008","Small fractional slopes display in full precision in merged cells");
   var actualPoint=shownField.Result.Profile.Points[1];var editBox=ParameterInput(actualEditor,actualPoint.Sector!,true);
   var mergedFrame=(Border)editBox.Parent;
   var firstChannelRow=(DataGridRow)actualGrid.ItemContainerGenerator.ContainerFromItem(actualPoint);
   Check(mergedFrame.ActualHeight>firstChannelRow.ActualHeight*1.5,"Channel parameter cell physically spans its two point rows");
   Check(actualGrid.Columns[3].IsReadOnly&&actualGrid.Columns[4].IsReadOnly&&(actualGrid.Columns[4].GetCellContent(shownField.Result.Profile.Points[2]) as TextBlock)?.Text=="","Underlying row cells have no duplicate parameter editors or values");
   Check(!ReferenceEquals(ParameterInput(actualEditor,shownField.Result.Profile.Points[0].Sector!,false),ParameterInput(actualEditor,shownField.Result.Profile.Points[5].Sector!,false)),"Left and right floodplains remain separate merged inputs");
   editBox.Focus();editBox.Text="0,0025";Press(editBox,System.Windows.Input.Key.Enter);
   Near(actualPoint.SectionStart!.Slope!.Value,.0025,"Actual slope cell stores a fraction directly without multiplying or dividing by 1000");
   Near(shownField.Result.Profile.Points[2].Sector!.EffectiveSlope!.Value,.0025,"Merged slope entry applies to every row of its channel");
   editBox.Text="";Press(editBox,System.Windows.Input.Key.Enter);
   Check(actualPoint.Sector!.Slope==null&&editBox.Text=="0.001","Clearing a merged slope restores the common fractional slope");
   var nEditor=ParameterInput(actualEditor,actualPoint.Sector!,false);double originalN=actualPoint.Sector!.RoughnessN!.Value;
   Check(nEditor.IsReadOnly&&!editBox.IsReadOnly,"Roughness is chosen from the table while fractional slope retains manual entry");
   editBox.Focus();editBox.Text="abc";Press(editBox,System.Windows.Input.Key.Enter);
   Check(actualPoint.Sector!.Slope==null&&(bool)actualEditor.GetType().GetProperty("HasPending")!.GetValue(actualEditor)!,"Invalid merged slope stays pending and does not replace the sector parameter");
   Check(!(bool)actualEditor.GetType().GetMethod("CommitParameters")!.Invoke(actualEditor,null)!,"Invalid merged input blocks committing the form");
   Press(editBox,System.Windows.Input.Key.Escape);
   Check(editBox.Text=="0.001"&&!(bool)actualEditor.GetType().GetProperty("HasPending")!.GetValue(actualEditor)!,"Escape cancels invalid slope input without changing the sector");
   ChooseCoefficient(nEditor,null,cancel:true);Near(actualPoint.Sector!.RoughnessN!.Value,originalN,"Closing the picker preserves the current coefficient");
   foreach(double coefficient in new[]{.020,.025,.030,.040,.050,.065,.080,.100,.140,.200})
   {
    ChooseCoefficient(nEditor,coefficient);Near(actualPoint.Sector!.RoughnessN!.Value,coefficient,"Table choice applies to the sector");
    Near(shownField.Result.Profile.Points[2].Sector!.RoughnessN!.Value,coefficient,"All rows in the sector read the chosen coefficient");
    Near(shownField.Result.Profile.Points[0].Sector!.RoughnessN!.Value,.06,"Choosing channel roughness preserves the adjacent floodplain");
   }
   actualPoint.Sector!.RoughnessN=.055;
   ChooseCoefficient(nEditor,null,cancel:true);Near(actualPoint.Sector!.RoughnessN!.Value,.055,"Opening and cancelling preserves a legacy value absent from the table");
   ChooseCoefficient(nEditor,null);Check(actualPoint.Sector!.RoughnessN==null&&nEditor.Text=="","Clear removes the coefficient without selecting a replacement");
   ChooseCoefficient(nEditor,.050,keyboard:true);Near(actualPoint.Sector!.RoughnessN!.Value,.05,"Keyboard opens the same picker and applies the chosen coefficient");
   actualGrid.Columns[3].Width=100;shownField.UpdateLayout();
   Near(((Border)ParameterInput(actualEditor,actualPoint.Sector!,false).Parent).ActualWidth,100,"Merged input follows parameter-column resizing");
   shownField.Hide();shownField.Show();shownField.UpdateLayout();
   Check(ParameterInput(actualEditor,actualPoint.Sector!,false).Text=="0.05","Merged input remains attached after hiding and showing the window");
   actualGrid.CurrentCell=new DataGridCellInfo(actualPoint,actualGrid.Columns[0]);actualGrid.BeginEdit();actualGrid.UpdateLayout();
   TextBox? FindEditor(DependencyObject parent)
   {
    if(parent is TextBox found)return found;
    for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);i++){var foundChild=FindEditor(System.Windows.Media.VisualTreeHelper.GetChild(parent,i));if(foundChild!=null)return foundChild;}return null;
   }
   var pointLabelEditor=FindEditor(actualGrid.Columns[0].GetCellContent(actualPoint));
   Check(pointLabelEditor!=null,"Combined point/type cell retains an editable point label");pointLabelEditor!.Text="2а";
   Check(actualGrid.CommitEdit(DataGridEditingUnit.Cell,true)&&actualGrid.CommitEdit(DataGridEditingUnit.Row,true)&&actualPoint.Label=="2а","Editing the point label preserves normal table entry");
   Render(shownField,"field-merged-edited");
   shownField.Show();actualGrid.SelectedItems.Clear();actualGrid.SelectedItem=shownField.Result.Profile.Points[2];Call(actualEditor,"MarkSelection",TerrainKind.Channel);shownField.UpdateLayout();
   shownField.Dispatcher.Invoke(()=>shownField.UpdateLayout(),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
   var splitOwner=shownField.Result.Profile.Points[2].Sector!;
   Check(splitOwner.Kind==TerrainKind.Floodplain&&!ReferenceEquals(splitOwner,actualPoint.Sector),"Moving a water edge creates its own merged floodplain cells");
   var splitRow=(DataGridRow)actualGrid.ItemContainerGenerator.ContainerFromItem(shownField.Result.Profile.Points[2]);
   Check(Math.Abs(((Border)ParameterInput(actualEditor,splitOwner,false).Parent).ActualHeight-splitRow.ActualHeight)<=1/System.Windows.Media.VisualTreeHelper.GetDpi(splitRow).DpiScaleY,"Merged geometry shrinks to the newly marked one-row sector within device-pixel rounding");
   Near(actualPoint.Sector!.RoughnessN!.Value,.05,"Redrawing merged boundaries preserves the preceding channel parameter");Render(shownField,"merged-after-boundary");
   var manyProfile=new Project{WaterLevel=3,Datum=0,DefaultSlope=.001,Points=Enumerable.Range(0,1000).Select(i=>new SurveyPoint{Label=(i+1).ToString(),Distance=i,Elevation=2}).ToList()};
   SectorMarkup.Mark(manyProfile,100,400,TerrainKind.Channel);foreach(var p in manyProfile.Points.Where(p=>p.SectionStart!=null))p.SectionStart!.RoughnessN=.04;
   var scrollingField=new FieldWindow(new(){Profile=manyProfile});scrollingField.Show();scrollingField.UpdateLayout();
   var scrollingGrid=Field<DataGrid>(scrollingField,"pointTable");var scrollingEditor=Field<object>(scrollingField,"sectorEditor");
   scrollingGrid.ScrollIntoView(scrollingField.Result.Profile.Points[250]);scrollingField.UpdateLayout();
   var scrolledCell=ParameterInput(scrollingEditor,scrollingField.Result.Profile.Points[250].Sector!,false);
   Check(scrolledCell.Text=="0.04"&&((Border)scrolledCell.Parent).ActualHeight>scrollingGrid.RowHeight*2,"Merged channel cell is visible when its first row is far above the viewport");
   Check(Visuals<TextBox>(ParameterTable(scrollingEditor)).Count(t=>t.DataContext is SectorMarker)<=6&&Visuals<DataGridRow>(scrollingGrid).Count()<100,"Large surveys retain row virtualization and only visible-sector controls");
   Render(scrollingField,"merged-scrolled-channel");
   scrollingField.Show();scrollingGrid.Columns[2].Width=1200;scrollingField.UpdateLayout();
   var tableScroll=Visuals<ScrollViewer>(scrollingGrid).First();Check(tableScroll.ScrollableWidth>0,"Wide point column creates a real horizontal scrolling case");
   tableScroll.ScrollToHorizontalOffset(tableScroll.ScrollableWidth);scrollingField.UpdateLayout();
   var horizontalCell=ParameterInput(scrollingEditor,scrollingField.Result.Profile.Points[250].Sector!,false);
   Check(horizontalCell.Text=="0.04"&&((Border)horizontalCell.Parent).IsVisible,"Merged parameters remain editable after horizontal scrolling");
   double beforeWheel=tableScroll.VerticalOffset;
   horizontalCell.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,120){RoutedEvent=System.Windows.Input.Mouse.PreviewMouseWheelEvent});scrollingField.UpdateLayout();
   Check(tableScroll.VerticalOffset<beforeWheel,"Mouse wheel over a merged input scrolls the point table");
   Render(scrollingField,"merged-horizontal-scroll");
   var shownRating=new RatingWindow(new(){CalculationStep=1},shownProfile);Field<TabControl>(shownRating,"ratingTabs").SelectedIndex=1;Call(shownRating,"Generate",shownRating,new RoutedEventArgs());Render(shownRating,"rating-sectors");
   string banksPreviewPath=Path.GetFullPath(Path.Combine(sectorPreviewFolder,"Пример-границ.gidro"));
   WorkspaceFiles.Save(banksPreviewPath,new(){Charts=new(){[0]=banksProfile},Ratings=banksRating.Result});
   var shownBanks=new MainWindow();shownBanks.Loaded+=(_,_)=>Call(shownBanks,"LoadWorkspace",banksPreviewPath);Render(shownBanks,"banks-fixed");
   shownBanks.Show();var shownBanksGrid=(DataGrid)shownBanks.FindName("PointsGrid");
   var finalBank=Field<WorkspaceFile>(shownBanks,"workspace").Charts[0].Points[^1];
   shownBanksGrid.SelectedItems.Clear();shownBanksGrid.ScrollIntoView(finalBank);shownBanks.UpdateLayout();
   Check(((DataGridRow)shownBanksGrid.ItemContainerGenerator.ContainerFromItem(finalBank)).Background.ToString()==UiTheme.Brush("SectorFloodplain").ToString(),"Actual final WPF row uses the theme's floodplain background brush");Render(shownBanks,"banks-last-row");
  }
  var zProfile=new Project{WaterLevel=6,Points=[new(){Distance=0,Elevation=10},new(){Distance=10,Elevation=0},new(){Distance=20,Elevation=10}]};
  var zWindow=new RatingWindow(new RatingData{CalculationMethod=RatingCalculationMethod.Zheleznyakov,RoughnessN=.035,EnergySlope=.001,CalculationFrom=6,CalculationTo=7,CalculationStep=1},zProfile);
  var zMethod=Field<ComboBox>(zWindow,"method");
  var zItems=zMethod.Items.Cast<ComboBoxItem>().ToArray();zMethod.Items.Clear();foreach(var item in zItems.Reverse())zMethod.Items.Add(item);
  zMethod.SelectedItem=zItems.Single(item=>item.Tag is RatingCalculationMethod.Zheleznyakov);
  Call(zWindow,"Generate",zWindow,new RoutedEventArgs());
  Near(zWindow.Result.Points[0].Discharge,55.679115172085162,"Actual WPF Generate uses independent Zheleznyakov reference despite reordered catalog");
  Check(Field<TextBlock>(zWindow,"modelDescription").Text.Contains("C=a/2")&&Field<TextBlock>(zWindow,"modelDescription").Text.Contains("R=ω/P"),"Selected formula is explained next to its selector");
  string zAccepted=JsonSerializer.Serialize(zWindow.Result.Points);
  zMethod.SelectedItem=zItems.Single(item=>item.Tag is RatingCalculationMethod.Manning);
  Check(JsonSerializer.Serialize(zWindow.Result.Points)==zAccepted&&zWindow.Result.Points.All(p=>p.Source.Contains("Железнякова")),"Manual selection preserves existing row values and their Zheleznyakov provenance");
  zMethod.SelectedItem=zItems.Single(item=>item.Tag is RatingCalculationMethod.Zheleznyakov);
  var zReopened=new RatingWindow(JsonSerializer.Deserialize<RatingData>(JsonSerializer.Serialize(zWindow.Result))!,zProfile);
  Check(((ComboBoxItem)Field<ComboBox>(zReopened,"method").SelectedItem).Tag is RatingCalculationMethod.Zheleznyakov,"Reopening restores manual Zheleznyakov choice");
  string zPath=Path.Combine(Path.GetTempPath(),"gidro-zheleznyakov-"+Guid.NewGuid().ToString("N")+".gidro");
  try
  {
   var zWorkspace=new WorkspaceFile{Charts=new(){[0]=zProfile},Ratings=zWindow.Result};
   WorkspaceFiles.Save(zPath,zWorkspace);var loadedZ=WorkspaceFiles.Load(zPath);
   Check(loadedZ.Ratings.CalculationMethod==RatingCalculationMethod.Zheleznyakov&&JsonSerializer.Serialize(loadedZ.Ratings.Points)==zAccepted,"Production .gidro Save/Load preserves selected method, accepted numbers and row provenance");
  }
  finally{File.Delete(zPath);}
  Check(Field<DrawingPreview>(zWindow,"preview").Scene!.Entities.OfType<ScenePolyline>().Count(p=>p.Layer=="CURVE")==3,"Zheleznyakov table produces Q, area and mean-velocity previews");
  var automaticWindow=new RatingWindow(new RatingData{RoughnessN=.04,EnergySlope=.001},controlProfile);
  Check(Field<CheckBox>(automaticWindow,"rangeAutomatic").IsChecked==true,"New UI starts with automatic surveyed level range");
  Check(Field<TextBox>(automaticWindow,"fromInput").IsReadOnly&&Field<TextBox>(automaticWindow,"toInput").IsReadOnly,"Automatic range is displayed read-only");
  Near(double.Parse(Field<TextBox>(automaticWindow,"fromInput").Text,CultureInfo.InvariantCulture),100,"Automatic UI minimum is bed elevation");
  Near(double.Parse(Field<TextBox>(automaticWindow,"toInput").Text,CultureInfo.InvariantCulture),103,"Automatic UI maximum is lower edge elevation");
  Check(Field<TextBlock>(automaticWindow,"rangeInfo").Text.Contains("выделенных русел"),"Automatic range identifies row-marked channels");
  Field<TextBox>(automaticWindow,"stepInput").Text="0,7";
  Call(automaticWindow,"Generate",automaticWindow,new RoutedEventArgs());
  Check(automaticWindow.Result.Points.Count==6&&automaticWindow.Result.Points[0].Level==100&&automaticWindow.Result.Points[^1].Level==103,"Actual automatic Generate includes both surveyed boundaries despite unaligned step");
  string autoAccepted=JsonSerializer.Serialize(automaticWindow.Result.Points);
  Check(Field<TextBlock>(automaticWindow,"message").Text.Contains("граница съёмки"),"Successful automatic table explains its coverage limit");
  Field<TextBox>(automaticWindow,"query").Text="104";Call(automaticWindow,"Interpolate",automaticWindow,new RoutedEventArgs());
  Check(Field<TextBlock>(automaticWindow,"message").Text.Contains("морфоствора с обеих сторон")&&JsonSerializer.Serialize(automaticWindow.Result.Points)==autoAccepted,"Query above both table and survey gives actionable coverage warning without extrapolation");
  var autoCheck=Field<CheckBox>(automaticWindow,"rangeAutomatic");autoCheck.IsChecked=false;autoCheck.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
  Check(!Field<TextBox>(automaticWindow,"fromInput").IsReadOnly&&!Field<TextBox>(automaticWindow,"toInput").IsReadOnly,"Switching to manual mode enables editing");
  Field<TextBox>(automaticWindow,"toInput").Text="104";
  Call(automaticWindow,"Generate",automaticWindow,new RoutedEventArgs());
  Check(JsonSerializer.Serialize(automaticWindow.Result.Points)==autoAccepted&&Field<TextBlock>(automaticWindow,"message").Text.Contains("не выполнен"),"Insufficient coverage reports incomplete calculation and preserves accepted rows");
  autoCheck.IsChecked=true;autoCheck.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
  Check(automaticWindow.Result.AutomaticLevelRange==true&&JsonSerializer.Serialize(automaticWindow.Result.Points)==autoAccepted,"Re-enabling automatic mode keeps accepted evidence untouched");
  var autoReopened=new RatingWindow(JsonSerializer.Deserialize<RatingData>(JsonSerializer.Serialize(automaticWindow.Result))!,controlProfile);
  Check(Field<CheckBox>(autoReopened,"rangeAutomatic").IsChecked==true,"Automatic UI mode survives reopening with populated limits");
  var shortenedProfile=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(controlProfile))!;shortenedProfile.Points[^1].Elevation=102;
  var refreshedRange=new RatingWindow(JsonSerializer.Deserialize<RatingData>(JsonSerializer.Serialize(automaticWindow.Result))!,shortenedProfile);
  Check(Field<TextBox>(refreshedRange,"toInput").Text=="102"&&JsonSerializer.Serialize(refreshedRange.Result.Points)==autoAccepted,"Reopening automatic mode refreshes geometry limit while preserving accepted table");
  var measuredAboveSurvey=new RatingWindow(new RatingData{Points=[new(){Level=104,Discharge=20},new(){Level=105,Discharge=30}]},controlProfile);
  Field<TextBox>(measuredAboveSurvey,"query").Text="104,5";Call(measuredAboveSurvey,"Interpolate",measuredAboveSurvey,new RoutedEventArgs());
  Check(Field<TextBlock>(measuredAboveSurvey,"message").Text.Contains("линейная интерполяция"),"Survey limits do not invalidate independently supplied measured rating rows");
  Check(Field<CheckBox>(reopened,"rangeAutomatic").IsChecked==false,"Legacy explicit range reopens in manual mode");
  var autoPath=Path.Combine(Path.GetTempPath(),"gidro-auto-levels-"+Guid.NewGuid().ToString("N")+".gidro");
  try
  {
   WorkspaceFiles.Save(autoPath,new WorkspaceFile{Charts=new(){[0]=controlProfile},Ratings=automaticWindow.Result});
   var autoLoaded=WorkspaceFiles.Load(autoPath);
   Check(autoLoaded.Ratings.AutomaticLevelRange==true&&JsonSerializer.Serialize(autoLoaded.Ratings.Points)==autoAccepted,"Production file roundtrip retains automatic range and accepted evidence");
  }
  finally{File.Delete(autoPath);}
  var channelProfile=new Project{WaterLevel=101.5,Points=JsonSerializer.Deserialize<List<SurveyPoint>>(JsonSerializer.Serialize(controlProfile.Points))!};
  channelProfile.Points[0].SectionStart=null;channelProfile.Points[0].BoundaryMark=null;
  var legacyChannelData=new RatingData{EnergySlope=.001,Sections=[new(){Name="Левая пойма",Kind=SectionKind.LeftFloodplain,Left=0,Right=2,RoughnessN=.05},new(){Name="Русло",Kind=SectionKind.Channel,Left=2,Right=4,RoughnessN=.04},new(){Name="Правая пойма",Kind=SectionKind.RightFloodplain,Left=4,Right=20,RoughnessN=.05}]};
  var channelWindow=new RatingWindow(legacyChannelData,channelProfile);
  Call(channelWindow,"RefreshSections",true);
  Near(double.Parse(Field<TextBox>(channelWindow,"fromInput").Text,CultureInfo.InvariantCulture),101,"Legacy interpolated boundary retains automatic channel minimum after row migration");
  Check(Field<TextBlock>(channelWindow,"rangeInfo").Text.Contains("выделенных русел"),"UI identifies explicit channel minimum");
  if(args.Contains("--automatic-levels-preview"))
  {
   var previewWindow=autoReopened;previewWindow.Show();previewWindow.UpdateLayout();
   var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)previewWindow.ActualWidth,(int)previewWindow.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(previewWindow);
   var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
   using(var stream=File.Create("analysis/automatic-levels-0.9.5/automatic-levels-preview.png"))encoder.Save(stream);
   previewWindow.Hide();
  }
  if(args.Contains("--zheleznyakov-preview"))
  {
   var previewWindow=new RatingWindow(JsonSerializer.Deserialize<RatingData>(JsonSerializer.Serialize(zWindow.Result))!,zProfile){Width=1420,Height=880};
   Field<TabControl>(previewWindow,"ratingTabs").SelectedIndex=1;
   previewWindow.Show();previewWindow.UpdateLayout();
   var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)previewWindow.ActualWidth,(int)previewWindow.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(previewWindow);
   var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
   using(var stream=File.Create("analysis/zheleznyakov-0.9.3/selector-preview.png"))encoder.Save(stream);
   previewWindow.Hide();
  }
  if(args.Contains("--linked-preview"))
  {
   string linkedFolder=Path.GetFullPath("analysis/linked-charts-0.10.7");Directory.CreateDirectory(linkedFolder);
   string linkedFixture=Path.Combine(linkedFolder,"Связанные-графики.gidro");
   var exampleRatings=new RatingData{Points=RatingEngine.GenerateAutomatic(controlProfile,.25,.04,.001,RatingCalculationMethod.Manning)};
   var fixtureDocument=new WorkspaceFile{Charts=new(){[0]=controlProfile},Ratings=exampleRatings,FieldObservations=[new(){Station=6,DepthFraction=.2,Velocity=.8},new(){Station=6,DepthFraction=.6,Velocity=1.2},new(){Station=6,DepthFraction=.8,Velocity=1.1},new(){Station=14,DepthFraction=.2,Velocity=1.3},new(){Station=14,DepthFraction=.6,Velocity=1.5},new(){Station=14,DepthFraction=.8,Velocity=1.4}],FieldMethod=VerticalVelocityMethod.ThreePoint02_06_08};
   WorkspaceFiles.Save(linkedFixture,fixtureDocument);
   var visibleLinked=new MainWindow();visibleLinked.Loaded+=(_,_)=>Call(visibleLinked,"LoadWorkspace",linkedFixture);visibleLinked.Show();visibleLinked.UpdateLayout();
   foreach(int id in new[]{2,3,4,6,5})
   {
    ((ListBox)visibleLinked.FindName("ChartTypes")).SelectedIndex=id;visibleLinked.UpdateLayout();
    var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)visibleLinked.ActualWidth,(int)visibleLinked.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(visibleLinked);
    var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
    using(var stream=File.Create(Path.Combine(linkedFolder,"sidebar-"+id+".png")))encoder.Save(stream);
    DxfExport.Save((DrawingScene)Call(visibleLinked,"BuildCurrentScene")!,Path.Combine(linkedFolder,"sidebar-"+id+".dxf"));
   }
   visibleLinked.Hide();
  }
  var allChartsWindow=new MainWindow();
  void RenderAxisScene(DrawingScene scene,string name)
  {
   string folder=Path.GetFullPath("analysis/linked-charts-0.10.7");Directory.CreateDirectory(folder);
   var view=new DrawingPreview{Scene=scene};var frame=new Window{Width=1200,Height=800,Content=view,Title=name};frame.Show();frame.UpdateLayout();
   var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(view);
   var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
   using(var stream=File.Create(Path.Combine(folder,name+".png")))encoder.Save(stream);frame.Hide();
   DxfExport.Save(scene,Path.Combine(folder,name+".dxf"));
  }
  if(args.Contains("--profile-preview"))
  {
   var stations=new[]{0,19.2,31.7,40.1,47.2,47.3,47.4,47.5,47.6,47.7,47.8,50.9,56.8,65.2,101.4};
   var elevations=new[]{77,76,75,73,72.2,71.9,71.8,71.5,71.7,72,72.2,73,74,75,76};
   var profile=new Project{Title="Поперечный профиль",River="",WaterLevel=72.2,Datum=70,HorizontalScale=500,VerticalScale=100,
    Points=stations.Select((x,i)=>new SurveyPoint{Distance=x,Elevation=elevations[i]}).ToList()};
   SectorMarkup.Mark(profile,4,4,TerrainKind.Channel);SectorMarkup.Mark(profile,10,10,TerrainKind.Channel);SectorMarkup.Mark(profile,14,14,TerrainKind.Floodplain);
   foreach(var point in profile.Points.Where(p=>p.SectionStart!=null))point.SectionStart!.RoughnessN=point.SectionStart.Kind==TerrainKind.Channel?.04:.06;
   profile.DefaultSlope=.001;string source=JsonSerializer.Serialize(profile);var profileScene=Drawing.Build(profile);
   var exportedProfile=profileScene with{Entities=profileScene.Entities.Where(e=>!e.PreviewOnly).ToArray()};
   RenderAxisScene(profileScene,"profile-editor");RenderAxisScene(exportedProfile,"profile-export");
   string folder=Path.GetFullPath("analysis/linked-charts-0.10.7");var projectPath=Path.Combine(folder,"Пример-профиля.gidro");
   WorkspaceFiles.Save(projectPath,new(){Charts=new(){[0]=profile}});string dxfPath=Path.Combine(folder,"profile-project-export.dxf");DxfExport.Save(profile,dxfPath);
   string exportedText=File.ReadAllText(dxfPath);
   Check(exportedText.Contains("WATER_LEVEL")&&!exportedText.Contains("MORPH_SECTOR"),"Saved DXF contains the water callout without sector entities or layers");
   Check(JsonSerializer.Serialize(profile)==source,"Saving the profile to DXF preserves original morphology and hydraulic parameters");
   var restoredProfileFixture=WorkspaceFiles.Load(projectPath);Check(restoredProfileFixture.Charts[0].Points[4].BoundaryMark==PointBoundaryKind.WaterEdge&&restoredProfileFixture.Charts[0].Points[4].SectionStart!.RoughnessN==.04,"Saved project retains sector boundaries and roughness");
   foreach(var entity in profileScene.Entities)
   {
    var points=entity switch{SceneLine line=>new[]{line.Start,line.End},ScenePolyline poly=>poly.Points,SceneText text=>new[]{text.Position,new ScenePoint(text.Position.X+text.Text.Length*text.Height*.65,text.Position.Y+text.Height*1.3)},_=>Array.Empty<ScenePoint>()};
    Check(points.All(p=>p.X>=profileScene.Bounds.MinX&&p.X<=profileScene.Bounds.MaxX&&p.Y>=profileScene.Bounds.MinY&&p.Y<=profileScene.Bounds.MaxY),"Callout and profile geometry are within fitted bounds");
   }
  }
  Field<WorkspaceFile>(allChartsWindow,"workspace").Ratings.Points=[new(){Level=101,Discharge=0,Area=10,Width=0},new(){Level=102,Discharge=5,Area=15,Width=5},new(){Level=103,Discharge=10,Area=20,Width=10}];
  for(int chartId=0;chartId<7;chartId++)
  {
   Call(allChartsWindow,"SetCurrent",chartId);
   if(chartId<2){Call(allChartsWindow,"ImportText","0;101\n5;102\n10;103");((TextBox)allChartsWindow.FindName("WaterInput")).Text="102";Call(allChartsWindow,"RefreshDrawing");}
   else if(chartId==5)
   {Field<WorkspaceFile>(allChartsWindow,"workspace").FieldObservations=[new(){Station=0,DepthFraction=.6,Velocity=1}];Call(allChartsWindow,"RefreshDrawing");}
   else Call(allChartsWindow,"RefreshDrawing");
   var axisScene=((DrawingPreview)allChartsWindow.FindName("Preview")).Scene!;
   Check(axisScene!=null,$"Chart {chartId} has an actual main-window preview");
   if(chartId!=5)
   {
    var axis=axisScene!.Entities.OfType<SceneLine>().Single(l=>l.Layer=="AXES"&&l.Start.X==l.End.X&&Math.Abs(l.End.Y-l.Start.Y)>2);
    var line=axisScene.Entities.OfType<ScenePolyline>().Single(l=>l.Layer==(chartId<2?"BED":"CURVE"));
    double firstQuantity=chartId==3?10:0;
    Near(line.Points[0].X-axis.Start.X,firstQuantity*1000/Field<WorkspaceFile>(allChartsWindow,"workspace").Charts[chartId].HorizontalScale,$"Chart {chartId}: source data uses true zero on its X axis");
   }
   if(args.Contains("--axis-preview"))RenderAxisScene(axisScene!,"chart-"+chartId);
  }
  var aboveZeroData=new RatingData{Points=[new(){Level=101,Discharge=5,Area=10},new(){Level=102,Discharge=10,Area=15},new(){Level=103,Discharge=20,Area=20}]};
  RatingDrawing.AutoFit(aboveZeroData);var zeroPanels=RatingDrawing.Build(aboveZeroData,"");
  var panelAxes=zeroPanels.Entities.OfType<SceneLine>().Where(l=>l.Layer=="AXES"&&l.Start.X==l.End.X&&Math.Abs(l.End.Y-l.Start.Y)>2).OrderBy(l=>l.Start.X).ToArray();
  var panelLines=zeroPanels.Entities.OfType<ScenePolyline>().Where(l=>l.Layer=="CURVE").OrderBy(l=>l.Points[0].X).ToArray();
  Check(panelAxes.Length==3&&panelLines.Length==3,"Combined rating drawing retains three separate zero axes");
  double[] zeroDistances={5*1000/aboveZeroData.DischargeScale,10*1000/aboveZeroData.AreaScale,.5*1000/aboveZeroData.VelocityScale};
  for(int i=0;i<3;i++)Near(panelLines[i].Points[0].X-panelAxes[i].Start.X,zeroDistances[i],"Combined panel uses actual quantity relative to zero, including after layout translation");
  if(args.Contains("--axis-preview"))RenderAxisScene(zeroPanels,"combined-zero");
  var sectorOffsetProfile=new Project{WaterLevel=102,Datum=100,Points=[new(){Distance=17.5,Elevation=103},new(){Distance=22.5,Elevation=100},new(){Distance=27.5,Elevation=103}]};
  SectorMarkup.Mark(sectorOffsetProfile,0,0,TerrainKind.Channel);sectorOffsetProfile.DefaultSlope=.001;sectorOffsetProfile.Points[0].SectionStart!.RoughnessN=.04;
  var sectorOffsetWindow=new RatingWindow(new(),sectorOffsetProfile);Call(sectorOffsetWindow,"RefreshSections",true);
  var offsetScene=Field<DrawingPreview>(sectorOffsetWindow,"sectionPreview").Scene!;
  var offsetBoundary=offsetScene.Entities.OfType<SceneLine>().Where(l=>l.Layer=="SECTIONS").OrderBy(l=>l.Start.X).First();
  var offsetBed=offsetScene.Entities.OfType<ScenePolyline>().Single(l=>l.Layer=="BED");
  Near(offsetBoundary.Start.X,offsetBed.Points[0].X,"Sector overlay shares the profile coordinate origin when first station is positive");
  foreach(var boundary in offsetScene.Entities.OfType<SceneLine>().Where(l=>l.Layer is "SECTIONS" or "MORPH_SECTORS"))
   Near(boundary.End.Y,offsetBed.Points.Single(v=>Math.Abs(v.X-boundary.End.X)<1e-9).Y,"Both sector overlays stop at the terrain contour");
  if(args.Contains("--axis-preview"))RenderAxisScene(offsetScene,"sections-positive-start");
  var epureOriginBook=new FieldBook{Method=VerticalVelocityMethod.TwoPoint02_08,Profile=new(){WaterLevel=10,Datum=7,Points=[new(){Distance=0,Elevation=8},new(){Distance=10,Elevation=8}]},
   Observations=[new(){Station=0,DepthFraction=.2,Velocity=1},new(){Station=0,DepthFraction=.8,Velocity=2},new(){Station=10,DepthFraction=.2,Velocity=3},new(){Station=10,DepthFraction=.8,Velocity=4}]};
  var epureOriginScene=EpureDrawing.Build(epureOriginBook,20);
  var epureZeroAxes=epureOriginScene.Entities.OfType<SceneLine>().Where(l=>l.Layer=="EPURE_AXES").OrderBy(l=>l.Start.X).ToArray();
  var epureOriginLines=epureOriginScene.Entities.OfType<ScenePolyline>().Where(l=>l.Layer=="EPURE").OrderBy(l=>l.Points[0].X).ToArray();
  Check(epureZeroAxes.Length==2&&epureOriginLines.Length==2,"Two measured verticals retain their own zero velocity axes");
  Near(epureOriginLines[0].Points[0].X-epureZeroAxes[0].Start.X,20,"First epure uses actual velocity from zero");
  Near(epureOriginLines[1].Points[0].X-epureZeroAxes[1].Start.X,60,"Second epure uses actual velocity from zero after layout translation");
  if(args.Contains("--axis-preview"))RenderAxisScene(epureOriginScene,"epures-zero");
  Console.WriteLine($"PASS: {assertions} desktop integration assertions (all chart zero axes, combined panel coordinates, sector overlay, Zheleznyakov selection/generation/persistence, workspace load/roundtrip, axis migration, exact editor numbers, numeric parsing, invalid-event recovery, previews, accepted-table preservation). File dialogs and AutoCAD are not covered.");
 }
}
