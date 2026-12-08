using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace GidrNext;

// Both entry windows share one editor and the same row-to-sector ownership rule.
internal sealed class SectorGridEditor
{
    readonly DataGrid grid;
    readonly Action changed;
    readonly Action<string> status;
    readonly TextBox defaultSlope=Ui.Input("",115);
    readonly DataGridTextColumn nColumn,slopeColumn;
    readonly MergedSectorCells mergedCells;
    readonly HashSet<SectorMarker> watched=new();
    Project profile=new();
    bool updating;
    public bool IsUpdating=>updating;
    public FrameworkElement Settings {get;}
    public Grid Table {get;}
    public SectorGridEditor(DataGrid grid,Action changed,Action<string> status,Grid? host=null)
    {
        this.grid=grid;this.changed=changed;this.status=status;
        // Empty row cells anchor the columns; one shared input covers each sector.
        nColumn=new(){Header="n",Width=65,IsReadOnly=true,ClipboardContentBinding=new Binding("Sector.RoughnessN"){Converter=new NumberConverter()}};
        slopeColumn=new(){Header="I, м/м",Width=85,IsReadOnly=true,ClipboardContentBinding=new Binding("Sector.EffectiveSlope"){Converter=new NumberConverter()}};
        var label=new FrameworkElementFactory(typeof(TextBlock));label.SetBinding(TextBlock.TextProperty,new Binding("Label"));label.SetValue(FrameworkElement.MarginProperty,new Thickness(2,0,5,0));
        var type=new FrameworkElementFactory(typeof(TextBlock));type.SetBinding(TextBlock.TextProperty,new Binding("SectorCaption"));type.SetValue(TextBlock.FontSizeProperty,10d);
        var rowLabel=new FrameworkElementFactory(typeof(StackPanel));rowLabel.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);rowLabel.AppendChild(label);rowLabel.AppendChild(type);
        var editLabel=new FrameworkElementFactory(typeof(TextBox));editLabel.SetBinding(TextBox.TextProperty,new Binding("Label"){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.LostFocus});
        grid.Columns[0]=new DataGridTemplateColumn{Header="Точка / сектор",Width=116,CellTemplate=new DataTemplate{VisualTree=rowLabel},CellEditingTemplate=new DataTemplate{VisualTree=editLabel}};
        grid.Columns.Add(nColumn);grid.Columns.Add(slopeColumn);
        Table=host??new Grid();if(host==null)Table.Children.Add(grid);
        mergedCells=new(grid,Table,nColumn,slopeColumn,status);
        grid.HeadersVisibility=DataGridHeadersVisibility.Column;grid.RowHeaderWidth=0;
        grid.CanUserSortColumns=false;grid.SelectionMode=DataGridSelectionMode.Extended;grid.SelectionUnit=DataGridSelectionUnit.FullRow;
        var style=new Style(typeof(DataGridRow),grid.RowStyle);
        style.Setters.Add(new Setter(Control.BackgroundProperty,UiTheme.SectorBinding()));
        style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new Binding("Sector.Description")));
        grid.RowStyle=style;
        grid.PreviewMouseRightButtonDown+=(_,e)=>
        {
            if(e.OriginalSource is DependencyObject child&&ItemsControl.ContainerFromElement(grid,child) is DataGridRow row&&!row.IsSelected)
            {grid.SelectedItems.Clear();row.IsSelected=true;grid.CurrentItem=row.Item;}
        };
        var menu=new ContextMenu();
        foreach(var (name,kind) in new[]{("Граница",TerrainKind.Floodplain),("Урез",TerrainKind.Channel),("Остров",TerrainKind.Island)})
        {
            var item=new MenuItem{Header=name,Tag=kind};
            if(kind==TerrainKind.Channel)item.ToolTip="Отметьте левый и правый урезы. Между ними — русло, снаружи — поймы. Повторное назначение того же уреза сохраняет границу.";
            if(kind==TerrainKind.Floodplain)item.ToolTip="Граница морфоствора или поймы. В конце профиля завершает пойму после правого уреза.";
            item.Click+=(_,_)=>MarkSelection(kind);menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var clear=new MenuItem{Header="Снять отметку: продолжить предыдущий сектор"};clear.Click+=(_,_)=>Edit(()=>{foreach(var p in grid.SelectedItems.OfType<SurveyPoint>()){p.SectionStart=null;p.BoundaryMark=null;}});menu.Items.Add(clear);
        var reset=new MenuItem{Header="Использовать общий уклон для сектора"};reset.Click+=(_,_)=>Edit(()=>{foreach(var s in grid.SelectedItems.OfType<SurveyPoint>().Select(p=>p.Sector).OfType<SectorMarker>().Distinct())s.Slope=null;});menu.Items.Add(reset);
        grid.ContextMenu=menu;menu.Opened+=(_,_)=>{bool enabled=nColumn.Visibility==Visibility.Visible&&grid.SelectedItems.Count>0;foreach(var item in menu.Items.OfType<MenuItem>())item.IsEnabled=enabled;};
        var settings=new StackPanel();Settings=settings;
        defaultSlope.Width=double.NaN;defaultSlope.HorizontalAlignment=HorizontalAlignment.Stretch;defaultSlope.Margin=new Thickness(0);defaultSlope.TextAlignment=TextAlignment.Right;
        defaultSlope.SetResourceReference(Control.FontFamilyProperty,"MonoFont");
        settings.Children.Add(Ui.Field("Общий уклон I, м/м",defaultSlope));
        settings.ToolTip="Отметьте «Граница» по краям морфоствора и два «Уреза» по берегам. Между урезами — русло, снаружи — поймы. Правая кнопка мыши по ячейке n — выбор из таблицы В.9 (также двойной щелчок или Enter). Коэффициент применяется ко всему сектору. Уклон вводится в долях (м/м); Enter — применить, Esc — отменить ввод.";
        defaultSlope.ToolTip="Абсолютный продольный уклон в долях: например, 0,001. Используется в секторах без собственного уклона.";
        defaultSlope.LostFocus+=(_,_)=>{try{ReadDefault();Refresh(profile,true);changed();}catch(Exception ex){status(ex.Message);}};
    }
    public void ReadDefault()
    {
        if(Settings.Visibility!=Visibility.Visible)return;
        mergedCells.Commit();
        double? value=string.IsNullOrWhiteSpace(defaultSlope.Text)?null:Ui.Number(defaultSlope,"Общий уклон");
        SectorMarkup.ValidateParameter(value,"Общий продольный уклон, м/м");profile.DefaultSlope=value;
    }
    public bool HasPending=>mergedCells.HasPending||Settings.Visibility==Visibility.Visible&&defaultSlope.Text!=(profile.DefaultSlope?.ToString("R",CultureInfo.InvariantCulture)??"");
    public bool CommitParameters(){try{mergedCells.Commit();return true;}catch(Exception ex){status(ex.Message);return false;}}
    public void Refresh(Project source,bool enabled)
    {
        updating=true;
        try
        {
            foreach(var s in watched)s.PropertyChanged-=MarkerChanged;watched.Clear();profile=source;
            SectorMarkup.AttachRows(source);
            foreach(var s in source.Points.Select(p=>p.SectionStart).OfType<SectorMarker>())if(watched.Add(s))s.PropertyChanged+=MarkerChanged;
            nColumn.Visibility=slopeColumn.Visibility=Settings.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
            mergedCells.Refresh(source,enabled);
            grid.Columns[0].Header=enabled?"Точка / сектор":"Точка";
            if(!defaultSlope.IsKeyboardFocusWithin)defaultSlope.Text=profile.DefaultSlope?.ToString("R",CultureInfo.InvariantCulture)??"";
        }
        finally{updating=false;}
    }
    void MarkerChanged(object? sender,PropertyChangedEventArgs e){if(!updating&&e.PropertyName is nameof(SectorMarker.RoughnessN) or nameof(SectorMarker.Slope))changed();}
    void Edit(Action action)
    {
        try{if(!Ui.Commit(grid))throw new ValidationException("Исправьте значение в таблице перед разметкой.");ReadDefault();updating=true;action();updating=false;Refresh(profile,true);changed();}
        catch(Exception ex){updating=false;status(ex.Message);}
    }
    internal void MarkSelection(TerrainKind kind)
    {
        Edit(()=>
        {
            var indices=grid.SelectedItems.OfType<SurveyPoint>().Select(p=>profile.Points.IndexOf(p)).Order().ToArray();
            if(indices.Length==0)throw new ValidationException("Выберите строку или две граничные точки морфоствора.");
            if(indices.Length>2&&indices[^1]-indices[0]+1!=indices.Length)throw new ValidationException("Выберите две граничные точки либо непрерывный диапазон строк.");
            SectorMarkup.Mark(profile,indices[0],indices[^1],kind);
        });
    }
}
