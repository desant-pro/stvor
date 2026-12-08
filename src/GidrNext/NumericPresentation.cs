using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace GidrNext;

// A formatted view over TextBox.Text. The original text remains available to readers
// and becomes visible on focus, so merely viewing a rounded input cannot alter data.
public static class NumericPresentation
{
    public static readonly DependencyProperty QuantityProperty=DependencyProperty.RegisterAttached("Quantity",typeof(HydroQuantity?),typeof(NumericPresentation),new PropertyMetadata(null,Changed));
    public static readonly DependencyProperty DisplayProperty=DependencyProperty.RegisterAttached("Display",typeof(string),typeof(NumericPresentation),new PropertyMetadata(""));
    public static readonly DependencyProperty HasValueProperty=DependencyProperty.RegisterAttached("HasValue",typeof(bool),typeof(NumericPresentation),new PropertyMetadata(false));
    public static HydroQuantity? GetQuantity(DependencyObject element)=>(HydroQuantity?)element.GetValue(QuantityProperty);
    public static void SetQuantity(DependencyObject element,HydroQuantity? value)=>element.SetValue(QuantityProperty,value);
    public static string GetDisplay(DependencyObject element)=>(string)element.GetValue(DisplayProperty);
    public static bool GetHasValue(DependencyObject element)=>(bool)element.GetValue(HasValueProperty);
    static void Changed(DependencyObject element,DependencyPropertyChangedEventArgs args)
    {
        if(element is not TextBox box)return;
        box.TextChanged-=TextChanged;
        if(args.NewValue!=null)box.TextChanged+=TextChanged;
        Update(box);
    }
    static void TextChanged(object sender,TextChangedEventArgs args)=>Update((TextBox)sender);
    static void Update(TextBox box)
    {
        bool valid=double.TryParse(box.Text.Trim().Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out double number)&&double.IsFinite(number)&&GetQuantity(box)!=null;
        box.SetValue(HasValueProperty,valid);
        box.SetValue(DisplayProperty,valid?HydroNumbers.Format(number,GetQuantity(box)!.Value):"");
    }
}
