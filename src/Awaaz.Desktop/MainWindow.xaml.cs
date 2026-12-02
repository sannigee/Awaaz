using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Awaaz.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>
    /// Started minimized (a shortcut set to "Run: Minimized"), the page could not load: the web view needs a
    /// window that is not minimized when it starts, and threw otherwise. So the window is restored hidden, without
    /// taking the focus, while the web view starts (the window's Loaded comes before its contents'), then
    /// minimized again. The page still loads, so the typing shortcut works before the window is ever opened.
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (WindowState != WindowState.Minimized) return;
        IntPtr window = new WindowInteropHelper(this).Handle;
        SetCloaked(window, true);
        ShowWindow(window, SwShowNoActivate);
        Dispatcher.BeginInvoke(() =>
        {
            ShowWindow(window, SwShowMinNoActive);
            SetCloaked(window, false);
        }, DispatcherPriority.Background);
    }

    private static void SetCloaked(IntPtr window, bool cloaked)
    {
        int value = cloaked ? 1 : 0;
        DwmSetWindowAttribute(window, DwmwaCloak, ref value, sizeof(int));
    }

    private const int SwShowMinNoActive = 7, SwShowNoActivate = 4, DwmwaCloak = 13;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
