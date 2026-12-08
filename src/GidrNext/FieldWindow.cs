using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
namespace GidrNext;
public sealed class FieldWindow : Window
{
    public FieldBook Result {get;private set;}
    public RatingPoint? NewRatingPoint {get;private set;}
    readonly ObservableCollection<SurveyPoint> points;
    readonly ObservableCollection<VelocityObservation> observations;
    readonly DataGrid pointTable=Ui.Grid(),velocityTable=Ui.Grid(),resultTable=Ui.Grid();
    readonly SectorGridEditor sectorEditor;
    readonly DrawingPreview preview=new();
    readonly CheckBox automatic=new(){Content="Автомасштаб",Margin=new Thickness(0,8,12,8)};
    readonly CheckBox smooth=new(){Content="Сглаживать кривые",Margin=new Thickness(0,6,16,6)};
    readonly TextBlock message=Ui.Text("Измерения хранятся отдельно от вычисленных скоростей. Примите материалы, затем сохраните общий проект.",12,"#527888");
    readonly TextBox titleInput=Ui.Input("",360),riverInput=Ui.Input("",280),waterInput=Ui.Input("",110),datumInput=Ui.Input("",110),dateInput=Ui.Input("",130),velocityScale=Ui.Input("65",80);
    readonly ComboBox method=new(){ItemsSource=new[]{"Одна точка · 0,6H","Две точки · 0,2H и 0,8H","Три точки · 0,2H; 0,6H; 0,8H"},Width=285,Margin=new Thickness(0,0,12,0)};
    readonly CheckBox depthMode=new(){Content="Вторая колонка — глубина от уровня воды",Margin=new Thickness(5,7,5,7)};
    readonly string initial;
    readonly RatingData? sheetRatings;
    bool accepted;
    string displayedVelocityScale="65";
    public FieldWindow(FieldBook book,RatingData? ratings=null)
    {
        sheetRatings=ratings;
        Icon=Ui.BrandIcon;
        NumericPresentation.SetQuantity(waterInput,HydroQuantity.Level);NumericPresentation.SetQuantity(datumInput,HydroQuantity.Level);
        Title="Полевые измерения • Створ";Width=1410;Height=880;MinWidth=1020;MinHeight=720;SetResourceReference(BackgroundProperty,"Kontur.Background");WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Width=Math.Min(1410,SystemParameters.WorkArea.Width-20);Height=Math.Min(880,SystemParameters.WorkArea.Height-20);
        Result=JsonSerializer.Deserialize<FieldBook>(JsonSerializer.Serialize(book))!;initial=JsonSerializer.Serialize(Result);
        points=new(Result.Profile.Points);observations=new(Result.Observations);
        titleInput.Text=Result.Profile.Title;riverInput.Text=Result.Profile.River;dateInput.Text=Result.Profile.Date;waterInput.Text=N(Result.Profile.WaterLevel);datumInput.Text=N(Result.Profile.Datum);method.SelectedIndex=(int)Result.Method;
        automatic.IsChecked=Result.Profile.AutomaticScale==true;
        smooth.IsChecked=Result.Profile.SmoothCurves;
        var root=new DockPanel{Margin=new Thickness(22)};Content=root;
        var header=Ui.Row(Ui.Text("Полевые измерения",26),Ui.Button("Принять в проект",Apply,true),Ui.Button("Передать расход в Q(H)",Transfer));DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        var meta=Ui.Row(Ui.Field("Название створа",titleInput),Ui.Field("Водоток / объект",riverInput),Ui.Field("Дата",dateInput),Ui.Field("УВ, м БС 77 г.",waterInput),Ui.Field("УГ, м БС 77 г.",datumInput));DockPanel.SetDock(meta,Dock.Top);root.Children.Add(meta);
        DockPanel.SetDock(message,Dock.Bottom);root.Children.Add(message);
        var tabs=new TabControl{BorderThickness=new Thickness(0),SelectedIndex=0};root.Children.Add(tabs);
        var measured=new DockPanel{Margin=new Thickness(15)};var measuredTools=new StackPanel();measuredTools.Children.Add(Ui.Row(Ui.Button("+ Точка",AddPoint),Ui.Button("− Выбранная",RemovePoint),Ui.Button("Вставить промеры",PastePoints),Ui.Button("CSV…",ImportPoints)));measuredTools.Children.Add(depthMode);measuredTools.Children.Add(Ui.Text("Колонки: расстояние; отметка (либо глубина при выбранном флажке). Порядок промеров сохраняется; расстояния должны возрастать.",12,"#68818E"));DockPanel.SetDock(measuredTools,Dock.Top);measured.Children.Add(measuredTools);
        pointTable.Columns.Add(Ui.Column("Точка","Label",false,width:100));pointTable.Columns.Add(Ui.Column("Расстояние, м","Distance",width:180));pointTable.Columns.Add(Ui.Column("Дно, м БС 77 г.","Elevation",width:180));pointTable.ItemsSource=points;
        sectorEditor=new(pointTable,()=>TryCompute(),text=>message.Text=text);measuredTools.Children.Add(sectorEditor.Settings);sectorEditor.Refresh(Result.Profile,true);
        measured.Children.Add(sectorEditor.Table);tabs.Items.Add(new TabItem{Header="  1. Промеры  ",Content=measured});
        var speeds=new DockPanel{Margin=new Thickness(15)};var speedTools=new StackPanel();speedTools.Children.Add(Ui.Row(Ui.Field("Средняя скорость на вертикали",method),Ui.Button("Добавить вертикали",Seed),Ui.Button("+ Наблюдение",AddObservation),Ui.Button("− Строка",RemoveObservation),Ui.Button("Вставить скорости",PasteObservations)));
        speedTools.Children.Add(Ui.Text("Доли глубины отсчитываются вниз от поверхности воды. Введите скорость ИЛИ обороты/секунды и тарировочные a,b: v=a·N/t+b. Введённая скорость имеет приоритет. Угол α — к нормали створа, поправка cos(α) применяется только при явно заданном угле.",12,"#68818E"));speedTools.Children.Add(Ui.Text("Вставка с заголовками: Station;Fraction;Velocity;Turns;Seconds;A;B;Angle. Последние пять колонок необязательны. Пустые измерения остаются неизвестными.",11,"#68818E"));DockPanel.SetDock(speedTools,Dock.Top);speeds.Children.Add(speedTools);
        foreach(var c in new[]{Ui.Column("Ст. / расст., м","Station",width:125),Ui.Column("Доля H","DepthFraction",width:95),Ui.Column("v, м/с","Velocity",width:110),Ui.Column("Обороты N","Turns",width:110),Ui.Column("Время t, с","Seconds",width:110),Ui.Column("Тарировка a","CalibrationA",width:110),Ui.Column("Тарировка b","CalibrationB",width:110),Ui.Column("Угол α, °","CosineAngleDeg",width:100)})velocityTable.Columns.Add(c);
        velocityTable.ItemsSource=observations;speeds.Children.Add(velocityTable);tabs.Items.Add(new TabItem{Header="  2. Скорости  ",Content=speeds});
        var calculated=new DockPanel{Margin=new Thickness(15)};var calcTools=Ui.Row(Ui.Button("Рассчитать",Calculate,true),Ui.Text("Промеры и скоростные вертикали связываются по точному расстоянию от начала створа.",12,"#68818E"));DockPanel.SetDock(calcTools,Dock.Top);calculated.Children.Add(calcTools);
        var note=Ui.Text(FieldEngine.DischargeMethodDescription+". Это явно выбранная квадратура. Программа не применяет ледовые, шуговые и тросовые поправки автоматически.",12,"#68818E");DockPanel.SetDock(note,Dock.Bottom);calculated.Children.Add(note);
        resultTable.IsReadOnly=true;resultTable.Columns.Add(Ui.Column("Станция, м","Station",readOnly:true,width:160));resultTable.Columns.Add(Ui.Column("Глубина, м","Depth",readOnly:true,width:150));resultTable.Columns.Add(Ui.Column("Средняя скорость, м/с","AverageVelocity",readOnly:true,width:220));resultTable.Columns.Add(new DataGridTextColumn{Header="Недостающие доли H",Binding=new System.Windows.Data.Binding("MissingText"),Width=300});calculated.Children.Add(resultTable);tabs.Items.Add(new TabItem{Header="  3. Расход  ",Content=calculated});
        var epure=new DockPanel{Margin=new Thickness(15)};
        var epureTools=new StackPanel();
        epureTools.Children.Add(Ui.Row(Ui.Field("Скорость, мм / (м/с)",velocityScale),automatic,Ui.Button("Подобрать масштаб",(_,_)=>{automatic.IsChecked=true;TryCompute();preview.Fit();}),Ui.Button("Построить эпюры",Calculate,true),Ui.Button("Вписать",(_,_)=>preview.Fit()),Ui.Button("Экспорт DXF",Export)));
        epureTools.Children.Add(Ui.Row(smooth,Ui.Text("Сечение с изотахами, средние скорости и отдельная эпюра каждой СВ. Колесо — масштаб, перетаскивание — перемещение.",11,"#68818E")));
        DockPanel.SetDock(epureTools,Dock.Top);epure.Children.Add(epureTools);epure.Children.Add(preview);tabs.Items.Add(new TabItem{Header="  4. Эпюры  ",Content=epure});
        smooth.Click+=(_,_)=>TryCompute();
        automatic.Click+=(_,_)=>{TryCompute();preview.Fit();};datumInput.LostFocus+=(_,_)=>{if(datumInput.Text!=N(Result.Profile.Datum))automatic.IsChecked=false;};velocityScale.LostFocus+=(_,_)=>{if(velocityScale.Text!=displayedVelocityScale)automatic.IsChecked=false;};
        tabs.SelectionChanged+=(_,e)=>{if(ReferenceEquals(e.OriginalSource,tabs)&&IsLoaded)TryCompute();};
        Closing+=(_,e)=>{if(!accepted&&Changed()&&MessageBox.Show(this,"Закрыть раздел без принятия изменений?","Полевые измерения",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)e.Cancel=true;};
        Loaded+=(_,_)=>TryCompute();
    }
    static string N(double n)=>n.ToString("R",CultureInfo.InvariantCulture);
    static string N(double? n)=>n.HasValue?N(n.Value):"";
    double? ReadWater()=>string.IsNullOrWhiteSpace(waterInput.Text)?null:Ui.Number(waterInput,"Уровень воды");
    bool Commit()=>sectorEditor.CommitParameters()&&Ui.Commit(pointTable)&&Ui.Commit(velocityTable);
    void Read(bool allowDraft=false)
    {
        if(!Commit())throw new ValidationException("Исправьте значение в таблице.");
        sectorEditor.ReadDefault();
        Result.Profile.Points=points.ToList();Result.Observations=observations.ToList();Result.Profile.Title=titleInput.Text;Result.Profile.River=riverInput.Text;Result.Profile.Date=dateInput.Text;
        Result.Profile.IsDraft=points.Count<2;
        Result.Profile.WaterLevel=ReadWater();Result.Profile.Datum=Ui.Number(datumInput,"Условный горизонт");Result.Method=(VerticalVelocityMethod)method.SelectedIndex;
        Result.Profile.SmoothCurves=smooth.IsChecked==true;
        ProjectValidator.Validate(Result.Profile,allowDraft);
        if(automatic.IsChecked==true){Result.Profile.AutomaticScale=true;if(!Result.Profile.IsDraft){ChartScale.Apply(Result.Profile);datumInput.Text=N(Result.Profile.Datum);}}else if(Result.Profile.AutomaticScale==true)Result.Profile.AutomaticScale=false;
    }
    FieldResult Compute()
    {
        Read();var result=FieldEngine.Compute(Result);
        if(Result.Profile.AutomaticScale==true)
        {
            var values=result.Observations.Where(o=>o.EffectiveVelocity.HasValue).Select(o=>o.EffectiveVelocity!.Value).ToArray();
            double range=values.Length==0?0:Math.Max(0,values.Max())-Math.Min(0,values.Min());
            velocityScale.Text=N(range>0?1000/ChartScale.Denominator(range,65):65);
        }
        resultTable.ItemsSource=result.Stations.Select(s=>new{ s.Station,s.Depth,s.AverageVelocity,MissingText=s.Depth==0?"Сухая точка":s.MissingFractions.Count==0?"—":string.Join("; ",s.MissingFractions.Select(N))}).ToArray();
        preview.Scene=EpureDrawing.Build(Result,Ui.Number(velocityScale,"Масштаб скорости"),sheetRatings);
        displayedVelocityScale=velocityScale.Text;
        message.Text=$"ω={HydroNumbers.Format(result.Metrics.Area,HydroQuantity.Area)} м²; B={HydroNumbers.Format(result.Metrics.WetWidth,HydroQuantity.Width)} м; Q="+(result.Metrics.Discharge is double q?$"{HydroNumbers.Flow(q)} м³/с":"не определён — не хватает скоростей на промерных точках")+". "+result.MethodDescription;
        return result;
    }
    void TryCompute()
    {
        Result.Profile.Points=points.ToList();sectorEditor.Refresh(Result.Profile,true);
        if(points.Count<2){preview.Scene=null;resultTable.ItemsSource=null;message.Text="Введите свои промеры: добавьте минимум две точки или вставьте таблицу. Затем задайте уровень воды.";return;}
        try
        {
            Read();
            if(!Result.Profile.WaterLevel.HasValue)
            {
                preview.Scene=Drawing.Build(Result.Profile,ratings:sheetRatings);resultTable.ItemsSource=null;
                message.Text="Морфоствор построен. Задайте уровень воды для расчёта глубин, скоростей и расхода.";
            }
            else Compute();
        }
        catch(Exception ex){preview.Scene=null;resultTable.ItemsSource=null;message.Text=ex.Message;}
    }
    void Calculate(object sender,RoutedEventArgs e)=>TryCompute();
    void AddPoint(object sender,RoutedEventArgs e){if(!sectorEditor.CommitParameters()||!Ui.Commit(pointTable))return;var p=points.LastOrDefault();points.Add(new(){Label=(points.Count+1).ToString(),Distance=(p?.Distance??-1)+1,Elevation=p?.Elevation??Result.Profile.Datum});Result.Profile.Points=points.ToList();sectorEditor.Refresh(Result.Profile,true);}
    void RemovePoint(object sender,RoutedEventArgs e){if(pointTable.SelectedItem is SurveyPoint p&&sectorEditor.CommitParameters()){pointTable.CancelEdit();points.Remove(p);TryCompute();}}
    void ReplacePoints(string text)
    {
        if(!sectorEditor.CommitParameters())throw new ValidationException("Исправьте значение в объединённой ячейке либо отмените ввод клавишей Esc.");
        var water=ReadWater();var parsed=CsvImport.Parse(text,water,depthMode.IsChecked==true);pointTable.CancelEdit();points.Clear();foreach(var p in parsed)points.Add(p);
        titleInput.Text=titleInput.Text.Replace(" · ПРИМЕР","");if(riverInput.Text=="Демонстрационные данные")riverInput.Text="";TryCompute();preview.Fit();
    }
    void PastePoints(object sender,RoutedEventArgs e){try{ReplacePoints(Clipboard.GetText());}catch(Exception ex){message.Text=ex.Message;}}
    void ImportPoints(object sender,RoutedEventArgs e){var d=new OpenFileDialog{Filter="Таблицы CSV/TSV/TXT|*.csv;*.tsv;*.txt"};if(d.ShowDialog(this)!=true)return;try{if(new FileInfo(d.FileName).Length>4_000_000)throw new ValidationException("Таблица больше 4 МБ.");ReplacePoints(File.ReadAllText(d.FileName,Encoding.UTF8));}catch(Exception ex){message.Text=ex.Message;}}
    void Seed(object sender,RoutedEventArgs e)
    {
        try{Read();if(!Result.Profile.WaterLevel.HasValue)throw new ValidationException("Сначала задайте уровень воды.");double[] fractions=Result.Method switch{VerticalVelocityMethod.OnePoint06=>[.6],VerticalVelocityMethod.TwoPoint02_08=>[.2,.8],_=>[.2,.6,.8]};
            foreach(var p in points.Where(p=>p.Elevation<Result.Profile.WaterLevel))foreach(var f in fractions)if(!observations.Any(o=>o.Station==p.Distance&&o.DepthFraction==f))observations.Add(new(){Station=p.Distance,DepthFraction=f});
            message.Text="Добавлены строки для выбранного метода. Введите измеренные скорости или отсчёты с тарировкой.";
        }catch(Exception ex){message.Text=ex.Message;}
    }
    void AddObservation(object sender,RoutedEventArgs e){try{if(!Commit())return;var water=Ui.Number(waterInput,"УВ");var p=points.FirstOrDefault(p=>p.Elevation<water);if(p==null)throw new ValidationException("Нет затопленных точек профиля при заданном уровне воды.");observations.Add(new(){Station=p.Distance,DepthFraction=.6});}catch(Exception ex){message.Text=ex.Message;}}
    void RemoveObservation(object sender,RoutedEventArgs e){if(velocityTable.SelectedItem is VelocityObservation o){velocityTable.CancelEdit();observations.Remove(o);}}
    void PasteObservations(object sender,RoutedEventArgs e){try{var parsed=ObservationCsv.Parse(Clipboard.GetText());var probe=new FieldBook{Profile=new(){Points=points.ToList(),WaterLevel=Ui.Number(waterInput,"УВ"),Datum=Ui.Number(datumInput,"УГ")},Method=(VerticalVelocityMethod)method.SelectedIndex,Observations=parsed};FieldEngine.Compute(probe);velocityTable.CancelEdit();observations.Clear();foreach(var o in parsed)observations.Add(o);TryCompute();preview.Fit();}catch(Exception ex){message.Text=ex.Message;}}
    bool Changed(){if(!Commit()||sectorEditor.HasPending)return true;Result.Profile.Points=points.ToList();Result.Observations=observations.ToList();return JsonSerializer.Serialize(Result)!=initial||titleInput.Text!=Result.Profile.Title||riverInput.Text!=Result.Profile.River||dateInput.Text!=Result.Profile.Date||waterInput.Text!=N(Result.Profile.WaterLevel)||datumInput.Text!=N(Result.Profile.Datum)||(int)Result.Method!=method.SelectedIndex;}
    void Apply(object sender,RoutedEventArgs e){try{Read(allowDraft:true);if(!Result.Profile.IsDraft&&Result.Profile.WaterLevel.HasValue||Result.Observations.Count>0)FieldEngine.Compute(Result);accepted=true;DialogResult=true;}catch(Exception ex){message.Text=ex.Message;}}
    void Transfer(object sender,RoutedEventArgs e){try{var r=Compute();if(Result.Profile.WaterLevel>Math.Min(points[0].Elevation,points[^1].Elevation))throw new ValidationException("Профиль не охватывает весь поток при этом уровне. Продлите его до берегов.");if(r.Metrics.Discharge is not double q)throw new ValidationException("Не хватает скоростей для вычисления расхода. Заполните требуемые измерения.");NewRatingPoint=new(){Level=Result.Profile.WaterLevel!.Value,Discharge=q,Area=r.Metrics.Area,Width=r.Metrics.WetWidth,Source="Полевые материалы; "+Result.Profile.Date};accepted=true;DialogResult=true;}catch(Exception ex){message.Text=ex.Message;}}
    void Export(object sender,RoutedEventArgs e){try{Compute();var scene=preview.Scene!;var d=new SaveFileDialog{Filter="AutoCAD DXF|*.dxf",FileName="Эпюры.dxf"};if(d.ShowDialog(this)==true){DxfExport.Save(scene,d.FileName);message.Text="Сохранено: "+d.FileName;}}catch(Exception ex){message.Text=ex.Message;}}
}
