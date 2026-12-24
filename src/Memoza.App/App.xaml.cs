using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Memoza.App.Models;
using Memoza.App.Services;
using Memoza.App.Views;
using Application = System.Windows.Application;

namespace Memoza.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\Memoza.Desktop.SingleInstance";
    private const string PipeName = "Memoza.Desktop.Commands";

    private readonly NoteStorageService _storage = new();
    private readonly UpdateService _updateService = new();
    private System.Windows.Threading.DispatcherTimer? _updateTimer;
    private readonly Dictionary<Guid, StickyNoteWindow> _openNotes = [];
    private Mutex? _instanceMutex;
    private CancellationTokenSource? _pipeCts;
    private AppState _state = new();
    private MainWindow? _mainWindow;
    private NotifyIcon? _trayIcon;
    private bool _isExiting;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var wantNewNote = e.Args.Any(a =>
            string.Equals(a, "--new-note", StringComparison.OrdinalIgnoreCase) ||
            a.EndsWith(".memoza", StringComparison.OrdinalIgnoreCase));
        var startInBackground = e.Args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));

        var cursor = DesktopShellContextMenuService.GetCurrentCursorPosition();

        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool isOwner);
        if (!isOwner)
        {
            SendCommandToRunningInstance(wantNewNote ? $"NEW_NOTE|{cursor.X}|{cursor.Y}" : "SHOW_MAIN");
            Shutdown();
            return;
        }

        _state = _storage.LoadOrCreate();
        StartupService.SetEnabled(_state.StartWithWindows);

        if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
            DesktopShellContextMenuService.EnsureRegistered(Environment.ProcessPath);

        StartCommandPipeServer();
        SetupUpdateScheduler();
        SetupTrayIcon();

        _mainWindow = new MainWindow(this, _state);
        TryApplyWindowIcon(_mainWindow);
        _mainWindow.SourceInitialized += (_, _) => ApplyLavenderTitleBar(_mainWindow);

        if (wantNewNote)
        {
            CreateAndShowNoteAt(cursor.X, cursor.Y);
        }
        else if (!startInBackground)
        {
            _mainWindow.Show();
        }

        if (!_state.AllNotesHidden)
        {
            foreach (var note in _state.Notes.Where(n => n.IsVisible))
                OpenNoteWindow(note);
        }

        foreach (var arg in e.Args.Where(a => a.EndsWith(".memoza", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                if (File.Exists(arg) && new FileInfo(arg).Length == 0)
                    File.Delete(arg);
            }
            catch { }
        }
    }

    private static void SendCommandToRunningInstance(string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(500);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(command);
        }
        catch { }
    }

    private void StartCommandPipeServer()
    {
        _pipeCts = new CancellationTokenSource();
        var token = _pipeCts.Token;

        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server);
                    var cmd = await reader.ReadLineAsync(token);
                    if (!string.IsNullOrWhiteSpace(cmd))
                    {
                        Dispatcher.Invoke(() =>
                        {
                            if (cmd.StartsWith("NEW_NOTE", StringComparison.OrdinalIgnoreCase))
                            {
                                var parts = cmd.Split('|');
                                if (parts.Length == 3 && int.TryParse(parts[1], out int x) && int.TryParse(parts[2], out int y))
                                    CreateAndShowNoteAt(x, y);
                                else
                                    CreateAndShowNote();
                            }
                            else
                            {
                                ShowMainWindow();
                            }
                        });
                    }
                }
                catch (OperationCanceledException) { break; }
                catch { }
            }
        }, token);
    }

    private static void ApplyLavenderTitleBar(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            int captionColor = 0x00F65C8B;
            int textColor = 0x00FFFFFF;
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));
            DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textColor, sizeof(int));
        }
        catch { }
    }

    private void SetupTrayIcon()
    {
        _trayIcon = new NotifyIcon
        {
            Text = "Memoza — стикеры на рабочем столе",
            Visible = true
        };

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "memoza.ico");
        if (File.Exists(iconPath))
        {
            try { _trayIcon.Icon = new Icon(iconPath); }
            catch { _trayIcon.Icon = SystemIcons.Application; }
        }
        else
        {
            _trayIcon.Icon = SystemIcons.Application;
        }

        var menu = new ContextMenuStrip();
        menu.Items.Add("Новый стикер", null, (_, _) => Dispatcher.Invoke(() => CreateAndShowNote()));
        menu.Items.Add("Показать / скрыть стикеры", null, (_, _) => Dispatcher.Invoke(ToggleAllNotesVisibility));
        menu.Items.Add("Открыть Memoza", null, (_, _) => Dispatcher.Invoke(ShowMainWindow));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Dispatcher.Invoke(ExitApplication));

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowMainWindow);
    }

    public static void TryApplyWindowIcon(Window window)
    {
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "memoza.ico");
            if (File.Exists(iconPath))
                window.Icon = BitmapFrame.Create(new Uri(iconPath, UriKind.Absolute));
        }
        catch { }
    }

    public void ShowMainWindow()
    {
        if (_mainWindow is null)
        {
            _mainWindow = new MainWindow(this, _state);
            TryApplyWindowIcon(_mainWindow);
            _mainWindow.SourceInitialized += (_, _) => ApplyLavenderTitleBar(_mainWindow);
        }
        _mainWindow.RefreshAll();
        _mainWindow.Show();
        _mainWindow.Activate();
    }

    public bool IsExiting => _isExiting;

    public void CreateAndShowNote()
    {
        var pt = DesktopShellContextMenuService.GetCurrentCursorPosition();
        CreateAndShowNoteAt(pt.X, pt.Y);
    }

    public void CreateAndShowNoteAt(double left, double top)
    {
        var last = _state.Notes.OrderByDescending(n => n.UpdatedAtUtc).FirstOrDefault();
        var width = last?.Width ?? _state.LastNoteWidth;
        var height = last?.Height ?? _state.LastNoteHeight;
        var preset = ThemeCatalog.GetByKey(_state.DefaultThemeKey);

        var note = new NoteItem
        {
            Width = width,
            Height = height,
            Left = Math.Max(0, left - 20),
            Top = Math.Max(0, top - 20),
            ThemeKey = preset.Key,
            CustomTextColorHex = preset.TextHex,
            AutoNumbering = true,
            ShowCheckboxes = false,
            Text = "1. ",
            IsVisible = true
        };

        _state.Notes.Add(note);
        _state.LastNoteWidth = width;
        _state.LastNoteHeight = height;
        _state.AllNotesHidden = false;
        ResolveMagneticCollisions(note);
        SaveState();

        OpenNoteWindow(note);
        if (_openNotes.TryGetValue(note.Id, out var win))
        {
            win.Show();
            win.Activate();
            win.EnterEditMode();
        }
        _mainWindow?.RefreshAll();
    }

    public void FocusOrOpenNote(NoteItem note)
    {
        note.IsVisible = true;
        _state.AllNotesHidden = false;
        OpenNoteWindow(note);
        if (_openNotes.TryGetValue(note.Id, out var win))
        {
            win.Show();
            win.Activate();
            win.EnterEditMode();
        }
        SaveState();
    }

    public void DeleteNote(NoteItem note)
    {
        if (_openNotes.TryGetValue(note.Id, out var win))
        {
            _openNotes.Remove(note.Id);
            win.Close();
        }
        _state.Notes.Remove(note);
        SaveState();
        _mainWindow?.RefreshAll();
    }

    public void ToggleAllNotesVisibility()
    {
        _state.AllNotesHidden = !_state.AllNotesHidden;
        if (_state.AllNotesHidden)
        {
            foreach (var win in _openNotes.Values)
                win.Hide();
        }
        else
        {
            foreach (var note in _state.Notes.Where(n => n.IsVisible))
                OpenNoteWindow(note);
        }
        SaveState();
        _mainWindow?.RefreshAll();
    }

    public void ApplyOpacityToAll(double opacity)
    {
        _state.Opacity = Math.Clamp(opacity, 0.2, 1.0);
        foreach (var win in _openNotes.Values)
            win.ApplyGlobalOpacity(_state.Opacity);
        SaveState();
    }

    public void ApplyDefaultThemeToAll(string themeKey)
    {
        var preset = ThemeCatalog.GetByKey(themeKey);
        _state.DefaultThemeKey = preset.Key;
        SaveState();
        _mainWindow?.RefreshAll();
    }

    public void ApplyEditorThemeToAll(bool darkBackground)
    {
        _state.EditorDarkBackground = darkBackground;
        foreach (var win in _openNotes.Values)
            win.ApplyEditorBackgroundPreference(darkBackground);
        SaveState();
    }

    public void SetStartWithWindows(bool enabled)
    {
        _state.StartWithWindows = enabled;
        StartupService.SetEnabled(enabled);
        SaveState();
    }

    public void OnNoteUpdated(NoteItem note, bool sizeChanged, bool resolveCollision)
    {
        note.UpdatedAtUtc = DateTime.UtcNow;
        if (sizeChanged)
        {
            _state.LastNoteWidth = note.Width;
            _state.LastNoteHeight = note.Height;
        }
        if (resolveCollision)
            ResolveMagneticCollisions(note);

        SaveState();
        _mainWindow?.RefreshNotesListOnly();
    }

    public void ResolveMagneticCollisions(NoteItem moved)
    {
        const double gap = 12.0;
        var active = _state.Notes.Where(n => n.Id != moved.Id && n.IsVisible).ToList();

        for (int pass = 0; pass < 3; pass++)
        {
            foreach (var other in active)
            {
                if (!Overlaps(moved, other, gap)) continue;

                double movedCx = moved.Left + moved.Width / 2;
                double movedCy = moved.Top + moved.Height / 2;
                double otherCx = other.Left + other.Width / 2;
                double otherCy = other.Top + other.Height / 2;

                double dx = otherCx - movedCx;
                double dy = otherCy - movedCy;

                double overlapX = (moved.Width + other.Width) / 2 + gap - Math.Abs(dx);
                double overlapY = (moved.Height + other.Height) / 2 + gap - Math.Abs(dy);

                if (overlapX < overlapY) other.Left += dx >= 0 ? overlapX : -overlapX;
                else other.Top += dy >= 0 ? overlapY : -overlapY;

                other.Left = Math.Max(0, other.Left);
                other.Top = Math.Max(0, other.Top);

                if (_openNotes.TryGetValue(other.Id, out var win))
                    win.AnimateToPosition(other.Left, other.Top);
            }
        }
    }

    private static bool Overlaps(NoteItem a, NoteItem b, double gap)
        => a.Left < b.Left + b.Width + gap && a.Left + a.Width + gap > b.Left &&
           a.Top < b.Top + b.Height + gap && a.Top + a.Height + gap > b.Top;

    public void SaveState() => _storage.SaveAtomic(_state);

    private void OpenNoteWindow(NoteItem note)
    {
        if (_openNotes.TryGetValue(note.Id, out var existing))
        {
            existing.Show();
            return;
        }

        var window = new StickyNoteWindow(
            note,
            _state.Opacity,
            _state.EditorDarkBackground,
            OnNoteUpdated,
            () => DeleteNote(note));
        TryApplyWindowIcon(window);
        window.Closed += (_, _) => _openNotes.Remove(note.Id);
        _openNotes[note.Id] = window;
        window.Show();
    }


    private void SetupUpdateScheduler()
    {
        _updateTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromHours(12)
        };
        _updateTimer.Tick += async (_, _) => await CheckForUpdatesNowAsync(manual: false);
        _updateTimer.Start();

        // Check once shortly after startup if 12 hours have passed since last check
        Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(15));
            var last = _state.LastUpdateCheckUtc;
            if (last is null || (DateTime.UtcNow - last.Value) >= TimeSpan.FromHours(12))
            {
                await Dispatcher.InvokeAsync(async () => await CheckForUpdatesNowAsync(manual: false));
            }
        });
    }

    public async Task<UpdateCheckResult> CheckForUpdatesNowAsync(bool manual)
    {
        var result = await _updateService.CheckForUpdatesAsync();
        _state.LastUpdateCheckUtc = DateTime.UtcNow;
        SaveState();
        _mainWindow?.ApplyUpdateResult(result);

        if (!manual && result.IsUpdateAvailable && _trayIcon is not null)
        {
            _trayIcon.BalloonTipTitle = "Доступно обновление Memoza";
            _trayIcon.BalloonTipText = $"Версия v{result.LatestVersion} готова к установке. Откройте Memoza и нажмите «Обновить».";
            _trayIcon.ShowBalloonTip(5000);
        }
        return result;
    }

    public async Task<bool> DownloadAndInstallUpdateAsync(string url, IProgress<int>? progress = null)
    {
        if (!url.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        var started = await _updateService.DownloadAndRunInstallerAsync(url, progress);
        if (started) ExitApplication();
        return started;
    }

    public void ExitApplication()
    {
        _isExiting = true;
        _pipeCts?.Cancel();
        SaveState();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        try { _instanceMutex?.ReleaseMutex(); } catch { }
        _instanceMutex?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SaveState();
        base.OnExit(e);
    }
}
