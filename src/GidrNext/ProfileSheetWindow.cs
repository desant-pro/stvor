using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace GidrNext;

public sealed class ProfileSheetWindow : Window
{
    public ProfileSheetOptions Result {get;}
    readonly Dictionary<ProfileFooterRow,CheckBox> rows=[];
    readonly Dictionary<int,CheckBox> probabilities=[];
    readonly CheckBox schedule=new(){Content="Отдельная таблица исходных точек",Margin=new(0,8,0,8)};
    readonly ComboBox level=new(){MinWidth=230,Margin=new(0,4,0,8)};
    readonly DataGrid situations=new(){AutoGenerateColumns=false,CanUserAddRows=false,MinHeight=190,Margin=new(0,8,0,8)};
    readonly TextBlock message=new(){TextWrapping=TextWrapping.Wrap,Margin=new(0,8,0,0)};
    readonly System.Collections.ObjectModel.ObservableCollection<SituationInterval> intervals;
    public ProfileSheetWindow(Project profile,RatingData data)
    {
        Result=JsonSerializer.Deserialize<ProfileSheetOptions>(JsonSerializer.Serialize(profile.ProfileSheet??new()))!;
        intervals=new(Result.Situations);
        Title="Подвал профиля и УВВ";Icon=Ui.BrandIcon;SetResourceReference(BackgroundProperty,"Kontur.Background");Width=760;Height=720;MinWidth=620;MinHeight=520;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        AutomationProperties.SetAutomationId(this,"ProfileSheetWindow");
        var root=new DockPanel{Margin=new(18)};Content=root;
        var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        bottom.Children.Add(message);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,10,0,0)};bottom.Children.Add(actions);
        var apply=new Button{Content="Применить",Padding=new(18,7,18,7),IsDefault=true};actions.Children.Add(apply);
        AutomationProperties.SetAutomationId(apply,"ApplyProfileSheet");
        apply.Click+=(_,_)=>Apply();
        var cancel=new Button{Content="Отмена",Padding=new(18,7,18,7),IsCancel=true,Margin=new(8,0,0,0)};actions.Children.Add(cancel);
        var tabs=new TabControl();root.Children.Add(tabs);
        var panel=new StackPanel{Margin=new(12)};
        tabs.Items.Add(new TabItem{Header="Строки подвала и УВВ",Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
        panel.Children.Add(new TextBlock{Text="Отметьте строки для вывода под профилем и в DXF.",TextWrapping=TextWrapping.Wrap});
        var rowGrid=new System.Windows.Controls.Primitives.UniformGrid{Columns=2,Margin=new(0,8,0,5)};panel.Children.Add(rowGrid);
        foreach(var row in Enum.GetValues<ProfileFooterRow>())
        {
            var check=new CheckBox{Content=ProfileSheetDrawing.Title(row),IsChecked=Result.Rows.Contains(row),Margin=new(0,4,12,4)};
            AutomationProperties.SetAutomationId(check,"FooterRow"+row);rows[row]=check;rowGrid.Children.Add(check);
        }
        schedule.IsChecked=Result.PointSchedule;panel.Children.Add(schedule);
        panel.Children.Add(new TextBlock{Text="Данные подвала для уровня:",Margin=new(0,10,0,0)});
        level.Items.Add("Текущий уровень воды");
        var ps=new[]{1,2,3,5,10};
        foreach(int p in ps)
        {
            var h=ProfileSheetDrawing.DesignLevel(data,p);
            level.Items.Add($"УВВ {p}% — "+(h.HasValue?$"{HydroNumbers.Level(h)} м БС 77 г.":"не определён"));
        }
        level.SelectedIndex=Result.FooterProbability.HasValue?Array.IndexOf(ps,Result.FooterProbability.Value)+1:0;panel.Children.Add(level);
        panel.Children.Add(new TextBlock{Text="Линии УВВ на профиле:",Margin=new(0,10,0,4)});
        foreach(int p in ps)
        {
            var h=ProfileSheetDrawing.DesignLevel(data,p);
            var check=new CheckBox{Content=$"УВВ {p}% — "+(h.HasValue?$"{HydroNumbers.Level(h)} м БС 77 г.":"нет однозначного H в принятой Q(H)"),IsChecked=Result.Probabilities.Contains(p),Margin=new(0,3,0,3)};
            AutomationProperties.SetAutomationId(check,"DesignWater"+p);probabilities[p]=check;panel.Children.Add(check);
        }
        panel.Children.Add(new TextBlock{Text="УВВ вычисляются из принятой Q(H) и расходов в разделе «Уровни по расходам». После изменения Q(H) отметки обновляются. Пустые и неоднозначные результаты не выводятся.",TextWrapping=TextWrapping.Wrap,Margin=new(0,12,0,0)});
        panel.Children.Add(new TextBlock{Text="Колонки подвала соответствуют разметке участков профиля. B, Hср и ω — по геометрии; V и Q — по текущим n, i и выбранной формуле. Эти значения не заменяют принятую таблицу Q(H).",TextWrapping=TextWrapping.Wrap,Margin=new(0,8,0,0)});
        var situationPanel=new DockPanel{Margin=new(12)};
        tabs.Items.Add(new TabItem{Header="Ситуация вручную",Content=situationPanel});
        var hint=new TextBlock{Text="Интервалы задаются в метрах от начала профиля. Введите описание местности и включите строку «Ситуация» на первой вкладке.",TextWrapping=TextWrapping.Wrap};DockPanel.SetDock(hint,Dock.Top);situationPanel.Children.Add(hint);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(0,8,0,0)};DockPanel.SetDock(buttons,Dock.Bottom);situationPanel.Children.Add(buttons);
        var add=new Button{Content="Добавить интервал",Padding=new(12,5,12,5)};buttons.Children.Add(add);
        add.Click+=(_,_)=>{double from=intervals.LastOrDefault()?.To??profile.Points.FirstOrDefault()?.Distance??0;intervals.Add(new(){From=from,To=Math.Max(from+1,profile.Points.LastOrDefault()?.Distance??from+1)});situations.SelectedItem=intervals[^1];situations.ScrollIntoView(intervals[^1]);};
        var remove=new Button{Content="Удалить",Padding=new(12,5,12,5),Margin=new(8,0,0,0)};buttons.Children.Add(remove);
        remove.Click+=(_,_)=>{if(situations.SelectedItem is SituationInterval s){situations.CancelEdit();intervals.Remove(s);}};
        situations.Columns.Add(Ui.Column("От, м","From",width:100));situations.Columns.Add(Ui.Column("До, м","To",width:100));situations.Columns.Add(Ui.Column("Описание местности","Text",false,false,400));
        situations.ItemsSource=intervals;situationPanel.Children.Add(situations);
    }
    void Apply()
    {
        try
        {
            if(!Ui.Commit(situations)||Ui.Errors(situations))throw new ValidationException("Исправьте значения интервалов ситуации.");
            Result.Rows=rows.Where(r=>r.Value.IsChecked==true).Select(r=>r.Key).ToList();
            Result.Probabilities=probabilities.Where(r=>r.Value.IsChecked==true).Select(r=>r.Key).ToList();
            Result.PointSchedule=schedule.IsChecked==true;
            Result.FooterProbability=level.SelectedIndex<=0?null:new[]{1,2,3,5,10}[level.SelectedIndex-1];
            Result.Situations=intervals.OrderBy(s=>s.From).ToList();Result.Validate();DialogResult=true;
        }
        catch(Exception ex){message.Text=ex.Message;}
    }
}
