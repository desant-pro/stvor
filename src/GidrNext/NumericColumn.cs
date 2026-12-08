using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
namespace GidrNext;
// Display rounding belongs to the cell view. The editing binding retains the complete source number.
public sealed class NumericColumn : DataGridTextColumn
{
    public HydroQuantity? Quantity { get; set; }
    protected override FrameworkElement GenerateElement(DataGridCell cell,object dataItem)
    {
        var block=(TextBlock)base.GenerateElement(cell,dataItem);
        block.TextAlignment=TextAlignment.Right;
        if(Binding is Binding source)block.SetBinding(TextBlock.TextProperty,new Binding(source.Path.Path){Mode=BindingMode.OneWay,Converter=new DisplayNumberConverter(),ConverterParameter=Quantity??HydroNumbers.Property(source.Path.Path)});
        return block;
    }
}
public sealed class DisplayNumberConverter : IValueConverter
{
    public object Convert(object value,Type targetType,object parameter,CultureInfo culture)=>value is double n?HydroNumbers.Format(n,parameter is HydroQuantity q?q:HydroQuantity.General,culture):value?.ToString()??"";
    public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>throw new NotSupportedException();
}
