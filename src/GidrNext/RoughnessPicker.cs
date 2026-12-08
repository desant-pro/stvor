using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace GidrNext;

internal sealed record RoughnessChoice(double Coefficient,string Lowland,string Mountain,string Floodplain)
{
    public string DisplayCoefficient=>HydroNumbers.Format(Coefficient,culture:CultureInfo.GetCultureInfo("ru-RU"));
}

internal sealed class RoughnessPicker : Window
{
    // Table supplied for the project: retain the descriptions without citation markers.
    static readonly RoughnessChoice[] choices=
    [
        new(.020,"Прямолинейные русла канализированных рек в плотных грунтах с тонким слоем илистых отложений","—","—"),
        new(.025,"Естественные земляные русла в благоприятных условиях (чистые, прямые, со спокойным течением)","Искусственные отводы русел, высеченные в скале","Ровная чистая пойма с низкой травой без сельскохозяйственного использования"),
        new(.030,"Гравийно-галечные русла в благоприятных условиях","Гравийно-галечные русла в благоприятных условиях (J = 0,8…1,0 ‰)","Ровная пойма под пашней без посевов и пастбищем с низкой травой"),
        new(.040,"Сравнительно чистые русла постоянных водотоков с неровностями дна и берегов и влечением наносов; земляные русла периодических водотоков","Правильные хорошо разработанные галечные русла в нижнем течении (J = 0,8…1,0 ‰)","Ровная пойма, занятая зрелыми полевыми культурами, пастбищем с высокой травой и вырубками без побегов"),
        new(.050,"Значительно засоренные русла больших и средних рек, частично заросшие или каменистые; чистые русла периодических водотоков","Значительно засоренные каменистые русла с бурным течением; периодические водотоки с крупногалечным ложем (J = 7…15 ‰)","Пойма, поросшая редким кустарником и деревьями (весной без листвы), изрезанная староречьями"),
        new(.065,"Скалистые русла больших и средних рек; русла периодических водотоков, засоренные и заросшие","Галечно-валунные русла с бурным течением; засоренные периодические водотоки (J = 15…20 ‰)","Пойма под редким кустарником и деревьями с листвой или вырубками с развивающейся порослью"),
        new(.080,"Речные русла значительно заросшие, с промоинами и неровностями дна и берегов","Валунные русла в средней и верхней частях бассейна; периодические водотоки с бурным течением (J = 50…90 ‰)","Поймы, покрытые кустарником средней и большой густоты (весной без листвы)"),
        new(.100,"Русла рек сильно заросшие, загроможденные стволами деревьев и валунами","Русла водопадного типа преимущественно в верховьях с крупновалунным ложем (J = 90…200 ‰)","Поймы, занятые лесом при уровне ниже ветвей и кустарником средней и большой густоты с листвой"),
        new(.140,"Реки болотного типа (заросли, кочки, почти стоячая вода)","Русла с завалами из валунов и обломков скал (J = 90…200 ‰)","Поймы, покрытые лесом при затоплении ветвей и густым ивняком"),
        new(.200,"—","Русла с завалами из валунов и обломков скал","Глухие, сплошь заросшие, труднопроходимые поймы таежного типа")
    ];
    readonly DataGrid table=Ui.Grid();
    public double? SelectedCoefficient {get;private set;}

    public RoughnessPicker(string sectorLabel,double? current)
    {
        Icon=Ui.BrandIcon;
        Title="Таблица В.9 — Шкала шероховатости речных русел и пойм";
        Width=Math.Min(1220,SystemParameters.WorkArea.Width-24);Height=Math.Min(850,SystemParameters.WorkArea.Height-24);
        MinWidth=Math.Min(850,Width);MinHeight=Math.Min(500,Height);
        SetResourceReference(BackgroundProperty,"Kontur.Background");WindowStartupLocation=WindowStartupLocation.CenterOwner;
        AutomationProperties.SetAutomationId(this,"RoughnessPicker");
        var root=new DockPanel{Margin=new Thickness(18)};Content=root;
        var header=new StackPanel();DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        header.Children.Add(Ui.Text("Шероховатость речных русел и пойм",22));
        var units=Ui.Text("Таблица В.9 · Коэффициент n, с/м",12,"#527888");
        units.Inlines.Add(new Run("0,33"){BaselineAlignment=BaselineAlignment.Superscript,FontSize=9});header.Children.Add(units);
        header.Children.Add(Ui.Text(sectorLabel+" · Текущее n: "+(current.HasValue?HydroNumbers.Format(current.Value,culture:CultureInfo.GetCultureInfo("ru-RU")):"не задано"),14));
        header.Children.Add(Ui.Text("Выберите строку и нажмите «Выбрать» или дважды щёлкните по строке. Значение применяется ко всему сектору.",12,"#527888"));
        var apply=Ui.Button("Выбрать",(_,_)=>Accept(),true);apply.IsDefault=true;apply.IsEnabled=false;
        AutomationProperties.SetAutomationId(apply,"ApplyRoughness");
        var cancel=Ui.Button("Отмена",(_,_)=>DialogResult=false);cancel.IsCancel=true;
        var clear=Ui.Button("Очистить n",(_,_)=>{SelectedCoefficient=null;DialogResult=true;});
        AutomationProperties.SetAutomationId(clear,"ClearRoughness");
        var footer=Ui.Row(apply,cancel,clear);footer.Margin=new Thickness(0,12,0,0);
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        table.IsReadOnly=true;table.SelectionMode=DataGridSelectionMode.Single;table.SelectionUnit=DataGridSelectionUnit.FullRow;
        table.SetResourceReference(Control.FontFamilyProperty,"UiFont");
        table.HeadersVisibility=DataGridHeadersVisibility.Column;table.RowHeight=double.NaN;table.ColumnHeaderHeight=double.NaN;
        table.CanUserResizeRows=false;table.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        table.GridLinesVisibility=DataGridGridLinesVisibility.All;
        table.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty,"Kontur.Border");
        table.SetResourceReference(DataGrid.VerticalGridLinesBrushProperty,"Kontur.Border");
        var cellStyle=new Style(typeof(DataGridCell),TryFindResource(typeof(DataGridCell)) as Style);
        var selected=new Trigger{Property=DataGridCell.IsSelectedProperty,Value=true};
        selected.Setters.Add(new Setter(Control.BackgroundProperty,new DynamicResourceExtension("Kontur.Selected")));
        selected.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Kontur.Interactive")));
        cellStyle.Triggers.Add(selected);table.CellStyle=cellStyle;
        AutomationProperties.SetAutomationId(table,"RoughnessTable");
        var textStyle=new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap));
        textStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(8)));
        var numberStyle=new Style(typeof(TextBlock),textStyle);
        numberStyle.Setters.Add(new Setter(TextBlock.FontFamilyProperty,Application.Current.FindResource("MonoFont")));
        numberStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty,FontWeights.SemiBold));
        numberStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty,TextAlignment.Center));
        foreach(var (title,path,width) in new[]{("n",nameof(RoughnessChoice.DisplayCoefficient),.28),("Равнинные реки",nameof(RoughnessChoice.Lowland),1d),("Полугорные и горные реки",nameof(RoughnessChoice.Mountain),1d),("Поймы",nameof(RoughnessChoice.Floodplain),1d)})
        {
            table.Columns.Add(new DataGridTextColumn{Header=new TextBlock{Text=title,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(8)},Binding=new Binding(path),Width=new DataGridLength(width,DataGridLengthUnitType.Star),MinWidth=path==nameof(RoughnessChoice.DisplayCoefficient)?70:200,ElementStyle=path==nameof(RoughnessChoice.DisplayCoefficient)?numberStyle:textStyle});
        }
        table.ItemsSource=choices;table.SelectionChanged+=(_,_)=>apply.IsEnabled=table.SelectedItem is RoughnessChoice;
        table.SelectedItem=choices.FirstOrDefault(c=>c.Coefficient==current);
        table.MouseDoubleClick+=(_,e)=>
        {
            if(e.ChangedButton==MouseButton.Left&&e.OriginalSource is DependencyObject child&&ItemsControl.ContainerFromElement(table,child) is DataGridRow){e.Handled=true;Accept();}
        };
        root.Children.Add(table);
        Loaded+=(_,_)=>{table.Focus();if(table.SelectedItem!=null)table.ScrollIntoView(table.SelectedItem);};
    }
    void Accept()
    {
        if(table.SelectedItem is not RoughnessChoice choice)return;
        SelectedCoefficient=choice.Coefficient;DialogResult=true;
    }
}
