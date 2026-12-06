using System.Windows;
using System.Windows.Threading;

namespace NexusBoost.Views;

public partial class NotificationToastWindow : Window
{
    public NotificationToastWindow(string title, string message)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        Loaded += (_, _) =>
        {
            Left = SystemParameters.WorkArea.Right - ActualWidth - 14;
            Top = SystemParameters.WorkArea.Bottom - ActualHeight - 14;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
            timer.Tick += (_, _) => { timer.Stop(); Close(); };
            timer.Start();
        };
    }
}
