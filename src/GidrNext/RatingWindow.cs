using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;
namespace GidrNext;
public sealed class RatingWindow : Window
{
    public RatingData Result {get;private set;}
    public Project SourceProfile=>profile;
    readonly Project profile;
    readonly ObservableCollection<RatingPoint> rows;
    readonly DataGrid table=Ui.Grid();
    readonly TabControl ratingTabs=new();
    static readonly int[] designProbabilities=[1,2,3,5,10];
    readonly TextBox[] designInputs=designProbabilities.Select(_=>Ui.Input("",130)).ToArray();
    readonly TextBlock[] designLevels=designProbabilities.Select(_=>Ui.Text("—",18)).ToArray();
    readonly TextBlock[] designStates=designProbabilities.Select(_=>Ui.Text("",11,"#527888")).ToArray();
    readonly DrawingPreview preview=new();
    readonly TextBlock message=Ui.Text("Вводите измеренные H и Q. Пустая площадь остаётся неизвестной.",12,"#527888");
    readonly TextBox query=Ui.Input(""),fromInput=Ui.Input(""),toInput=Ui.Input(""),stepInput=Ui.Input("0.5"),titleInput=Ui.Input("",450);
    readonly ComboBox chart=new(){ItemsSource=new[]{"Все три графика","Q=f(H)","ω=f(H)","Vср=f(H)"},SelectedIndex=0,Width=185,Margin=new Thickness(0,0,12,0)};
    readonly TextBox hScale=Ui.Input("100",75),qScale=Ui.Input("1000",75),aScale=Ui.Input("1000",75),vScale=Ui.Input("10",75);
    readonly CheckBox automatic=new(){Content="Автомасштаб",Margin=new Thickness(0,8,12,8)};
    readonly CheckBox rangeAutomatic=new(){Content="Определять Hмин и Hмакс по морфоствору",Margin=new Thickness(0,4,0,8)};
    readonly TextBlock rangeInfo=Ui.Text("",11,"#8B5A18");
    readonly CheckBox smooth=new(){Content="Сглаживать кривые",Margin=new Thickness(0,4,12,8),ToolTip="Через исходные точки; числа в таблице и линейная интерполяция Q не меняются."};
    readonly ComboBox paper=new(){ItemsSource=new[]{"A3","A4"},Width=75,Margin=new Thickness(0,0,10,0)};
    readonly ComboBox method=new(){MinWidth=300,Margin=new Thickness(0,4,0,8)};
    readonly TextBlock modelDescription=Ui.Text("",11,"#68818E");
    readonly ObservableCollection<CalculationSection> sections;
    readonly DataGrid sectionTable=Ui.Grid(),sectionResults=Ui.Grid();
    readonly DrawingPreview sectionPreview=new();
    readonly TextBlock sectionError=Ui.Text("",12,"#B03535"),sectionSummary=Ui.Text("",12,"#527888");
    readonly TextBox sectionLevel=Ui.Input("",110);
    string initial;
    bool accepted;
    public RatingWindow(RatingData data,Project sourceProfile)
    {
        Icon=Ui.BrandIcon;
        foreach(var input in new[]{query,fromInput,toInput,sectionLevel})NumericPresentation.SetQuantity(input,HydroQuantity.Level);
        NumericPresentation.SetQuantity(stepInput,HydroQuantity.General);
        foreach(var input in designInputs)NumericPresentation.SetQuantity(input,HydroQuantity.Discharge);
        Title="Q=f(H) • Створ";Width=1420;Height=880;MinWidth=1050;MinHeight=720;SetResourceReference(BackgroundProperty,"Kontur.Background");WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Width=Math.Min(1420,SystemParameters.WorkArea.Width-20);Height=Math.Min(880,SystemParameters.WorkArea.Height-20);
        Result=JsonSerializer.Deserialize<RatingData>(JsonSerializer.Serialize(data))!;profile=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(sourceProfile))!;
        ProfileSectors.MigrateLegacy(profile,Result);rows=new(Result.Points);sections=new();
        if(SectorMarkup.HasMarkup(profile)){try{foreach(var s in ProfileSectors.Read(profile,false))sections.Add(s);}catch(ValidationException){}}
        sectionLevel.Text=profile.WaterLevel?.ToString("R",CultureInfo.InvariantCulture)??"";
        rangeAutomatic.IsChecked=Result.UsesAutomaticLevelRange;
        var initialRange=ProfileLevelRange.FromProfile(profile,sections);
        Result.CalculationFrom??=initialRange.Minimum;
        Result.CalculationTo??=initialRange.Maximum;
        Result.CalculationStep??=0.5;
        initial=JsonSerializer.Serialize(Result);titleInput.Text=Result.Title;hScale.Text=Result.LevelScale.ToString("R");qScale.Text=Result.DischargeScale.ToString("R");aScale.Text=Result.AreaScale.ToString("R");vScale.Text=Result.VelocityScale.ToString("R");
        automatic.IsChecked=Result.AutomaticScale??Result.Points.Count==0;paper.SelectedIndex=Result.PaperSize=="A4"?1:0;smooth.IsChecked=Result.SmoothCurves;
        fromInput.Text=Result.CalculationFrom.Value.ToString("R",CultureInfo.InvariantCulture);toInput.Text=Result.CalculationTo.Value.ToString("R",CultureInfo.InvariantCulture);stepInput.Text=Result.CalculationStep.Value.ToString("R",CultureInfo.InvariantCulture);
        foreach(var choice in new[]{RatingCalculationMethod.Manning,RatingCalculationMethod.Zheleznyakov,RatingCalculationMethod.Gidr83Method1})
        {
            var item=new ComboBoxItem{Content=RatingEngine.MethodName(choice),Tag=choice};method.Items.Add(item);
            if(choice==Result.CalculationMethod)method.SelectedItem=item;
        }
        UpdateModelDescription();
        var root=new DockPanel{Margin=new Thickness(22)};Content=root;
        var header=Ui.Row(Ui.Text("Q=f(H)",27),Ui.Button("Принять в проект",Apply,true),Ui.Button("Экспорт DXF",Export),WordButton("Таблица Q(H) в Word",false));DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        var desc=Ui.Text("H — отметка уровня воды в БС 77 г., м; по вертикали. Q(H), ω(H) и Vср(H) строятся в одном высотном диапазоне.",12,"#68818E");DockPanel.SetDock(desc,Dock.Top);root.Children.Add(desc);
        DockPanel.SetDock(message,Dock.Bottom);root.Children.Add(message);
        var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(555)});grid.ColumnDefinitions.Add(new(){Width=new GridLength(16)});grid.ColumnDefinitions.Add(new());root.Children.Add(grid);
        var left=new DockPanel();grid.Children.Add(left);
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);left.Children.Add(top);top.Children.Add(titleInput);top.Children.Add(Ui.Row(Ui.Button("+ Уровень",Add),Ui.Button("− Строка",Remove),Ui.Button("Вставить H;Q;ω;B",Paste)));
        var help=Ui.Text("Колонки из Excel: H, Q, затем необязательные ω и B. Без заголовка. Десятичный знак — точка или запятая.",11,"#68818E");top.Children.Add(help);
        table.Columns.Add(Ui.Column("H, м БС 77 г.","Level",width:110));table.Columns.Add(Ui.Column("Q, м³/с","Discharge",width:85));table.Columns.Add(Ui.Column("ω, м²","Area",width:85));table.Columns.Add(Ui.Column("Vср, м/с","MeanVelocity",readOnly:true,width:85));table.Columns.Add(Ui.Column("B, м","Width",width:75));table.Columns.Add(Ui.Column("Источник","Source",false,true,160));table.ItemsSource=rows;
        var options=new StackPanel();DockPanel.SetDock(options,Dock.Bottom);left.Children.Add(options);
        var forward=new StackPanel();forward.Children.Add(Ui.Row(Ui.Field("Найти Q при H, м БС 77 г.",query),Ui.Button("Интерполировать",Interpolate)));
        forward.Children.Add(Ui.Text("Линейная интерполяция выполняется только между измеренными уровнями. Несколько ветвей при одном H оформляйте раздельно.",11,"#68818E"));
        options.Children.Add(new Expander{Header="Дополнительно: расход по уровню",Content=forward,Margin=new Thickness(0,8,0,8)});
        var model=new StackPanel();model.Children.Add(Ui.Text("Расчёт по профилю",16));model.Children.Add(method);
        model.Children.Add(new Expander{Header="Формула и пояснения",Content=modelDescription,Margin=new Thickness(0,0,0,4)});
        model.Children.Add(Ui.Text("Границы, n и продольный уклон берутся из таблицы морфоствора. Изменяйте их в поперечном профиле или полевых измерениях.",11,"#527888"));
        model.Children.Add(rangeAutomatic);
        model.Children.Add(Ui.Row(Ui.Field("Hмин / от, м БС 77 г.",fromInput),Ui.Field("Hмакс / до, м БС 77 г.",toInput),Ui.Field("Шаг, м",stepInput)));
        model.Children.Add(rangeInfo);
        var modelOptions=new ScrollViewer{Content=model,MaxHeight=290,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var modelCard=new StackPanel();modelCard.Children.Add(modelOptions);modelCard.Children.Add(Ui.Button("Построить расчётную таблицу",Generate));
        options.Children.Add(Ui.Card(modelCard));left.Children.Add(table);
        var tabs=ratingTabs;Grid.SetColumn(tabs,2);grid.Children.Add(tabs);
        tabs.Items.Add(new TabItem{Header="Уровни по расходам",Content=BuildDesignPanel()});tabs.SelectedIndex=0;
        var right=new DockPanel();tabs.Items.Add(new TabItem{Header="Графики Q(H)",Content=right});tabs.Items.Add(new TabItem{Header="Участки и профиль",Content=BuildSectionsPanel()});var tools=Ui.Row(chart,Ui.Button("Обновить",Refresh),Ui.Button("Вписать",(_,_)=>preview.Fit()));DockPanel.SetDock(tools,Dock.Top);right.Children.Add(tools);
        var autoTools=Ui.Row(automatic,paper,Ui.Button("Подобрать масштаб",(_,_)=>{automatic.IsChecked=true;TryRefresh();preview.Fit();}));DockPanel.SetDock(autoTools,Dock.Top);right.Children.Add(autoTools);
        DockPanel.SetDock(smooth,Dock.Top);right.Children.Add(smooth);smooth.Click+=(_,_)=>TryRefresh();
        var scales=Ui.Row(Ui.Field("H · 1:",hScale),Ui.Field("Q · 1:",qScale),Ui.Field("ω · 1:",aScale),Ui.Field("V · 1:",vScale));DockPanel.SetDock(scales,Dock.Top);right.Children.Add(scales);right.Children.Add(preview);
        chart.SelectionChanged+=(_,_)=>TryRefresh();table.CellEditEnding+=(_,e)=>{if(e.EditAction==DataGridEditAction.Commit&&e.Row.Item is RatingPoint point)point.SectionResults.Clear();Dispatcher.BeginInvoke(()=>TryRefresh());};
        method.SelectionChanged+=(_,_)=>{if(method.SelectedItem is null)return;UpdateModelDescription();TryRefresh();RefreshSections();};
        rangeAutomatic.Click+=(_,_)=>{try{UpdateLevelRange();TryRefresh();}catch(Exception ex){rangeInfo.Text=ex.Message;}};
        automatic.Click+=(_,_)=>{TryRefresh();preview.Fit();};paper.SelectionChanged+=(_,_)=>{TryRefresh();preview.Fit();};
        foreach(var box in new[]{hScale,qScale,aScale,vScale})box.LostFocus+=(_,_)=>{if(!IsLoaded)return;double stored=ReferenceEquals(box,hScale)?Result.LevelScale:ReferenceEquals(box,qScale)?Result.DischargeScale:ReferenceEquals(box,aScale)?Result.AreaScale:Result.VelocityScale;if(box.Text!=stored.ToString("R"))automatic.IsChecked=false;TryRefresh();};
        Closing+=(_,e)=>{if(!accepted&&Changed()&&MessageBox.Show(this,"Закрыть раздел без принятия изменений?","Q=f(H)",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)e.Cancel=true;};
        Loaded+=(_,_)=>TryRefresh();
        try{UpdateLevelRange();}catch(Exception ex){rangeInfo.Text=ex.Message;}
        UpdateDesignLevels();
    }
    UIElement BuildDesignPanel()
    {
        var panel=new StackPanel{Margin=new Thickness(16)};
        panel.Children.Add(Ui.Text("Найти уровни по заданным расходам",22));
        panel.Children.Add(Ui.Text("Введите ранее рассчитанные Q₁%, Q₂%, Q₃%, Q₅%, Q₁₀% в м³/с. Уровни H находятся по таблице Q(H) слева, в метрах БС 77 г.",13));
        var grid=new Grid{Margin=new Thickness(0,12,0,12)};
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(65)});grid.ColumnDefinitions.Add(new(){Width=new GridLength(150)});grid.ColumnDefinitions.Add(new());
        grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        void Cell(UIElement element,int row,int column){Grid.SetRow(element,row);Grid.SetColumn(element,column);grid.Children.Add(element);}
        Cell(Ui.Text("P, %",12),0,0);Cell(Ui.Text("Расход Q, м³/с",12),0,1);Cell(Ui.Text("Уровень H, м БС 77 г.",12),0,2);
        double?[] values=[Result.DesignDischarges?.Q1,Result.DesignDischarges?.Q2,Result.DesignDischarges?.Q3,Result.DesignDischarges?.Q5,Result.DesignDischarges?.Q10];
        for(int i=0;i<designProbabilities.Length;i++)
        {
            grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
            Cell(Ui.Text(designProbabilities[i]+"%",18),i+1,0);
            designInputs[i].Text=values[i]?.ToString("R",CultureInfo.CurrentCulture)??"";
            designInputs[i].VerticalAlignment=VerticalAlignment.Top;designInputs[i].VerticalContentAlignment=VerticalAlignment.Center;designInputs[i].MinHeight=32;
            System.Windows.Automation.AutomationProperties.SetAutomationId(designInputs[i],$"DesignQ{designProbabilities[i]}");
            designInputs[i].TextChanged+=(_,_)=>UpdateDesignLevels();Cell(designInputs[i],i+1,1);
            var result=new StackPanel{Margin=new Thickness(0,0,0,8)};result.Children.Add(designLevels[i]);result.Children.Add(designStates[i]);Cell(result,i+1,2);
        }
        panel.Children.Add(Ui.Card(grid));
        panel.Children.Add(Ui.Row(Ui.Button("Найти уровни",CalculateDesign,true),Ui.Button("Вставить расходы",PasteDesign)));
        panel.Children.Add(Ui.Text("Из Excel: пять значений Q сверху вниз для 1%, 2%, 3%, 5%, 10%; либо две колонки P;Q без заголовка. Прежние четыре значения принимаются для 1%, 2%, 5%, 10% — строка 3% остаётся пустой. Десятичный знак — точка или запятая.",11,"#68818E"));
        panel.Children.Add(Ui.Row(Ui.Button("Копировать P;Q;H",CopyDesign),WordButton("P–Q–H в Word",true)));
        panel.Children.Add(Ui.Text("Линейная интерполяция: H = Hₐ + (Hᵦ − Hₐ) · (Q − Qₐ) / (Qᵦ − Qₐ). Сглаживание графика на результат не влияет. Расходы сохраняются после «Принять в проект»; уровни обновляются при изменении таблицы Q(H).",12,"#527888"));
        return new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    }
    DesignDischarges? ReadDesignDischarges()
    {
        var data=new DesignDischarges{Q1=Optional(designInputs[0],"Q₁%"),Q2=Optional(designInputs[1],"Q₂%"),Q3=Optional(designInputs[2],"Q₃%"),Q5=Optional(designInputs[3],"Q₅%"),Q10=Optional(designInputs[4],"Q₁₀%")};
        data.Validate();return new[]{data.Q1,data.Q2,data.Q3,data.Q5,data.Q10}.All(q=>q==null)?null:data;
    }
    Button WordButton(string label,bool design)
    {
        var button=Ui.Button(label,(_,_)=>ExportWord(design));
        button.ToolTip=design?"Сохранить таблицу расчётных расходов и уровней с заголовком в .docx":"Сохранить общую Q(H) и таблицы всех секторов, включая поймы, с заголовками в .docx";
        System.Windows.Automation.AutomationProperties.SetAutomationId(button,design?"ExportDesignWord":"ExportRatingWord");
        return button;
    }
    RatingData WordTableData(bool design)
    {
        if(!Ui.Commit(table))throw new ValidationException("Исправьте значение в таблице Q(H).");
        return new(){Title=titleInput.Text,Points=rows.ToList(),DesignDischarges=design?ReadDesignDischarges():null};
    }
    byte[] CreateWordDocument(bool design)
    {
        var data=WordTableData(design);
        return design?RatingWordExport.CreateDesignLevels(data,profile):RatingWordExport.CreateRatingTable(data,profile);
    }
    void ExportWord(bool design)
    {
        try
        {
            var document=CreateWordDocument(design);
            var dialog=new SaveFileDialog{Filter="Документ Word (*.docx)|*.docx",DefaultExt=".docx",AddExtension=true,
                FileName=design?"Уровни по расходам.docx":"Таблица QH.docx",Title=design?"Экспорт P–Q–H в Word":"Экспорт таблицы Q(H) в Word"};
            if(dialog.ShowDialog(this)!=true)return;
            RatingWordExport.Save(dialog.FileName,document);
            message.Text="Таблица с заголовком сохранена: "+dialog.FileName;
        }
        catch(Exception ex){message.Text="Экспорт в Word не выполнен: "+ex.Message;}
    }
    void UpdateDesignLevels()
    {
        var curve=new RatingData{Points=rows.ToList()};
        for(int i=0;i<designProbabilities.Length;i++)
        {
            designLevels[i].Text="—";designLevels[i].ToolTip=null;
            designStates[i].SetResourceReference(TextBlock.ForegroundProperty,"Kontur.Muted");
            if(string.IsNullOrWhiteSpace(designInputs[i].Text)){designStates[i].Text="Введите расход";continue;}
            try
            {
                if(Ui.Errors(table))throw new ValidationException("Исправьте значение в таблице Q(H); уровень пока не определён.");
                double q=Ui.Number(designInputs[i],$"Q{designProbabilities[i]}%"),h=RatingEngine.InterpolateLevel(curve,q);
                designLevels[i].Text=HydroNumbers.Level(h);designLevels[i].ToolTip=HydroNumbers.Level(h)+" м БС 77 г.";
                designStates[i].Text="По текущей таблице Q(H)";
            }
            catch(Exception ex){designStates[i].SetResourceReference(TextBlock.ForegroundProperty,"Kontur.Error");designStates[i].Text=ex.Message;}
        }
    }
    void CalculateDesign(object sender,RoutedEventArgs e)
    {
        try{Read();UpdateDesignLevels();message.Text="Уровни H по заданным расходам показаны справа. Предупреждения относятся к соответствующей строке.";}
        catch(Exception ex){UpdateDesignLevels();message.Text=ex.Message;}
    }
    void SetDesignInputs(string text)
    {
        if(text.Length>10000)throw new ValidationException("Вставьте только расчётные расходы для 1%, 2%, 3%, 5%, 10%.");
        var lines=text.Trim().Split(new[]{"\r\n","\n","\r"},StringSplitOptions.None);
        if(lines.Length is not (4 or 5))throw new ValidationException("Нужны пять строк для 1%, 2%, 3%, 5%, 10% без заголовка; либо четыре строки прежнего набора 1%, 2%, 5%, 10%.");
        var values=new double?[designProbabilities.Length];int? columns=null;
        foreach(var (line,index) in lines.Select((line,index)=>(line,index)))
        {
            var cells=line.Split(line.Contains('\t')?'\t':';');columns??=cells.Length;
            if(cells.Length!=columns||cells.Length is <1 or >2)throw new ValidationException("Нужна одна колонка Q либо две колонки P;Q.");
            // Preserve the meaning of legacy four-value columns: the third value is Q5, not Q3.
            int target=lines.Length==4&&index>=2?index+1:index;
            if(cells.Length==2)
            {
                if(!int.TryParse(cells[0].Trim().TrimEnd('%').Trim(),out int p)||(target=Array.IndexOf(designProbabilities,p))<0||values[target]!=null)
                    throw new ValidationException("Вероятности: 1%, 2%, 3%, 5%, 10%, каждая не более одного раза.");
            }
            if(!double.TryParse(cells[^1].Trim().Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out double q)||!double.IsFinite(q)||q<0||q>1e12)
                throw new ValidationException($"Строка {index+1}: введите неотрицательный конечный расход до 1 000 000 000 000 м³/с.");
            values[target]=q;
        }
        for(int i=0;i<designProbabilities.Length;i++)designInputs[i].Text=values[i]?.ToString("R",CultureInfo.CurrentCulture)??"";
        UpdateDesignLevels();
    }
    void PasteDesign(object sender,RoutedEventArgs e){try{if(!Ui.Commit(table))throw new ValidationException("Исправьте значение в таблице Q(H).");SetDesignInputs(Clipboard.GetText());Read(false);message.Text="Расходы вставлены; найденные уровни и предупреждения показаны справа.";}catch(Exception ex){message.Text=ex.Message;}}
    string DesignTableText()
    {
        Read();var lines=new List<string>{"P, %\tQ, м³/с\tH, м БС 77 г."};
        for(int i=0;i<designProbabilities.Length;i++)if(!string.IsNullOrWhiteSpace(designInputs[i].Text))
        {
            double q=Ui.Number(designInputs[i],"Расход"),h=RatingEngine.InterpolateLevel(Result,q);
            lines.Add($"{designProbabilities[i]}\t{HydroNumbers.Flow(q)}\t{HydroNumbers.Level(h)}");
        }
        if(lines.Count==1)throw new ValidationException("Введите хотя бы один расчётный расход.");
        return string.Join(Environment.NewLine,lines);
    }
    void CopyDesign(object sender,RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(DesignTableText());message.Text="P, Q и H скопированы для вставки в Excel.";
        }
        catch(Exception ex){message.Text=ex.Message;}
    }
    ProfileLevelRange UpdateLevelRange()
    {
        sections.Clear();
        if(SectorMarkup.HasMarkup(profile))foreach(var s in ProfileSectors.Read(profile,false))sections.Add(s);
        var range=ProfileLevelRange.FromProfile(profile,sections);
        bool auto=rangeAutomatic.IsChecked==true;
        fromInput.IsReadOnly=toInput.IsReadOnly=auto;
        if(auto)
        {
            fromInput.Text=range.Minimum.ToString("R",CultureInfo.InvariantCulture);
            toInput.Text=range.Maximum.ToString("R",CultureInfo.InvariantCulture);
        }
        rangeInfo.Text=range.WholeProfileAsChannel?"Разметьте русло в таблице морфоствора для расчёта Q(H). Пока диапазон показан по всему профилю.":"Hмин — минимум дна всех выделенных русел; Hмакс — меньшая отметка краёв морфоствора.";
        rangeInfo.ToolTip=range.LimitDescription;
        if(range.Maximum<=range.Minimum)rangeInfo.Text="Недостаточно морфоствора для диапазона выше дна русла. "+rangeInfo.Text;
        return range;
    }
    RatingCalculationMethod SelectedMethod=>method.SelectedItem is ComboBoxItem {Tag:RatingCalculationMethod selected}?selected:throw new ValidationException("Выберите метод расчёта Q(H).");
    void UpdateModelDescription()
    {
        foreach(var item in method.Items.OfType<ComboBoxItem>())
            if(item.Tag is RatingCalculationMethod value)item.Content=RatingEngine.MethodName(value);
        modelDescription.Text=SelectedMethod switch {
            RatingCalculationMethod.Manning=>"Маннинга (SI): Q=ω·R^(2/3)·√S/n; R=ω/P, P — смоченный периметр.",
            RatingCalculationMethod.Zheleznyakov=>"Железнякова: C=a/2+√(a²/4+b); a=1/n−√g/0,13·(1−lg R); b=√g/0,13·(1/n+√g·lg R). R=ω/P; g=9,81 м/с²; lg — десятичный логарифм. V=C·√(R·S); Q=ω·V. При разбиении R, n и S свои у каждого участка; S вводится в долях (м/м). Автоматического выбора по глубине нет.",
            RatingCalculationMethod.Gidr83Method1=>"Павловского по средней глубине: вариант Gidr83 (метод 1), в котором вместо гидравлического радиуса R=ω/P используется h=ω/B. Y=2,5√n−0,13−0,75√h(√n−0,1); C=h^Y/n; V=C·√(h·S); Q=ω·V. Уклон S в долях (м/м); h, n и S свои у каждого участка. Формула проверена на контрольных примерах Gidr83.",
            _=>throw new ValidationException("Неизвестный метод расчёта Q(H).")
        };
        modelDescription.Text+=" Выбор применяется кнопкой построения; текущие строки сохраняют свой источник.";
    }
    FrameworkElement BuildSectionsPanel()
    {
        var panel=new StackPanel{Margin=new Thickness(8)};
        var inputs=new StackPanel();panel.Children.Add(inputs);
        inputs.Children.Add(Ui.Text("Расчётные участки поперечного сечения",17));
        inputs.Children.Add(Ui.Text("Разметка из таблицы морфоствора. Здесь параметры показаны для проверки; повторный ввод не требуется. Для изменения закройте окно и отметьте строки в поперечном профиле или полевых измерениях.",12,"#527888"));
        sectionTable.Height=155;sectionTable.Columns.Add(Ui.Column("Название","Name",false,width:150));
        sectionTable.Columns.Add(Ui.Column("Слева, м","Left",width:90));sectionTable.Columns.Add(Ui.Column("Справа, м","Right",width:90));sectionTable.Columns.Add(Ui.Column("n","KnownRoughnessN",readOnly:true,width:75));sectionTable.Columns.Add(Ui.Column("Уклон I, м/м","Slope",readOnly:true,width:115));sectionTable.IsReadOnly=true;sectionTable.ItemsSource=sections;inputs.Children.Add(sectionTable);inputs.Children.Add(sectionError);
        inputs.Children.Add(Ui.Row(Ui.Field("H, м БС 77 г.",sectionLevel),Ui.Button("Рассчитать участки",(_,_)=>RefreshSections(true)),Ui.Button("Вписать профиль",(_,_)=>sectionPreview.Fit())));
        inputs.Children.Add(Ui.Text("Ниже — предпросчёт при выбранном H. Геометрия, n и продольный уклон свои у каждого сектора. Остров включается в поток по мере затопления его рельефа. Все понижения ниже H учитываются геометрически; гидравлическая связь не установлена. Принятая Q(H) заменяется только кнопкой построения с подтверждением.",11,"#527888"));
        inputs.Children.Add(sectionSummary);
        foreach(var c in new[]{("Участок","Name",150d),("ω, м²","Area",85d),("B, м","Width",80d),("hср, м","MeanDepth",80d),("P, м","WettedPerimeter",80d),("V, м/с","Velocity",85d),("Q, м³/с","Discharge",95d),("Изол. понижения","IsolatedPools",110d)})sectionResults.Columns.Add(Ui.Column(c.Item1,c.Item2,c.Item2!="Name",true,c.Item3));
        sectionResults.IsReadOnly=true;sectionResults.Height=150;inputs.Children.Add(sectionResults);sectionPreview.Height=320;panel.Children.Add(sectionPreview);
        sectionLevel.LostFocus+=(_,_)=>RefreshSections();
        table.SelectionChanged+=(_,_)=>{if(table.SelectedItem is RatingPoint point){sectionLevel.Text=point.Level.ToString("R",CultureInfo.InvariantCulture);RefreshSections();sectionResults.ItemsSource=point.SectionResults;sectionSummary.Text=point.SectionResults.Count>0?$"Принятая детализация строки H={HydroNumbers.Level(point.Level)}: Q={HydroNumbers.Flow(point.Discharge)} м³/с; V=Q/ω={VelocityText(point.MeanVelocity)} м/с. Кнопка «Рассчитать участки» показывает предпросчёт по текущим параметрам.":"У выбранной строки нет сохранённой детализации. Нажмите «Рассчитать участки» для предпросчёта по текущим параметрам.";}};
        Loaded+=(_,_)=>RefreshSections();return new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    }
    static string VelocityText(double? value)=>HydroNumbers.Format(value,HydroQuantity.Velocity);
    void RefreshSections(bool commit=false)
    {
        try
        {
            UpdateModelDescription();
            if(commit&&!Ui.Commit(sectionTable)||Ui.Errors(sectionTable))throw new ValidationException("Исправьте значения в таблице участков.");
            var range=UpdateLevelRange();
            double h=Ui.Number(sectionLevel,"H участков");
            range.EnsureCovered(h);
            var drawingProfile=JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(profile))!;drawingProfile.WaterLevel=h;
            var scene=Drawing.Build(drawingProfile);var entities=scene.Entities.ToList();
            double sx=1000/profile.HorizontalScale,sy=1000/profile.VerticalScale,x0=AxisGrid.Horizontal(profile.Points[0].Distance,profile.Points[^1].Distance).Minimum;
            double bottom=scene.Entities.OfType<SceneLine>().Where(l=>l.Layer=="AXES").Min(l=>Math.Min(l.Start.Y,l.End.Y)),top=(Math.Max(h,profile.Points.Max(p=>p.Elevation))-profile.Datum)*sy;
            foreach(double boundary in sections.SelectMany(s=>new[]{s.Left,s.Right}).Distinct())
            {
                // Row-owned boundaries, including migrated legacy boundaries, lie on survey points.
                double ground=(profile.Points.First(p=>p.Distance==boundary).Elevation-profile.Datum)*sy;
                entities.Add(new SceneLine(new((boundary-x0)*sx,bottom),new((boundary-x0)*sx,ground),"SECTIONS",1){PreviewOnly=true});
            }
            double labelRight=scene.Bounds.MaxX;
            foreach(var section in sections){double x=(section.Left-x0)*sx;entities.Add(new SceneText(new(x,top+3),section.Name,2.5,"SECTIONS",1){PreviewOnly=true});labelRight=Math.Max(labelRight,x+section.Name.Length*2.5*.65+8);}
            sectionPreview.Scene=scene with{Entities=entities.AsReadOnly(),Bounds=scene.Bounds with{MaxY=Math.Max(scene.Bounds.MaxY,top+8),MaxX=labelRight}};sectionError.Text="";
            if(sections.Count==0){sectionResults.ItemsSource=null;sectionSummary.Text="Разметьте секторы и задайте n и уклон в таблице морфоствора.";return;}
            var calculationSections=ProfileSectors.Read(profile);
            var result=SectionCalculation.Calculate(profile,h,profile.DefaultSlope??double.NaN,SelectedMethod,calculationSections);
            sectionResults.ItemsSource=result.Sections;
            sectionSummary.Text=$"Предпросчёт, итого при H={HydroNumbers.Level(h)}: ω={HydroNumbers.Format(result.Area,HydroQuantity.Area)} м²; B={HydroNumbers.Format(result.Width,HydroQuantity.Width)} м; hср={HydroNumbers.Format(result.MeanDepth,HydroQuantity.Depth)} м; Q={HydroNumbers.Flow(result.Discharge)} м³/с; V=Q/ω={VelocityText(result.MeanVelocity)} м/с.";
        }
        catch(Exception ex){sectionError.Text=ex.Message;sectionSummary.Text="Расчёт участков не выполнен. Таблица Q(H) сохранена.";sectionResults.ItemsSource=null;sectionPreview.Scene=null;}
    }
    static double? Optional(TextBox input,string name)=>string.IsNullOrWhiteSpace(input.Text)?null:Ui.Number(input,name);
    bool Changed(){try{Read(false);return JsonSerializer.Serialize(Result)!=initial;}catch{return true;}}
    void Read(bool curve=true,bool commitGrid=true)
    {
        if(commitGrid&&!Ui.Commit(table)||Ui.Errors(table))throw new ValidationException("Исправьте значение в таблице.");
        if(commitGrid&&!Ui.Commit(sectionTable)||Ui.Errors(sectionTable))throw new ValidationException("Исправьте значения в таблице участков.");
        try{UpdateLevelRange();sectionError.Text="";}catch(Exception ex){sectionError.Text=rangeInfo.Text=ex.Message;}
        Result.DesignDischarges=ReadDesignDischarges();
        Result.Points=rows.ToList();Result.Title=titleInput.Text;Result.SmoothCurves=smooth.IsChecked==true;
        Result.LevelScale=Ui.Number(hScale,"Масштаб H");Result.DischargeScale=Ui.Number(qScale,"Масштаб Q");Result.AreaScale=Ui.Number(aScale,"Масштаб ω");Result.VelocityScale=Ui.Number(vScale,"Масштаб V");
        Result.CalculationMethod=SelectedMethod;
        Result.CalculationFrom=Optional(fromInput,"H от");Result.CalculationTo=Optional(toInput,"H до");Result.CalculationStep=Optional(stepInput,"Шаг");
        Result.AutomaticLevelRange=rangeAutomatic.IsChecked==true;
        Result.PaperSize=paper.SelectedIndex==1?"A4":"A3";
        RatingEngine.Validate(Result,curve);
        if(automatic.IsChecked==true)Result.AutomaticScale=true;else if(Result.AutomaticScale==true)Result.AutomaticScale=false;
        if(Result.AutomaticScale==true&&rows.Count>=2)
        {RatingDrawing.AutoFit(Result,chart.SelectedIndex,profile);hScale.Text=Result.LevelScale.ToString("R");qScale.Text=Result.DischargeScale.ToString("R");aScale.Text=Result.AreaScale.ToString("R");vScale.Text=Result.VelocityScale.ToString("R");}
    }
    void TryRefresh(){UpdateDesignLevels();try{Read(commitGrid:false);preview.Scene=RatingDrawing.Build(Result,profile.River,chart.SelectedIndex,sourceProfile:profile);message.Text=$"H — м БС 77 г.. "+(Result.AutomaticScale==true?$"Автомасштаб графического поля под {Result.PaperSize}. ":"Ручные масштабы. ")+"Vср=Q/ω; пропуски сохранены. "+(string.IsNullOrEmpty(sectionError.Text)?ProfileLevelRange.FromProfile(profile,sections).LimitDescription:sectionError.Text);}catch(Exception e){preview.Scene=null;message.Text=e.Message;}}
    void Refresh(object sender,RoutedEventArgs e){try{Read();TryRefresh();}catch(Exception ex){message.Text=ex.Message;}}
    void Add(object sender,RoutedEventArgs e){if(!Ui.Commit(table))return;var p=rows.LastOrDefault();rows.Add(new(){Level=p!=null?p.Level+0.5:profile.WaterLevel??Result.CalculationFrom??profile.Points.Min(p=>p.Elevation),Discharge=p?.Discharge??0});TryRefresh();}
    void Remove(object sender,RoutedEventArgs e){if(table.SelectedItem is RatingPoint p){table.CancelEdit();rows.Remove(p);TryRefresh();}}
    void Paste(object sender,RoutedEventArgs e)
    {
        try{
            var text=Clipboard.GetText();if(text.Length>1_000_000)throw new ValidationException("Таблица больше 1 МБ.");
            var parsed=new List<RatingPoint>();var lines=text.Trim().Split(new[]{"\r\n","\n","\r"},StringSplitOptions.None);
            foreach(var line in lines){var cells=line.Split(line.Contains('\t')?'\t':';');if(cells.Length<2||cells.Length>4)throw new ValidationException("Нужны 2–4 колонки: H;Q;ω;B, без заголовка.");
                double Num(int i)=>double.TryParse(cells[i].Trim().Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out var n)&&double.IsFinite(n)?n:throw new ValidationException($"Строка {parsed.Count+1}: нечисловая ячейка.");
                parsed.Add(new(){Level=Num(0),Discharge=Num(1),Area=cells.Length>2&&!string.IsNullOrWhiteSpace(cells[2])?Num(2):null,Width=cells.Length>3&&!string.IsNullOrWhiteSpace(cells[3])?Num(3):null,Source="Импорт таблицы"});}
            RatingEngine.Validate(new(){Points=parsed});table.CancelEdit();rows.Clear();foreach(var p in parsed)rows.Add(p);TryRefresh();preview.Fit();
        }catch(Exception ex){message.Text=ex.Message;}
    }
    void Generate(object sender,RoutedEventArgs e)
    {
        try{
            Read(false);
            var calculationSections=ProfileSectors.Read(profile);
            double step=Result.CalculationStep??throw new ValidationException("Задайте шаг."),n=calculationSections[0].RoughnessN,slope=profile.DefaultSlope??double.NaN;
            var calculated=Result.UsesAutomaticLevelRange
                ?RatingEngine.GenerateAutomatic(profile,step,n,slope,Result.CalculationMethod,calculationSections)
                :RatingEngine.Generate(profile,
                Result.CalculationFrom??throw new ValidationException("Задайте H от."),
                Result.CalculationTo??throw new ValidationException("Задайте H до."),
                step,n,slope,Result.CalculationMethod,calculationSections);
            if(rows.Count>0&&MessageBox.Show(this,$"Заменить текущую таблицу? Метод: {RatingEngine.MethodName(Result.CalculationMethod)}.","Расчёт Q(H)",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            table.CancelEdit();rows.Clear();foreach(var p in calculated)rows.Add(p);TryRefresh();preview.Fit();
            message.Text=$"Построено уровней: {calculated.Count}. "+ProfileLevelRange.FromProfile(profile,calculationSections).LimitDescription;
        }catch(Exception ex){message.Text=ex.Message;}
    }
    void Interpolate(object sender,RoutedEventArgs e){try{Read();var h=Ui.Number(query,"Уровень");if(h>Result.Points[^1].Level)ProfileLevelRange.FromProfile(profile,sections).EnsureCovered(h);message.Text=$"H={HydroNumbers.Level(h)} м БС 77 г. → Q={HydroNumbers.Flow(RatingEngine.Interpolate(Result,h))} м³/с · линейная интерполяция.";}catch(Exception ex){message.Text=ex.Message;}}
    void Apply(object sender,RoutedEventArgs e){try{Read(false);accepted=true;DialogResult=true;}catch(Exception ex){message.Text=ex.Message;}}
    void Export(object sender,RoutedEventArgs e){try{Read();var scene=RatingDrawing.Build(Result,profile.River,chart.SelectedIndex,sourceProfile:profile);var d=new SaveFileDialog{Filter="AutoCAD DXF|*.dxf",FileName="QWV.dxf"};if(d.ShowDialog(this)==true){DxfExport.Save(scene,d.FileName);message.Text="Сохранено: "+d.FileName;}}catch(Exception ex){message.Text=ex.Message;}}
}
