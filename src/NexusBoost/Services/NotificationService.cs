using System.Media;
using System.Reflection;
using System.Windows;
using NexusBoost.Views;

namespace NexusBoost.Services;

public static class NotificationService
{
    public static bool SoundEnabled { get; set; } = true;
    private static readonly object Sync = new();
    private static SoundPlayer? _player;
    private static Stream? _soundStream;

    public static void Play()
    {
        if (!SoundEnabled) return;
        try
        {
            EnsurePlayer();
            _player?.Play();
        }
        catch { }
    }

    public static MessageBoxResult Show(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK)
    {
        Play();
        return System.Windows.MessageBox.Show(message, title, buttons, MessageBoxImage.None);
    }

    public static void ShowToast(string title, string message)
    {
        Play();
        new NotificationToastWindow(title, message).Show();
    }

    private static void EnsurePlayer()
    {
        if (_player is not null) return;
        lock (Sync)
        {
            if (_player is not null) return;
            _soundStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("NexusBoost.Assets.Notification.wav");
            if (_soundStream is null) return;
            _player = new SoundPlayer(_soundStream);
            _player.Load();
        }
    }
}
