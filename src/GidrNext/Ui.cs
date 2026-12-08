using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
namespace GidrNext;
internal static class Ui
{
    public static ImageSource BrandIcon { get; } = System.Windows.Media.Imaging.BitmapFrame.Create(
        new Uri("pack://application:,,,/Stvor;component/Assets/stvor.ico"));
    public static TextBlock Text(string value,double size=13,string color="#163344")
    {
        var text=new TextBlock{Text=value,FontSize=size,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
        string role=color is "#B03535" or "#B24F20"?"Error":color=="#8B5A18"?"Warning":color=="#163344"?"Text":"Muted";
        text.SetResourceReference(TextBlock.ForegroundProperty,"Kontur."+role);return text;
    }
    public static Button Button(string label,RoutedEventHandler click,bool primary=false){var b=new Button{Content=label,Margin=new Thickness(0,0,8,0)};if(primary)b.SetResourceReference(FrameworkElement.StyleProperty,"PrimaryButton");b.Click+=click;return b;}
    public static TextBox Input(string value,double width=100)=>new(){Text=value,Width=width,Margin=new Thickness(0,0,12,0)};
    public static StackPanel Row(params UIElement[] elements){var row=new StackPanel{Orientation=Orientation.Horizontal};foreach(var e in elements)row.Children.Add(e);return row;}
    public static StackPanel Field(string label,UIElement input){var p=new StackPanel{Margin=new Thickness(0,0,0,8)};p.Children.Add(Text(label,12,"#68818E"));p.Children.Add(input);return p;}
    public static Border Card(UIElement content){var card=new Border{Child=content,CornerRadius=new CornerRadius(12),Padding=new Thickness(16),Margin=new Thickness(0,0,0,12),BorderThickness=new Thickness(1)};card.SetResourceReference(Border.BackgroundProperty,"Kontur.Surface");card.SetResourceReference(Border.BorderBrushProperty,"Kontur.Border");return card;}
    public static DataGrid Grid()=>new(){AutoGenerateColumns=false,CanUserAddRows=false,CanUserSortColumns=false,CanUserReorderColumns=false,SelectionMode=DataGridSelectionMode.Extended,MinHeight=140};
    public static DataGridTextColumn Column(string title,string path,bool numeric=true,bool readOnly=false,double width=100)
    {
        var b=new Binding(path){UpdateSourceTrigger=UpdateSourceTrigger.LostFocus,ValidatesOnExceptions=true,NotifyOnValidationError=true};
        if(numeric)b.Converter=new NumberConverter();
        DataGridTextColumn column=numeric?new NumericColumn():new DataGridTextColumn();
        column.Header=title;column.Binding=b;column.IsReadOnly=readOnly;column.Width=new DataGridLength(width);return column;
    }
    public static double Number(TextBox input,string label)
    {if(!double.TryParse(input.Text.Trim().Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out var n)||!double.IsFinite(n))throw new ValidationException(label+": введите конечное число.");return n;}
    public static bool Commit(DataGrid grid)=>grid.CommitEdit(DataGridEditingUnit.Cell,true)&&grid.CommitEdit(DataGridEditingUnit.Row,true)&&!Errors(grid);
    public static bool Errors(DependencyObject obj){if(Validation.GetHasError(obj))return true;for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++)if(Errors(VisualTreeHelper.GetChild(obj,i)))return true;return false;}
}
