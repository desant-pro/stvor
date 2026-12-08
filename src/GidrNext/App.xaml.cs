using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
namespace GidrNext;
public partial class App : Application
{
    public App()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if(sender is not Window window)return;
            window.SetResourceReference(Window.FontFamilyProperty,"UiFont");
            window.SetResourceReference(Window.ForegroundProperty,"Kontur.Text");
            UiTheme.SetTitlebar(window);
        }));
        EventManager.RegisterClassHandler(typeof(Button), Mouse.MouseEnterEvent, new MouseEventHandler((sender, _) => AnimateHover(sender,true)));
        EventManager.RegisterClassHandler(typeof(Button), Mouse.MouseLeaveEvent, new MouseEventHandler((sender, _) => AnimateHover(sender,false)));
    }
    static void AnimateHover(object sender,bool enter)
    {
        if(!SystemParameters.ClientAreaAnimation||sender is not Button {IsEnabled:true} button||button.Template?.FindName("Chrome",button) is not FrameworkElement chrome)return;
        chrome.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(enter?.92:1,TimeSpan.FromMilliseconds(150)){FillBehavior=enter?FillBehavior.HoldEnd:FillBehavior.Stop});
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Contains("--register-shell", StringComparer.OrdinalIgnoreCase))
        {
            try { ShellIntegration.Register(); Shutdown(0); }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); Shutdown(1); }
            return;
        }
        base.OnStartup(e);
    }
}
