using System.Windows;
using System.Windows.Controls;

namespace GidrNext;

public partial class MainWindow
{
    private bool IsLinkedView=>chartIndex is 2 or 3 or 4 or 5 or 6;
    private bool showLegacyChart;
    private bool HasLegacyChart=>IsLinkedView&&current.Points.Count>=2;
    private bool UsesLegacyChart=>HasLegacyChart&&showLegacyChart;
    private RatingQuantity LinkedQuantity=>chartIndex switch
    {
        2=>RatingQuantity.Discharge,3=>RatingQuantity.Area,4=>RatingQuantity.MeanVelocity,6=>RatingQuantity.Width,
        _=>throw new ValidationException("Выберите кривую Q(H), ω(H), V(H) или B(H).")
    };
    private void ConfigureLinkedView()
    {
        LinkedSourcePanel.Visibility=IsLinkedView?Visibility.Visible:Visibility.Collapsed;
        ImportControls.Visibility=PointActions.Visibility=IsLinkedView?Visibility.Collapsed:Visibility.Visible;
        bool linked=IsLinkedView&&!UsesLegacyChart;
        LinkedResultsGrid.Visibility=linked?Visibility.Visible:Visibility.Collapsed;
        SectorTableHost.Visibility=linked?Visibility.Collapsed:Visibility.Visible;
        PointsGrid.IsReadOnly=IsLinkedView;PointsGrid.CanUserDeleteRows=!IsLinkedView;
        ChartSettings.Visibility=chartIndex==5&&!UsesLegacyChart?Visibility.Collapsed:Visibility.Visible;
        DatumSettings.Visibility=IsLinkedView?Visibility.Collapsed:Visibility.Visible;
        if(chartIndex==5)SmoothCurvesCheck.Visibility=Visibility.Collapsed;
        XAxisInput.IsReadOnly=YAxisInput.IsReadOnly=IsLinkedView;
        LegacyChartButton.Visibility=HasLegacyChart?Visibility.Visible:Visibility.Collapsed;
        LegacyChartButton.Content=UsesLegacyChart?"Вернуться к данным источника":"Показать сохранённый график";
        EditSourceButton.Content=chartIndex==5?"Открыть полевые измерения":"Открыть Q(H)";
        LinkedSourceHint.Text=UsesLegacyChart?"Сохранённый график прежней версии. Его данные сохранены; автоматическое обновление начнётся после принятия исходной таблицы.":
            chartIndex==5?"Эпюры строятся из принятых полевых измерений. Изменяйте скорости и доли глубины в источнике.":
            "Данные из принятой таблицы Q(H). Изменяйте их в источнике; график и эта таблица обновляются автоматически. Пустое значение означает «неизвестно».";
    }
    private void EditLinkedSource(object sender,RoutedEventArgs e)
    {if(chartIndex==5)OpenFields(sender,e);else OpenRating(sender,e);}
    private void ToggleLegacyChart(object sender,RoutedEventArgs e)
    {showLegacyChart=!showLegacyChart;ConfigureLinkedView();RefreshDrawing();Preview.Fit();}

    private string MissingLinkedData=>chartIndex==5?
        "Эпюры пока не построены. Откройте «Полевые измерения», введите скорости на вертикалях и примите материалы в проект.":
        "График пока не построен. Откройте Q(H), постройте или вставьте таблицу H, Q, ω, B и нажмите «Принять в проект».";

    private Project LinkedPresentation()
    {
        var data=workspace.Ratings;RatingEngine.Validate(data);
        double? bedLevel=RatingDrawing.VelocityBoundaryLevel(workspace.Charts.GetValueOrDefault(0));
        var known=data.Points.Where(p=>RatingDrawing.CurveValue(p,LinkedQuantity,bedLevel)!=null).ToArray();
        if(known.Length<2)throw new ValidationException(LinkedQuantity switch
        {
            RatingQuantity.MeanVelocity=>"Для V(H) нужны минимум два уровня с известными Q и положительной площадью ω. Заполните площадь в Q(H) или рассчитайте таблицу по профилю. Vср = Q/ω.",
            RatingQuantity.Area=>"Для ω(H) нужны минимум две известные площади. Заполните столбец ω в Q(H) или рассчитайте таблицу по профилю.",
            RatingQuantity.Width=>"Для B(H) нужны минимум две известные ширины. Заполните столбец B в Q(H) или рассчитайте таблицу по профилю.",
            _=>"Для Q(H) нужны минимум два известных расхода при разных уровнях. Дополните исходную таблицу Q(H)."
        });
        var p=new Project{Kind="Curve",Title=current.Title,River=current.River,Date=current.Date,PaperSize=current.PaperSize,
            HorizontalScale=current.HorizontalScale,VerticalScale=current.VerticalScale,Datum=data.Points[0].Level,
            XAxisTitle=current.XAxisTitle,YAxisTitle=HeightReference.LevelAxis,SmoothCurves=current.SmoothCurves,
            Points=known.Select(point=>new SurveyPoint{Distance=RatingDrawing.CurveValue(point,LinkedQuantity,bedLevel)!.Value,Elevation=point.Level}).ToList()};
        if(current.AutomaticScale==true)
        {
            ChartScale.Apply(p);
            p.VerticalScale=ChartScale.Denominator(AxisGrid.Create(data.Points[0].Level,data.Points[^1].Level).Span,100);
            current.HorizontalScale=p.HorizontalScale;current.VerticalScale=p.VerticalScale;
            ScaleXInput.Text=Editor(p.HorizontalScale);ScaleYInput.Text=Editor(p.VerticalScale);
        }
        return p;
    }
    private FieldBook LinkedFieldBook()
    {
        if(workspace.FieldObservations.Count==0)throw new ValidationException(MissingLinkedData);
        if(!workspace.Charts.TryGetValue(0,out var profile))throw new ValidationException("Введите поперечный профиль в полевых измерениях.");
        return new(){Profile=profile,Observations=workspace.FieldObservations,Method=workspace.FieldMethod};
    }
    private DrawingScene BuildCurrentScene()
    {
        if(!IsLinkedView||UsesLegacyChart)return Drawing.Build(current,ratings:chartIndex==0?workspace.Ratings:null);
        if(chartIndex==5)return EpureDrawing.Build(LinkedFieldBook(),ratings:workspace.Ratings);
        if(workspace.Ratings.Points.Count<2)throw new ValidationException(MissingLinkedData);
        return RatingDrawing.Build(workspace.Ratings,current.River,(int)LinkedQuantity,LinkedPresentation(),workspace.Charts.GetValueOrDefault(0));
    }
    private void RefreshLinkedView()
    {
        ConfigureLinkedView();LinkedResultsGrid.Columns.Clear();
        Preview.Scene=null;EmptyHint.Visibility=Visibility.Visible;Metric1.Text=Metric2.Text=Metric3.Text="—";
        Metric1Label.Text="ИЗВЕСТНЫХ ЗНАЧЕНИЙ";Metric2Label.Text="МИНИМУМ";Metric3Label.Text="МАКСИМУМ";
        try
        {
            if(chartIndex==5)
            {
                PointCount.Text=$"НАБЛЮДЕНИЯ · {workspace.FieldObservations.Count}";
                LinkedResultsGrid.Columns.Add(Ui.Column("Станция, м","Station",readOnly:true,width:110));
                LinkedResultsGrid.Columns.Add(Ui.Column("Доля глубины H","DepthFraction",readOnly:true,width:120));
                LinkedResultsGrid.Columns.Add(Ui.Column("Скорость, м/с","EffectiveVelocity",readOnly:true,width:120));
                LinkedResultsGrid.Columns.Add(Ui.Column("Источник / формула","Source",false,true,210));
                LinkedResultsGrid.ItemsSource=null;
                var book=LinkedFieldBook();var result=FieldEngine.Compute(book);
                LinkedResultsGrid.ItemsSource=result.Observations;
                Preview.Scene=EpureDrawing.Build(book,ratings:workspace.Ratings);
                Metric1.Text=result.Observations.Count(o=>o.EffectiveVelocity!=null).ToString();
                Metric2Label.Text="ВЕРТИКАЛЕЙ";Metric2.Text=result.Observations.Select(o=>o.Station).Distinct().Count().ToString();
                Metric3Label.Text="УРОВЕНЬ ВОДЫ";Metric3.Text=HydroNumbers.Level(book.Profile.WaterLevel!.Value)+" м";
                Status("Эпюры из принятых полевых измерений. Неизвестные скорости разрывают линию.");
            }
            else
            {
                string property=LinkedQuantity switch{RatingQuantity.Discharge=>"Discharge",RatingQuantity.Area=>"Area",RatingQuantity.MeanVelocity=>"MeanVelocity",_=>"Width"};
                string title=LinkedQuantity switch{RatingQuantity.Discharge=>"Q, м³/с",RatingQuantity.Area=>"ω, м²",RatingQuantity.MeanVelocity=>"Vср, м/с",_=>"B, м"};
                LinkedResultsGrid.Columns.Add(Ui.Column("H, м БС 77 г.","Level",readOnly:true,width:140));
                LinkedResultsGrid.Columns.Add(Ui.Column(title,property,readOnly:true,width:140));
                LinkedResultsGrid.Columns.Add(Ui.Column("Источник","Source",false,true,260));
                LinkedResultsGrid.ItemsSource=workspace.Ratings.Points;
                PointCount.Text=$"УРОВНИ · {workspace.Ratings.Points.Count}";
                var values=workspace.Ratings.Points.Select(p=>RatingDrawing.CurveValue(p,LinkedQuantity)).OfType<double>().ToArray();
                Metric1.Text=values.Length.ToString();
                if(values.Length>0){Metric2.Text=HydroNumbers.Format(values.Min(),HydroNumbers.Property(property));Metric3.Text=HydroNumbers.Format(values.Max(),HydroNumbers.Property(property));}
                Preview.Scene=BuildCurrentScene();
                Status($"Данные из принятой Q(H). Известных значений: {values.Length} из {workspace.Ratings.Points.Count}; пропуски разрывают линию.");
            }
            EmptyHint.Visibility=Visibility.Collapsed;
        }
        catch(Exception ex){EmptyHint.Text=ex.Message;Status(ex.Message,true);}
        Title="Створ • "+current.Title+(SerializeWorkspace()==savedState?"":" *");
    }
}
