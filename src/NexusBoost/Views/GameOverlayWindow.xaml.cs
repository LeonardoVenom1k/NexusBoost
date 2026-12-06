using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using NexusBoost.Services;

namespace NexusBoost.Views;

public partial class GameOverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;

    public GameOverlayWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => PositionAtTopLeft();
    }

    public void Update(string gameName, SystemMetrics metrics, double? framesPerSecond)
    {
        GameNameText.Text = gameName.ToUpperInvariant();
        var gpu = metrics.GpuLoad is double gpuLoad ? $"{gpuLoad:0}%" : "--%";
        var hottest = new[] { metrics.CpuTemperature, metrics.GpuTemperature }.Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(-1).Max();
        var temperature = hottest >= 0 ? $"{hottest:0}°" : "--°";
        var fps = framesPerSecond is double value ? $"{value:0}" : "CAPTURANDO";
        MetricsText.Text = $"FPS {fps}  •  CPU {metrics.Cpu:0}%  •  GPU {gpu}  •  RAM {metrics.Memory:0}%  •  TEMP {temperature}";
    }

    public void ShowWithoutActivation()
    {
        if (!IsVisible) Show();
        PositionAtTopLeft();
    }

    private void PositionAtTopLeft()
    {
        Left = SystemParameters.WorkArea.Left + 12;
        Top = SystemParameters.WorkArea.Top + 12;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        var style = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr(style | WsExTransparent | WsExToolWindow | WsExNoActivate));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
}
