using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using BedrockClient.Core.Localization;
using BedrockClient.Core.Navigation;
using BedrockClient.Modules.Replay.Services;
using BedrockClient.Replay.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace BedrockClient.Modules.Replay.ViewModels;

/// <summary>ViewModel der Seite "Replays" (zurzeit: Replay-Test 2).</summary>
public sealed partial class ReplaysViewModel : ObservableObject, INavigationAware
{
    private readonly ReplayTestService _service;
    private readonly DispatcherTimer _timer;
    private bool _logDirty = true;

    public ReplaysViewModel(ReplayTestService service)
    {
        _service = service;
        CapturePath = service.DefaultCapturePath;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => Refresh();
        _service.LogChanged += () => _logDirty = true;
        Refresh();
    }

    /// <summary>Pfad der Roh-Aufnahme, die abgespielt wird.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string CapturePath { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenInMinecraftCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool IsLoading { get; set; }

    /// <summary>Kurzinfo zur Aufnahme oder Fehlermeldung.</summary>
    [ObservableProperty]
    public partial string CaptureInfo { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasError { get; set; }

    /// <summary>Ein Satz zum aktuellen Stand, z. B. "Spielt ab: 0:12 von 0:50".</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>Adresse zum manuellen Eintragen in Minecraft, z. B. "127.0.0.1 : 19140".</summary>
    [ObservableProperty]
    public partial string Address { get; set; } = string.Empty;

    /// <summary>Fortschritt 0–100.</summary>
    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial string LogText { get; set; } = string.Empty;

    public void OnNavigatedTo()
    {
        _logDirty = true;
        Refresh();
        _timer.Start();
    }

    public void OnNavigatedFrom() => _timer.Stop(); // Server läuft weiter, nur die Anzeige pausiert.

    [RelayCommand]
    private void Browse()
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.Get("Replays.Test2.BrowseTitle"),
            Filter = Loc.Get("Replays.Test2.BrowseFilter"),
            InitialDirectory = Directory.Exists(_service.TestFolder) ? _service.TestFolder : null,
        };
        if (dialog.ShowDialog() == true)
        {
            CapturePath = dialog.FileName;
        }
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        IsLoading = true;
        HasError = false;
        CaptureInfo = Loc.Get("Replays.Test2.Loading");
        try
        {
            var path = CapturePath;
            // Lesen und Prüfen im Hintergrund, damit die Oberfläche nicht hängt (Datei kann viele MB groß sein).
            var capture = await Task.Run(() => ReplayTestService.Load(path));
            CaptureInfo = capture.Summary;
            _service.Start(capture, path);
            _service.OpenInMinecraft();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException
                                       or System.Net.Sockets.SocketException or System.ComponentModel.Win32Exception)
        {
            HasError = true;
            CaptureInfo = ex is FileNotFoundException or DirectoryNotFoundException
                ? Loc.Get("Replays.Test2.FileMissing")
                : ex.Message;
        }
        finally
        {
            IsLoading = false;
            Refresh();
        }
    }

    private bool CanStart() => !IsRunning && !IsLoading && !string.IsNullOrWhiteSpace(CapturePath);

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void OpenInMinecraft()
    {
        try
        {
            _service.OpenInMinecraft();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            HasError = true;
            CaptureInfo = ex.Message;
        }
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop()
    {
        _service.Stop();
        Refresh();
    }

    [RelayCommand]
    private void OpenFolder()
    {
        Directory.CreateDirectory(_service.TestFolder);
        using var _ = Process.Start(new ProcessStartInfo(_service.TestFolder) { UseShellExecute = true });
    }

    private void Refresh()
    {
        IsRunning = _service.IsRunning;
        Address = _service.Port is { } port ? $"127.0.0.1 : {port}" : string.Empty;

        var status = _service.GetStatus();
        if (status is null)
        {
            StatusText = Loc.Get("Replays.Test2.Status.Stopped");
            Progress = 0;
        }
        else if (!status.ClientConnected)
        {
            StatusText = Loc.Get("Replays.Test2.Status.Waiting");
            Progress = 0;
        }
        else
        {
            var key = status.Phase switch
            {
                ReplayPhase.LoggingIn => "Replays.Test2.Status.LoggingIn",
                ReplayPhase.Finished => "Replays.Test2.Status.Finished",
                _ => "Replays.Test2.Status.Playing",
            };
            StatusText = Loc.Format(key, Clock(status.Position), Clock(status.Duration),
                status.SentPackets, status.TotalPackets);
            Progress = status.TotalPackets == 0 ? 0 : 100.0 * status.SentPackets / status.TotalPackets;
        }

        if (_logDirty)
        {
            _logDirty = false;
            LogText = _service.GetLogText();
        }
    }

    private static string Clock(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";
}
