using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GidrNext;

public sealed class WorkspaceFile
{
    public string? Format { get; set; }
    public AquSource? Aqu { get; set; }
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalData { get; set; }
    public int Version { get; set; } = 1;
    public int ActiveChart { get; set; }
    public Dictionary<int, Project> Charts { get; set; } = new();
    public List<VelocityObservation> FieldObservations { get; set; } = new();
    public VerticalVelocityMethod FieldMethod { get; set; } = VerticalVelocityMethod.OnePoint06;
    public RatingData Ratings { get; set; } = new(){AutomaticScale=true};
}
public sealed class EditorSnapshot
{
    public Project Chart {get;set;}=new();
    public List<VelocityObservation> Observations {get;set;}=new();
    public VerticalVelocityMethod Method {get;set;}
}

public partial class MainWindow : Window
{
    private WorkspaceFile workspace = new();
    private Project current = new();
    private ObservableCollection<SurveyPoint> points = new();
    private Stack<string> undo = new();
    private Stack<string> redo = new();
    private readonly Dictionary<int, (Stack<string> Undo, Stack<string> Redo)> histories = new();
    private string lastState = "", savedState = "", filePath = "";
    private bool loading = true;
    private int chartIndex;
    private readonly SectorGridEditor sectorEditor;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly string[] ChartNames = ["Поперечный профиль", "Продольный профиль", "Кривая расхода Q(H)", "Площадь сечения ω(H)", "Средняя скорость V(H)", "Эпюра скоростей", "Морфометрия B(H)"];
    private static readonly string[] XNames = ["Расстояние, м", "Расстояние, м", HeightReference.LevelAxis, HeightReference.LevelAxis, HeightReference.LevelAxis, "Глубина, м", HeightReference.LevelAxis];
    private static readonly string[] YNames = [HeightReference.ElevationAxis,HeightReference.ElevationAxis, "Расход Q, м³/с", "Площадь ω, м²", "Скорость V, м/с", "Скорость V, м/с", "Ширина B, м"];

    public MainWindow()
    {
        InitializeComponent();
        Icon = Ui.BrandIcon;
        NumericPresentation.SetQuantity(WaterInput,HydroQuantity.Level);NumericPresentation.SetQuantity(DatumInput,HydroQuantity.Level);
        InitializeDesign();
        sectorEditor=new(PointsGrid,()=>{if(!loading){current.Points=points.ToList();RecordChange();RefreshDrawing();}},text=>Status(text,true),SectorTableHost);
        SectorSettings.Children.Add(sectorEditor.Settings);
        VersionLabel.Text=$"Створ {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)} · КОНТУР UI";
        Width=Math.Min(1600,SystemParameters.WorkArea.Width-20);Height=Math.Min(940,SystemParameters.WorkArea.Height-20);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        timer.Tick += (_, _) => { timer.Stop(); RefreshDrawing(); };
        workspace.Charts[0] = CreateChart(0);
        SetCurrent(0);
        savedState = SerializeWorkspace();
        loading = false;
        RefreshDrawing();
        InputBindings.Add(new KeyBinding(ApplicationCommands.Save, new KeyGesture(Key.S, ModifierKeys.Control)));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, _) => SaveAll()));
        PreviewKeyDown += HandleShortcut;
        var arg = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault();
        if (arg != null && File.Exists(arg) && (arg.EndsWith(".gidrnext", StringComparison.OrdinalIgnoreCase) || arg.EndsWith(".gidro", StringComparison.OrdinalIgnoreCase) || arg.EndsWith(".aqu", StringComparison.OrdinalIgnoreCase)))
            Loaded += (_, _) => LoadWorkspace(arg);
    }

    private void RegisterShell(object sender, RoutedEventArgs e)
    {
        try
        {
            ShellIntegration.Register();
            Status("Ярлык «Створ» создан на рабочем столе. Файлы .gidro зарегистрированы; если Windows сохранила другую программу, выберите «Створ» через «Открыть с помощью».");
        }
        catch (Exception ex) { Status("Не удалось настроить ярлык и .gidro: " + ex.Message, true); }
    }

    private static Project CreateChart(int i)
    {
        var p = new Project { IsDraft=true,Title=ChartNames[i],River="",Datum=0,AutomaticScale=true,
            Kind=i<2?"Profile":i==5?"Velocity":"Curve",XAxisTitle=XNames[i],YAxisTitle=YNames[i],
            HorizontalScale=i<2?500:i==5?20:50,VerticalScale=i<2?100:i is 4 or 5?10:500 };
        if(i is 2 or 3 or 4 or 6)
        {
            p.XAxisTitle=YNames[i];p.YAxisTitle=HeightReference.LevelAxis;
            (p.HorizontalScale,p.VerticalScale)=(p.VerticalScale,p.HorizontalScale);
        }
        return p;
    }

    private string SerializeWorkspace() { workspace.ActiveChart = chartIndex; current.Points = points.ToList(); return JsonSerializer.Serialize(workspace, JsonOptions); }
    private void SetCurrent(int index)
    {
        // Hidden legacy X-Y data stays in the file; it is never mapped to another chart.
        if(index==7)index=0;
        showLegacyChart=false;
        loading = true;
        foreach (var p in points) p.PropertyChanged -= PointChanged;
        chartIndex = index;
        if (!workspace.Charts.TryGetValue(index, out var selected)) workspace.Charts[index] = selected = CreateChart(index);
        current = selected;
        points = new(current.Points);
        foreach (var p in points) p.PropertyChanged += PointChanged;
        DistanceColumn.Quantity=HeightReference.Quantity(current.XAxisTitle);ElevationColumn.Quantity=current.Kind=="Profile"?HydroQuantity.Level:HeightReference.Quantity(current.YAxisTitle);
        PointsGrid.ItemsSource = points;
        sectorEditor.Refresh(current,index==0);
        ChartTypes.SelectedIndex = index;
        TitleInput.Text = current.Title; RiverInput.Text = current.River;
        XAxisInput.Text = HeightReference.AxisLabel(current.XAxisTitle); YAxisInput.Text = HeightReference.AxisLabel(current.YAxisTitle);
        AutomaticScaleCheck.IsChecked=current.AutomaticScale==true;PaperChoice.SelectedIndex=current.PaperSize=="A4"?1:0;
        SmoothCurvesCheck.IsChecked=current.SmoothCurves;SmoothCurvesCheck.Visibility=HeightReference.IsLevelAxis(current.YAxisTitle)?Visibility.Visible:Visibility.Collapsed;
        ScaleXInput.Text = Editor(current.HorizontalScale); ScaleYInput.Text = Editor(current.VerticalScale);
        WaterInput.Text = Editor(current.WaterLevel); DatumInput.Text = Editor(current.Datum);
        WaterSettings.Visibility = current.Kind == "Profile" ? Visibility.Visible : Visibility.Collapsed;
        ProfileSheetButton.Visibility=index==0?Visibility.Visible:Visibility.Collapsed;
        DistanceColumn.Header = current.XAxisTitle; ElevationColumn.Header = current.YAxisTitle;
        ConfigureLinkedView();
        lastState = CaptureEditor(current,index);
        if (!histories.TryGetValue(index, out var history)) histories[index] = history = (new(), new());
        undo = history.Undo; redo = history.Redo;
        Preview.Fit();
        loading = false;
    }

    private static string F(double n) => HydroNumbers.Format(n);
    private static string Editor(double n) => n.ToString("R", CultureInfo.InvariantCulture);
    private static string Editor(double? n) => n.HasValue?Editor(n.Value):"";
    private static double Number(string text, string label)
    {
        if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v)) throw new InvalidDataException(label + ": введите конечное число.");
        return v;
    }

    private bool ReadSettings(bool showError = true, bool validatePoints = true, bool commitGrid = true)
    {
        try
        {
            if (commitGrid && !CommitGrid()) throw new InvalidDataException("Исправьте число в выделенной ячейке таблицы.");
            if(commitGrid)sectorEditor.ReadDefault();
            var sx = Number(ScaleXInput.Text, "Масштаб X"); var sy = Number(ScaleYInput.Text, "Масштаб Y");
            double? water = string.IsNullOrWhiteSpace(WaterInput.Text)?null:Number(WaterInput.Text, "Уровень воды"); var datum = Number(DatumInput.Text, "Условный горизонт");
            if (sx <= 0 || sy <= 0) throw new InvalidDataException("Масштабы должны быть больше нуля.");
            current.Title = TitleInput.Text; current.River = RiverInput.Text;
            current.XAxisTitle = XAxisInput.Text; current.YAxisTitle = YAxisInput.Text;
            current.HorizontalScale = sx; current.VerticalScale = sy; current.WaterLevel = water; current.Datum = datum;
            current.Points = points.ToList();
            current.IsDraft=points.Count<2;
            current.SmoothCurves=SmoothCurvesCheck.IsChecked==true;
            if(AutomaticScaleCheck.IsChecked==true)current.AutomaticScale=true;else if(current.AutomaticScale==true)current.AutomaticScale=false;
            current.PaperSize=PaperChoice.SelectedIndex==1?"A4":"A3";
            if (validatePoints)ProjectValidator.Validate(current,allowDraft:IsLinkedView&&!UsesLegacyChart);
            if(validatePoints&&current.AutomaticScale==true&&(!IsLinkedView||UsesLegacyChart)){ChartScale.Apply(current);ScaleXInput.Text=Editor(current.HorizontalScale);ScaleYInput.Text=Editor(current.VerticalScale);DatumInput.Text=Editor(current.Datum);}
            return true;
        }
        catch (Exception e) { if (showError) Status("Проверьте данные: " + e.Message, true); return false; }
    }

    private void RecordChange()
    {
        current.IsDraft=points.Count<2;
        var state = CaptureEditor(current,chartIndex);
        if (state == lastState) return;
        undo.Push(lastState); if (undo.Count > 30) { var keep = undo.Take(30).Reverse().ToArray(); undo.Clear(); foreach(var s in keep) undo.Push(s); }
        redo.Clear(); lastState = state;
    }
    private void PointChanged(object? sender, PropertyChangedEventArgs e) { if (!loading && !sectorEditor.IsUpdating && e.PropertyName is not (nameof(SurveyPoint.Sector) or nameof(SurveyPoint.SectorCaption))) { current.Points = points.ToList(); RecordChange(); timer.Stop(); timer.Start(); } }
    private void GridEditEnding(object sender, DataGridCellEditEndingEventArgs e) { Dispatcher.BeginInvoke(() => RefreshDrawing(), DispatcherPriority.Background); }
    private void SettingsChanged(object sender, RoutedEventArgs e) { if(!loading&&(ReferenceEquals(sender,ScaleXInput)&&ScaleXInput.Text!=Editor(current.HorizontalScale)||ReferenceEquals(sender,ScaleYInput)&&ScaleYInput.Text!=Editor(current.VerticalScale)||ReferenceEquals(sender,DatumInput)&&DatumInput.Text!=Editor(current.Datum)))AutomaticScaleCheck.IsChecked=false;if (!loading && ReadSettings(validatePoints:false)) { RecordChange(); RefreshDrawing(); } }
    private void AutoScaleChanged(object sender,RoutedEventArgs e){if(!loading&&ReadSettings(validatePoints:false)){RecordChange();RefreshDrawing();Preview.Fit();}}
    private void PickScale(object sender,RoutedEventArgs e){AutomaticScaleCheck.IsChecked=true;AutoScaleChanged(sender,e);}
    private void RefreshDrawing()
    {
        if (loading || HasErrors(PointsGrid) || !ReadSettings(validatePoints:false,commitGrid:false)) { if (!loading) { Preview.Scene = null; Metric1.Text = Metric2.Text = Metric3.Text = "—"; UpdateWorkspaceChrome(); } return; }
        try
        {
            ProjectCaption.Text = current.Title;
            PointCount.Text = $"ТОЧКИ · {points.Count}";
            Title = "Створ • " + current.Title + (SerializeWorkspace() == savedState ? "" : " *");
            sectorEditor.Refresh(current,chartIndex==0);
            if(IsLinkedView&&!UsesLegacyChart){RefreshLinkedView();return;}
            EmptyHint.Visibility=points.Count<2?Visibility.Visible:Visibility.Collapsed;
            if(points.Count<2)
            {
                Preview.Scene=null;Metric1.Text=Metric2.Text=Metric3.Text="—";
                EmptyHint.Text=points.Count==0?"Добавьте свои точки кнопкой «+», вставьте таблицу или откройте проект.":"Добавьте ещё одну точку для построения профиля или графика.";
                Status(points.Count==0?"Новый проект · данных пока нет. Введите измерения или откройте существующий файл.":"Введена 1 точка · для построения нужны минимум две.");
                return;
            }
            if(!ReadSettings(commitGrid:false))return;
            Preview.Scene = Drawing.Build(current,ratings:chartIndex==0?workspace.Ratings:null);
            if (current.Kind == "Profile"&&!current.WaterLevel.HasValue)
            {
                Metric1Label.Text="ПЛОЩАДЬ СЕЧЕНИЯ";Metric2Label.Text="ШИРИНА ПО ВОДЕ";Metric3Label.Text="МАКС. ГЛУБИНА";
                Metric1.Text=Metric2.Text=Metric3.Text="—";
                Status("Морфоствор построен. Введите уровень воды для отображения УВ и расчёта характеристик сечения.");
            }
            else if (current.Kind == "Profile")
            {
                var m = Hydraulics.Calculate(current);
                Metric1Label.Text = "ПЛОЩАДЬ СЕЧЕНИЯ"; Metric1.Text = HydroNumbers.Format(m.Area,HydroQuantity.Area) + " м²";
                Metric2Label.Text = "ШИРИНА ПО ВОДЕ"; Metric2.Text = HydroNumbers.Format(m.WetWidth,HydroQuantity.Width) + " м";
                Metric3Label.Text = "МАКС. ГЛУБИНА"; Metric3.Text = HydroNumbers.Format(m.MaxDepth,HydroQuantity.Depth) + " м";
                var openEdges = current.Points[0].Elevation < current.WaterLevel || current.Points[^1].Elevation < current.WaterLevel;
                Status(openEdges ? "Края профиля ниже воды: характеристики рассчитаны только в пределах введённого участка." : "Профиль проверен · геометрия по линейным отрезкам между промерами", openEdges);
            }
            else
            {
                Metric1Label.Text = "ТОЧЕК ГРАФИКА"; Metric1.Text = points.Count.ToString();
                Metric2Label.Text = "МИНИМУМ Y"; Metric2.Text = HydroNumbers.Format(points.Min(p => p.Elevation),HeightReference.Quantity(current.YAxisTitle));
                Metric3Label.Text = "МАКСИМУМ Y"; Metric3.Text = HydroNumbers.Format(points.Max(p => p.Elevation),HeightReference.Quantity(current.YAxisTitle));
                Status(current.SmoothCurves?"Сглаженная линия через исходные точки · без экстраполяции":"График по введённым X,Y · соединение отрезками без экстраполяции");
            }
            if(IsLinkedView)Status("Сохранённый график прежнего проекта. Для обновления откройте источник данных.");
            DistanceColumn.Header = current.XAxisTitle; ElevationColumn.Header = current.YAxisTitle;
            if (current.Title.Contains("ПРИМЕР")) Status("ДЕМОНСТРАЦИЯ · замените таблицу своими измерениями перед экспортом");
            Title = "Створ • " + current.Title + (SerializeWorkspace() == savedState ? "" : " *");
        }
        catch (Exception e) { Preview.Scene = null; Status(e.Message, true); }
        finally { UpdateWorkspaceChrome(); }
    }
    private void Status(string text, bool error = false) { StatusText.Text = text; StatusText.SetResourceReference(TextBlock.ForegroundProperty,error?"Kontur.Error":"Kontur.Muted"); }
    private void ChartTypeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || ChartTypes.SelectedIndex < 0 || ChartTypes.SelectedIndex == chartIndex) return;
        var next = ChartTypes.SelectedIndex;
        if (!ReadSettings(validatePoints:false)) { loading = true; ChartTypes.SelectedIndex = chartIndex; loading = false; return; }
        SetCurrent(next); RefreshDrawing();
    }
    private void AddPoint(object sender, RoutedEventArgs e)
    {
        if(IsLinkedView){Status("Изменяйте исходные данные кнопкой «Открыть источник».");return;}
        if (!ReadSettings(validatePoints:false)) return;
        var last = points.LastOrDefault(); var p = new SurveyPoint { Label = (points.Count + 1).ToString(), Distance = (last?.Distance ?? -1) + 1, Elevation = last?.Elevation ?? current.Datum };
        p.PropertyChanged += PointChanged; points.Add(p); current.Points = points.ToList(); RecordChange(); RefreshDrawing(); PointsGrid.ScrollIntoView(p);
    }
    private void RemovePoint(object sender, RoutedEventArgs e)
    {
        if(IsLinkedView){Status("Изменяйте исходные данные кнопкой «Открыть источник».");return;}
        if (PointsGrid.SelectedItem is not SurveyPoint p) { Status("Выберите строку для удаления."); return; }
        if(!sectorEditor.CommitParameters())return;
        p.PropertyChanged -= PointChanged; points.Remove(p); current.Points = points.ToList(); RecordChange(); RefreshDrawing();
    }
    private void ImportText(string text)
    {
        if(IsLinkedView)throw new ValidationException("Откройте Q(H) или полевые измерения и вставьте данные в источник.");
        if(!sectorEditor.CommitParameters())throw new ValidationException("Исправьте значение в объединённой ячейке либо отмените ввод клавишей Esc.");
        if (!ReadSettings(validatePoints:false, commitGrid:false)) return;
        var imported = CsvImport.Parse(text, current.WaterLevel, false, current.Kind);
        PointsGrid.CancelEdit(DataGridEditingUnit.Cell); PointsGrid.CancelEdit(DataGridEditingUnit.Row);
        foreach(var p in points) p.PropertyChanged -= PointChanged;
        points = new(imported); current.Points = imported;
        foreach(var p in points) p.PropertyChanged += PointChanged;
        DistanceColumn.Quantity=HeightReference.Quantity(current.XAxisTitle);ElevationColumn.Quantity=current.Kind=="Profile"?HydroQuantity.Level:HeightReference.Quantity(current.YAxisTitle);
        PointsGrid.ItemsSource = points;
        current.Title = current.Title.Replace(" · ПРИМЕР", ""); TitleInput.Text = current.Title;
        if (current.River == "Демонстрационные данные") { current.River = ""; RiverInput.Text = ""; }
        RecordChange(); RefreshDrawing(); Preview.Fit(); Status($"Импортировано {points.Count} точек. Проверьте названия осей и масштабы.");
    }
    private void PasteData(object sender, RoutedEventArgs e) { try { ImportText(Clipboard.GetText()); } catch(Exception ex) { MessageBox.Show(this, ex.Message, "Импорт таблицы", MessageBoxButton.OK, MessageBoxImage.Warning); } }
    private void ImportCsv(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Таблица CSV / TSV / TXT|*.csv;*.tsv;*.txt|Все файлы|*.*", Title = "Две колонки: X и Y; разделитель — табуляция, ; или ," };
        if (dialog.ShowDialog(this) != true) return;
        try {
            if(new FileInfo(dialog.FileName).Length > 4_000_000) throw new InvalidDataException("Таблица больше 4 МБ. Разделите её на части.");
            string text;
            try { text = File.ReadAllText(dialog.FileName, new UTF8Encoding(false,true)); }
            catch(DecoderFallbackException) { text = File.ReadAllText(dialog.FileName, Encoding.GetEncoding(1251)); }
            ImportText(text);
        } catch(Exception ex) { MessageBox.Show(this, ex.Message, "Импорт таблицы", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private bool SaveAll()
    {
        try {
        if (!ReadSettings(validatePoints:false)) return false;
        ValidateMaterials(workspace);
        var dialog = new SaveFileDialog { Filter = "Проект Створ|*.gidro", DefaultExt = ".gidro", AddExtension = true, FileName = string.IsNullOrEmpty(filePath) ? "Графики.gidro" : Path.ChangeExtension(Path.GetFileName(filePath), ".gidro"), InitialDirectory = string.IsNullOrEmpty(filePath) ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : Path.GetDirectoryName(filePath) };
        if (dialog.ShowDialog(this) != true) return false;
        workspace.ActiveChart=chartIndex; current.Points=points.ToList(); WorkspaceFiles.Save(dialog.FileName,workspace); filePath = dialog.FileName; savedState = SerializeWorkspace(); FileLabel.Text = Path.GetFileName(filePath); RefreshDrawing(); Status("Сохранены все открытые графики: " + filePath); ShowToast("Проект сохранён",Path.GetFileName(filePath)); return true; }
        catch(Exception e) { MessageBox.Show(this, e.Message,"Сохранение",MessageBoxButton.OK, MessageBoxImage.Error); return false; }
    }
    private bool CanDiscard()
    {
        var committed = CommitGrid();
        if (committed && SerializeWorkspace() == savedState && !HasPendingSettings()) return true;
        var answer = MessageBox.Show(this,"Сохранить изменения всех графиков перед продолжением?", "Несохранённые изменения",MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
        return answer == MessageBoxResult.No || answer == MessageBoxResult.Yes && SaveAll();
    }
    private bool HasPendingSettings() => sectorEditor.HasPending || TitleInput.Text != current.Title || RiverInput.Text != current.River || XAxisInput.Text != current.XAxisTitle || YAxisInput.Text != current.YAxisTitle || ScaleXInput.Text != Editor(current.HorizontalScale) || ScaleYInput.Text != Editor(current.VerticalScale) || WaterInput.Text != Editor(current.WaterLevel) || DatumInput.Text != Editor(current.Datum);
    private bool CommitGrid() => sectorEditor.CommitParameters() && PointsGrid.CommitEdit(DataGridEditingUnit.Cell,true) && PointsGrid.CommitEdit(DataGridEditingUnit.Row,true) && !HasErrors(PointsGrid);
    private static bool HasErrors(DependencyObject node)
    {
        if (Validation.GetHasError(node)) return true;
        for (int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++) if (HasErrors(VisualTreeHelper.GetChild(node,i))) return true;
        return false;
    }
    private void SaveProject(object sender, RoutedEventArgs e) { try { SaveAll(); } catch(Exception ex) { MessageBox.Show(this,ex.Message,"Сохранение"); } }
    private void NewProject(object sender,RoutedEventArgs e)
    {
        if(!CanDiscard())return;
        timer.Stop();histories.Clear();workspace=new();filePath="";
        workspace.Charts[0]=CreateChart(0);SetCurrent(0);
        AquInfoButton.Visibility=Visibility.Collapsed;FileLabel.Text="Новый проект";
        savedState=SerializeWorkspace();RefreshDrawing();
    }
    private void OpenProject(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog {Filter="Проекты Створ и Gidr83|*.gidro;*.gidrnext;*.aqu|Проект Створ|*.gidro|Gidr83 (импорт)|*.aqu|Проект прежней версии|*.gidrnext"};
        if(d.ShowDialog(this)==true) LoadWorkspace(d.FileName);
    }
    private void ShowAquInfo(object sender, RoutedEventArgs e)
    {
        if(workspace.Aqu is {} source) MessageBox.Show(this,source.FileName+"\nSHA-256: "+source.Sha256+"\n\n"+source.Report,"Источник AQU",MessageBoxButton.OK,MessageBoxImage.Information);
    }
    private void LoadWorkspace(string path)
    {
        try {
            bool imported = Path.GetExtension(path).Equals(".aqu", StringComparison.OrdinalIgnoreCase);
            bool recovered=false;
            WorkspaceFile doc;
            try { doc = imported ? AquImport.Load(path) : WorkspaceFiles.Load(path); }
            catch(Exception error) when(!imported&&File.Exists(path+".bak")&&(error is InvalidDataException or ValidationException or IOException))
            {
                if(MessageBox.Show(this,error.Message+"\n\nОткрыть предыдущую резервную копию .bak? Исходный файл не будет изменён.","Восстановление проекта",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
                doc=WorkspaceFiles.LoadBackup(path);recovered=true;
            }
            if (!CanDiscard()) return;
            AquInfoButton.Visibility=doc.Aqu==null?Visibility.Collapsed:Visibility.Visible;
            histories.Clear(); workspace = doc; SetCurrent(doc.ActiveChart); filePath = recovered?Path.Combine(Path.GetDirectoryName(path)!,Path.GetFileNameWithoutExtension(path)+"-восстановлено.gidro"):imported ? Path.ChangeExtension(path,".gidro") : path; savedState = imported||recovered ? "" : SerializeWorkspace(); FileLabel.Text = Path.GetFileName(filePath); RefreshDrawing();
            if(recovered)Status("Открыта резервная копия. Сохраните восстановленный проект под новым именем; исходный файл сохранён.");
            if(imported) MessageBox.Show(this,doc.Aqu!.Report,"Импорт AQU",MessageBoxButton.OK,MessageBoxImage.Information);
        } catch(Exception ex) { MessageBox.Show(this,ex.Message,"Открытие проекта",MessageBoxButton.OK,MessageBoxImage.Warning); }
    }
    private void ExportDxf(object sender, RoutedEventArgs e)
    {
        if(!ReadSettings()) return;
        DrawingScene scene;
        try{scene=BuildCurrentScene();}catch(Exception ex){Status(ex.Message,true);return;}
        var d = new SaveFileDialog {Filter="AutoCAD DXF 2000|*.dxf",FileName=string.Concat(current.Title.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c))+".dxf"};
        if(d.ShowDialog(this)!=true) return;
        try { DxfExport.Save(scene,d.FileName); Status("DXF сохранён: " + d.FileName); ShowToast("DXF сохранён",Path.GetFileName(d.FileName)); }
        catch(Exception ex) { MessageBox.Show(this,ex.Message,"Экспорт DXF",MessageBoxButton.OK,MessageBoxImage.Warning); }
    }
    private void FitDrawing(object sender, RoutedEventArgs e) => Preview.Fit();
    private void OpenProfileSheet(object sender,RoutedEventArgs e)
    {
        if(!ReadSettings(validatePoints:false))return;
        var dialog=new ProfileSheetWindow(current,workspace.Ratings){Owner=this};
        if(dialog.ShowDialog()!=true)return;
        current.ProfileSheet=dialog.Result;RecordChange();RefreshDrawing();Preview.Fit();
        Status("Настройки подвала и УВВ применены. Для сохранения оформления сохраните проект.");
    }
    private static void ValidateMaterials(WorkspaceFile document)
    {
        WorkspaceFiles.Validate(document);
    }
    private void OpenFields(object sender,RoutedEventArgs e)
    {
        if(!ReadSettings(validatePoints:false))return;
        if(!workspace.Charts.TryGetValue(0,out var profile))workspace.Charts[0]=profile=CreateChart(0);
        var d=new FieldWindow(new(){Profile=profile,Observations=workspace.FieldObservations,Method=workspace.FieldMethod},workspace.Ratings){Owner=this};
        if(d.ShowDialog()!=true)return;
        var old=CaptureEditor(profile,0);
        workspace.Charts[0]=d.Result.Profile;workspace.FieldObservations=d.Result.Observations;workspace.FieldMethod=d.Result.Method;
        int returnChart=chartIndex;
        SetCurrent(0);undo.Push(old);redo.Clear();if(returnChart==5)SetCurrent(5);RefreshDrawing();
        if(d.NewRatingPoint is RatingPoint added)
        {
            var existing=workspace.Ratings.Points.FirstOrDefault(p=>p.Level==added.Level);
            if(existing!=null)
            {
                if(MessageBox.Show(this,$"При H={HydroNumbers.Level(added.Level)} м уже есть Q={HydroNumbers.Flow(existing.Discharge)} м³/с. Заменить на Q={HydroNumbers.Flow(added.Discharge)} м³/с из полевых материалов?","Q=f(H)",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)workspace.Ratings.Points.Remove(existing);else return;
            }
            int insertion=workspace.Ratings.Points.FindIndex(p=>p.Level>added.Level);
            if(insertion<0)workspace.Ratings.Points.Add(added);else workspace.Ratings.Points.Insert(insertion,added);
            OpenRating(this,new RoutedEventArgs());
        }
    }
    private void OpenRating(object sender,RoutedEventArgs e)
    {
        if(!ReadSettings(validatePoints:false))return;
        var profile=workspace.Charts.GetValueOrDefault(0)??CreateChart(0);
        if(profile.Points.Count<2){Status("Сначала введите минимум две точки морфоствора в поперечном профиле или полевых измерениях.");return;}
        var d=new RatingWindow(workspace.Ratings,profile){Owner=this};
        if(d.ShowDialog()==true)AcceptRating(d.Result,d.SourceProfile);
    }
    private void AcceptRating(RatingData data,Project profile)
    {
        RatingEngine.Validate(data,false);ProjectValidator.Validate(profile);
        workspace.Ratings=data;workspace.Charts[0]=profile;SetCurrent(chartIndex);RefreshDrawing();
        Status("Таблица Q(H) принята. Графики Q(H), ω(H), V(H), B(H) используют её данные. Сохраните проект.");
    }
    private string CaptureEditor(Project p,int index)=>JsonSerializer.Serialize(new EditorSnapshot {Chart=p,Observations=index==0?workspace.FieldObservations:new(),Method=workspace.FieldMethod},JsonOptions);
    private void HandleShortcut(object sender, KeyEventArgs e)
    {
        if(Keyboard.Modifiers != ModifierKeys.Control || e.Key is not (Key.Z or Key.Y)) return;
        // Text controls keep their local edit undo while focused.
        if(Keyboard.FocusedElement is TextBox tb && tb.IsKeyboardFocused) return;
        var source = e.Key == Key.Z ? undo : redo; var dest = e.Key == Key.Z ? redo : undo;
        if(source.Count==0) return;
        dest.Push(lastState); var s=source.Pop(); var snapshot=JsonSerializer.Deserialize<EditorSnapshot>(s)!;
        workspace.Charts[chartIndex]=snapshot.Chart;
        if(chartIndex==0){workspace.FieldObservations=snapshot.Observations;workspace.FieldMethod=snapshot.Method;}
        SetCurrent(chartIndex);
        RefreshDrawing(); e.Handled=true;
    }
    private void WindowClosing(object? sender, CancelEventArgs e) { if(!CanDiscard()) e.Cancel=true; }
}
