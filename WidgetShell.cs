using System.Diagnostics;
using System.Net.Http;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using WidgetDesk.Controls;
using WidgetDesk.Interop;
using WidgetDesk.Services;
using Windows.Graphics;
using static WidgetDesk.Interop.Native;

namespace WidgetDesk;

/// <summary>
/// Owns the widget windows plus the tray icon, settings and data refresh loops.
/// There is no "main" window: every widget is an independent desktop surface.
/// </summary>
public sealed class WidgetShell
{
    private const int ClockWidth = 272;
    private const int WeatherWidth = 272;
    private const int MusicWidth = 344;
    private const int MouseWidth = 344;
    private const int VolumeWidth = 340;
    private const int DeckWidth = 344;
    private const int AiWidth = 340;
    private const int AudioWidth = 340;

    private const int CardHeight = 160;
    private const int MouseHeight = 220;
    private const int VolumeHeight = 240;
    private const int DeckHeight = 240;
    private const int AiHeight = 280;
    private const int AudioHeight = 200;

    private const int GapDip = 12;
    private const int MarginDip = 16;
    private const int SnapDip = 12;
    private const int LayoutVersion = 2;

    private readonly AppSettings _settings;
    private readonly WeatherService _weather = new();
    private readonly MediaService _media = new();
    private readonly AiService _ai = new();

    private readonly ClockCard _clockCard = new();
    private readonly WeatherCard _weatherCard = new();
    private readonly MediaCard _musicCard = new();
    private readonly MouseCard _mouseCard = new();
    private readonly VolumeCard _volumeCard = new();
    private readonly StreamDeckCard _deckCard = new();
    private readonly AiCard _aiCard = new();
    private readonly AudioCard _audioCard = new();

    private readonly WidgetWindow _clockWindow;
    private readonly WidgetWindow _weatherWindow;
    private readonly WidgetWindow _musicWindow;
    private readonly WidgetWindow _mouseWindow;
    private readonly WidgetWindow _volumeWindow;
    private readonly WidgetWindow _deckWindow;
    private readonly WidgetWindow _aiWindow;
    private readonly WidgetWindow _audioWindow;

    private readonly DispatcherQueueTimer _tick;
    private readonly DispatcherQueueTimer _audioTick;
    private readonly DispatcherQueueTimer _trim;
    private readonly DispatcherQueueTimer _guard;
    private readonly DispatcherQueueTimer _updateCheck;
    private readonly DispatcherQueue _dispatcher;
    private readonly HttpClient _http = UpdateService.CreateHttpClient();
    private readonly SemaphoreSlim _updateGate = new(1, 1);

    private TrayIcon? _tray;
    private SettingsWindow? _settingsWindow;
    private bool _closing;
    private bool _updateInstalling;
    private bool _mediaBusy;
    private bool _audioBusy;
    private readonly uint _ourPid = (uint)Environment.ProcessId;
    private IntPtr _lastForeground;
    private int _tickCount;

    private readonly Dictionary<WidgetKind, StackGroup> _stackOf = new();
    private readonly List<StackGroup> _stacks = new();
    private DragMode _dragMode;
    private bool _animating;
    private int _dragStartX;
    private int _dragStartY;
    private POINT _dragStartCursor;

    public WidgetShell()
    {
        _settings = SettingsStore.Load();
        WidgetDefaults.Ensure(_settings);

        _clockWindow = new WidgetWindow(WidgetKind.Clock, _clockCard, ClockWidth, CardHeight, "WidgetDesk Clock", minWidth: 220, minHeight: 140, maxWidth: 520, maxHeight: 340);
        _weatherWindow = new WidgetWindow(WidgetKind.Weather, _weatherCard, WeatherWidth, CardHeight, "WidgetDesk Weather", minWidth: 240, minHeight: 150, maxWidth: 520, maxHeight: 360);
        _musicWindow = new WidgetWindow(WidgetKind.Music, _musicCard, MusicWidth, CardHeight, "WidgetDesk Music", minWidth: 300, minHeight: 150, maxWidth: 640, maxHeight: 360);
        _mouseWindow = new WidgetWindow(WidgetKind.Mouse, _mouseCard, MouseWidth, MouseHeight, "WidgetDesk Mouse", minWidth: 260, minHeight: 200, maxWidth: 520, maxHeight: 480);
        _volumeWindow = new WidgetWindow(WidgetKind.Volume, _volumeCard, VolumeWidth, VolumeHeight, "WidgetDesk Volume", minWidth: 280, minHeight: 220, maxWidth: 560, maxHeight: 520);
        _deckWindow = new WidgetWindow(WidgetKind.StreamDeck, _deckCard, DeckWidth, DeckHeight, "WidgetDesk StreamDeck", minWidth: 240, minHeight: 232, maxWidth: 600, maxHeight: 560);
        _aiWindow = new WidgetWindow(WidgetKind.Ai, _aiCard, AiWidth, AiHeight, "WidgetDesk AI", interactive: true, minWidth: 280, minHeight: 220, maxWidth: 640, maxHeight: 640);
        _audioWindow = new WidgetWindow(WidgetKind.Audio, _audioCard, AudioWidth, AudioHeight, "WidgetDesk Audio", minWidth: 260, minHeight: 170, maxWidth: 520, maxHeight: 420);

        WireWidgets();
        ApplySavedSizes();
        PlaceWindows();
        LoadStacks();

        var queue = DispatcherQueue.GetForCurrentThread();
        _dispatcher = queue;

        _tick = queue.CreateTimer();
        _tick.Interval = TimeSpan.FromSeconds(1);
        _tick.Tick += OnTick;

        _audioTick = queue.CreateTimer();
        _audioTick.Interval = TimeSpan.FromSeconds(3);
        _audioTick.Tick += async (_, _) => await RefreshAudioAsync();

        _trim = queue.CreateTimer();
        _trim.Interval = TimeSpan.FromMinutes(2);
        _trim.Tick += (_, _) =>
        {
            if (!_closing) EmptyWorkingSet(GetCurrentProcess());
        };

        _guard = queue.CreateTimer();
        _guard.Interval = TimeSpan.FromSeconds(1);
        _guard.Tick += (_, _) =>
        {
            TrackForeground();
            RestoreDesktopWindows();
        };

        _updateCheck = queue.CreateTimer();
        _updateCheck.Interval = TimeSpan.FromHours(6);
        _updateCheck.Tick += async (_, _) => await AutoUpdateTickAsync();
    }

    private IEnumerable<WidgetWindow> Widgets
    {
        get
        {
            yield return _clockWindow;
            yield return _weatherWindow;
            yield return _musicWindow;
            yield return _mouseWindow;
            yield return _volumeWindow;
            yield return _deckWindow;
            yield return _aiWindow;
            yield return _audioWindow;
        }
    }

    public async void Start(bool fromStartup, bool openSettings = false)
    {
        try
        {
            if (fromStartup)
            {
                await Task.Delay(1500);
            }

            ApplyVisibility(save: false);
            ApplyAutostartPreference();
            SetupTray();

            _tick.Start();
            _audioTick.Start();
            _trim.Start();
            _guard.Start();
            _updateCheck.Start();

            _ = RefreshWeatherAsync(showLoading: true);
            _ = WeatherLoopAsync();
            _ = UpdateMediaAsync();
            _ = RefreshAudioAsync();
            _ = AutoUpdateStartupAsync();

            if (openSettings)
            {
                OpenSettings();
            }

            var r = _clockWindow.GetScreenRect();
            Log.Write($"started v{UpdateService.CurrentVersionText}: clock at {r.Left},{r.Top} (acrylic={AcrylicBackdrop.IsSupported})");
        }
        catch (Exception ex)
        {
            Log.Write("start failed: " + ex);
        }
    }

    // ------------------------------------------------------------------ setup

    private void WireWidgets()
    {
        foreach (var widget in Widgets)
        {
            widget.DragMoved += OnDragMoved;
            widget.DragEnded += OnDragEnded;
            widget.ResizeEnded += OnResizeEnded;
            widget.StackCycleRequested += (source, delta) =>
            {
                if (_stackOf.TryGetValue(source.Kind, out var group)) CycleStack(group, delta);
            };
            widget.StackDetachRequested += source =>
            {
                if (_stackOf.ContainsKey(source.Kind)) Unstack(source.Kind);
            };
            AttachContextMenu(widget.Card, widget.Kind);
        }

        _weatherCard.SettingsRequested += (_, _) => OpenSettings();

        _musicCard.PlayPauseRequested += async (_, _) =>
        {
            await _media.TogglePlayPauseAsync();
            await UpdateMediaAsync();
        };
        _musicCard.NextRequested += async (_, _) =>
        {
            await _media.NextAsync();
            await UpdateMediaAsync();
        };
        _musicCard.PreviousRequested += async (_, _) =>
        {
            await _media.PreviousAsync();
            await UpdateMediaAsync();
        };

        _mouseCard.SetProfiles(_settings.MouseProfiles ?? new(), _settings.MouseProfile);
        _mouseCard.MacroRequested += (_, keys) => RunMacro(keys);
        _mouseCard.ProfileChanged += (_, name) =>
        {
            _settings.MouseProfile = name;
            SettingsStore.Save(_settings);
        };

        _deckCard.SetActions(_settings.StreamDeckActions ?? new());
        _deckCard.ActionRequested += (_, action) => RunDeckAction(action);

        _volumeCard.MasterVolumeChanged += (_, value) => AudioService.SetMasterVolume(value);
        _volumeCard.MuteRequested += (_, _) => AudioService.SetMute(!AudioService.GetMute());
        _volumeCard.SessionVolumeChanged += (_, e) =>
            AudioService.SetSessionVolume(e.Process, e.Volume);

        _audioCard.DeviceSelected += (_, e) =>
        {
            AudioService.SetDefaultDevice(e.Id, e.Capture ? AudioDataFlow.Capture : AudioDataFlow.Render);
            _ = RefreshAudioAsync();
        };

        _aiCard.AskRequested += async (_, prompt) => await AskAiAsync(prompt);
        _aiWindow.Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated)
            {
                _aiWindow.DispatcherQueue.TryEnqueue(_aiCard.FocusInput);
            }
        };
    }

    private void AttachContextMenu(FrameworkElement card, WidgetKind kind)
    {
        card.AddHandler(UIElement.RightTappedEvent, new RightTappedEventHandler((sender, e) =>
        {
            if (sender is not FrameworkElement element) return;

            var flyout = BuildMenu(kind);
            flyout.ShowAt(element, new FlyoutShowOptions { Position = e.GetPosition(element) });
            e.Handled = true;
        }), true);
    }

    private MenuFlyout BuildMenu(WidgetKind kind)
    {
        var flyout = new MenuFlyout();

        var settings = new MenuFlyoutItem { Text = "Widget settings…" };
        settings.Click += (_, _) => OpenSettings();
        flyout.Items.Add(settings);

        var widgetMenu = new MenuFlyoutSubItem { Text = "Widgets" };
        widgetMenu.Items.Add(ToggleItem("Clock", _settings.ShowClock, v => _settings.ShowClock = v));
        widgetMenu.Items.Add(ToggleItem("Weather", _settings.ShowWeather, v => _settings.ShowWeather = v));
        widgetMenu.Items.Add(ToggleItem("Music", _settings.ShowMusic, v => _settings.ShowMusic = v));
        widgetMenu.Items.Add(ToggleItem("Mouse macros", _settings.ShowMouse, v => _settings.ShowMouse = v));
        widgetMenu.Items.Add(ToggleItem("Volume", _settings.ShowVolume, v => _settings.ShowVolume = v));
        widgetMenu.Items.Add(ToggleItem("Stream deck", _settings.ShowStreamDeck, v => _settings.ShowStreamDeck = v));
        widgetMenu.Items.Add(ToggleItem("AI chat", _settings.ShowAi, v => _settings.ShowAi = v));
        widgetMenu.Items.Add(ToggleItem("Audio devices", _settings.ShowAudio, v => _settings.ShowAudio = v));
        flyout.Items.Add(widgetMenu);

        var refresh = new MenuFlyoutItem { Text = "Refresh weather" };
        refresh.Click += (_, _) => _ = RefreshWeatherAsync(showLoading: true);
        flyout.Items.Add(refresh);

        var updates = new MenuFlyoutItem { Text = "Check for updates\u2026" };
        updates.Click += (_, _) => OpenSettings(checkUpdates: true);
        flyout.Items.Add(updates);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var unstack = new MenuFlyoutItem
        {
            Text = "Remove from stack",
            IsEnabled = _stackOf.ContainsKey(kind),
        };
        unstack.Click += (_, _) => Unstack(kind);
        flyout.Items.Add(unstack);

        var reset = new MenuFlyoutItem { Text = "Reset layout" };
        reset.Click += (_, _) => ResetLayout();
        flyout.Items.Add(reset);

        var autostart = new MenuFlyoutItem
        {
            Text = _settings.StartWithWindows ? "Stop starting with Windows" : "Start with Windows",
        };
        autostart.Click += (_, _) => ToggleAutostart();
        flyout.Items.Add(autostart);

        var exit = new MenuFlyoutItem { Text = "Exit WidgetDesk" };
        exit.Click += (_, _) => ExitApp();
        flyout.Items.Add(exit);

        return flyout;
    }

    private MenuFlyoutItem ToggleItem(string text, bool isOn, Action<bool> apply)
    {
        var item = new ToggleMenuFlyoutItem { Text = text, IsChecked = isOn };
        item.Click += (_, _) =>
        {
            apply(item.IsChecked);
            ApplyVisibility();
        };

        return item;
    }

    // --------------------------------------------------------------- position

    private void ApplySavedSizes()
    {
        _clockWindow.SetSizeDip(_settings.ClockW ?? ClockWidth, _settings.ClockH ?? CardHeight);
        _weatherWindow.SetSizeDip(_settings.WeatherW ?? WeatherWidth, _settings.WeatherH ?? CardHeight);
        _musicWindow.SetSizeDip(_settings.MusicW ?? MusicWidth, _settings.MusicH ?? CardHeight);
        _mouseWindow.SetSizeDip(_settings.MouseW ?? MouseWidth, _settings.MouseH ?? MouseHeight);
        _volumeWindow.SetSizeDip(_settings.VolumeW ?? VolumeWidth, _settings.VolumeH ?? VolumeHeight);
        _deckWindow.SetSizeDip(_settings.StreamDeckW ?? DeckWidth, _settings.StreamDeckH ?? DeckHeight);
        _aiWindow.SetSizeDip(_settings.AiW ?? AiWidth, _settings.AiH ?? AiHeight);
        _audioWindow.SetSizeDip(_settings.AudioW ?? AudioWidth, _settings.AudioH ?? AudioHeight);
    }

    private void PlaceWindows()
    {
        var reset = _settings.LayoutVersion < LayoutVersion;

        var scale = GetDpiForWindow(_clockWindow.Hwnd) / 96.0;
        if (scale <= 0) scale = 1;

        var work = DisplayArea.Primary.WorkArea;
        var gap = (int)Math.Round(GapDip * scale);
        var margin = (int)Math.Round(MarginDip * scale);

        var colA = work.X + work.Width - margin - _aiWindow.PixelWidth;
        var colB = colA - _musicWindow.PixelWidth - gap;
        var colC = colB - _clockWindow.PixelWidth - gap;

        var ay = work.Y + margin;
        PlaceOne(_aiWindow, _settings.AiX, _settings.AiY, colA, ay, reset);
        ay += _aiWindow.PixelHeight + gap;
        PlaceOne(_volumeWindow, _settings.VolumeX, _settings.VolumeY, colA, ay, reset);
        ay += _volumeWindow.PixelHeight + gap;
        PlaceOne(_audioWindow, _settings.AudioX, _settings.AudioY, colA, ay, reset);

        var by = work.Y + margin;
        PlaceOne(_musicWindow, _settings.MusicX, _settings.MusicY, colB, by, reset);
        by += _musicWindow.PixelHeight + gap;
        PlaceOne(_deckWindow, _settings.StreamDeckX, _settings.StreamDeckY, colB, by, reset);
        by += _deckWindow.PixelHeight + gap;
        PlaceOne(_mouseWindow, _settings.MouseX, _settings.MouseY, colB, by, reset);

        var cy = work.Y + margin;
        PlaceOne(_clockWindow, _settings.ClockX, _settings.ClockY, colC, cy, reset);
        cy += _clockWindow.PixelHeight + gap;
        PlaceOne(_weatherWindow, _settings.WeatherX, _settings.WeatherY, colC, cy, reset);

        if (reset)
        {
            _settings.LayoutVersion = LayoutVersion;
            SettingsStore.Save(_settings);
        }
    }

    private void PlaceOne(WidgetWindow widget, int? x, int? y, int defaultX, int defaultY, bool reset)
    {
        var px = !reset && x.HasValue ? x.Value : defaultX;
        var py = !reset && y.HasValue ? y.Value : defaultY;

        if (!IsReachable(widget, px, py))
        {
            px = defaultX;
            py = defaultY;
        }

        widget.MoveTo(px, py);

        if (reset)
        {
            SavePosition(widget, px, py);
        }
    }

    private bool IsReachable(WidgetWindow widget, int x, int y)
    {
        var vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        var vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        var vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        var vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);

        return x < vx + vw - 80 && x + widget.PixelWidth > vx + 80 &&
               y < vy + vh - 80 && y + widget.PixelHeight > vy + 40;
    }

    private void OnDragMoved(WidgetWindow widget, POINT cursor)
    {
        if (_animating) return;
        if (_dragMode == DragMode.None)
        {
            var dx0 = cursor.X - widget.DragCursor.X;
            var dy0 = cursor.Y - widget.DragCursor.Y;

            // Wait for a deliberate gesture, then decide: horizontal on a stack
            // pages through it, anything else moves the widget.
            if (Math.Abs(dx0) < 8 && Math.Abs(dy0) < 8) return;

            _dragStartX = widget.DragRect.Left;
            _dragStartY = widget.DragRect.Top;
            _dragStartCursor = widget.DragCursor;
            _dragMode = _stackOf.ContainsKey(widget.Kind) && Math.Abs(dx0) > Math.Abs(dy0) * 1.2
                ? DragMode.Swipe
                : DragMode.Move;
        }

        if (_dragMode == DragMode.Swipe)
        {
            var offset = Math.Clamp(cursor.X - _dragStartCursor.X, -60, 60);
            widget.SetContentTransition(offset, 1 - Math.Abs(offset) / 90.0);
            return;
        }

        var start = widget.DragRect;
        var targetX = start.Left + (cursor.X - widget.DragCursor.X);
        var targetY = start.Top + (cursor.Y - widget.DragCursor.Y);

        var width = start.Width;
        var height = start.Height;

        var dragged = new RECT
        {
            Left = targetX,
            Top = targetY,
            Right = targetX + width,
            Bottom = targetY + height,
        };

        var others = Widgets
            .Where(w => w != widget && w.IsShown)
            .Select(w => w.GetScreenRect())
            .ToList();

        var area = DisplayArea.GetFromPoint(
            new PointInt32(cursor.X, cursor.Y), DisplayAreaFallback.Primary).WorkArea;

        var work = new RECT
        {
            Left = area.X,
            Top = area.Y,
            Right = area.X + area.Width,
            Bottom = area.Y + area.Height,
        };

        var scale = GetDpiForWindow(widget.Hwnd) / 96.0;
        var (x, y) = Snapping.Snap(
            dragged,
            others,
            work,
            (int)Math.Round(GapDip * scale),
            (int)Math.Round(MarginDip * scale),
            (int)Math.Round(SnapDip * scale));

        x = Math.Clamp(x, area.X, Math.Max(area.X, area.X + area.Width - width));
        y = Math.Clamp(y, area.Y, Math.Max(area.Y, area.Y + area.Height - height));

        widget.MoveTo(x, y);
    }

    private void OnDragEnded(WidgetWindow widget, POINT cursor)
    {
        if (_dragMode == DragMode.Swipe)
        {
            var delta = cursor.X - widget.DragCursor.X;
            if (_stackOf.TryGetValue(widget.Kind, out var stack))
            {
                var offset = Math.Clamp(delta, -60, 60);
                if (Math.Abs(delta) > 60) AnimateCycle(stack, delta < 0 ? 1 : -1, offset);
                else AnimateContentReturn(widget);
            }

            _dragMode = DragMode.None;
            return;
        }

        if (_dragMode == DragMode.None) return;
        _dragMode = DragMode.None;

        var rect = widget.GetScreenRect();

        if (_stackOf.TryGetValue(widget.Kind, out var group))
        {
            group.X = rect.Left;
            group.Y = rect.Top;
            foreach (var kind in group.Widgets)
            {
                WindowFor(kind)?.MoveTo(rect.Left, rect.Top);
            }

            SaveStacks();
        }
        else
        {
            var target = FindStackTarget(widget);
            if (target is not null)
            {
                StackWidgets(widget, target);
            }
            else
            {
                SavePosition(widget, rect.Left, rect.Top);
            }
        }

        SettingsStore.Save(_settings);
    }

    // ------------------------------------------------------------------ stacks

    private void LoadStacks()
    {
        _stacks.Clear();
        _stackOf.Clear();

        if (_settings.Stacks is null) return;

        foreach (var saved in _settings.Stacks)
        {
            var members = new List<WidgetKind>();
            foreach (var name in saved.Widgets)
            {
                if (ParseKind(name) is { } kind && !members.Contains(kind))
                {
                    members.Add(kind);
                }
            }

            if (members.Count < 2) continue;

            var active = ParseKind(saved.Active) is { } candidate && members.Contains(candidate)
                ? candidate
                : members[0];

            var group = new StackGroup
            {
                Active = active,
                X = saved.X,
                Y = saved.Y,
                WidthDip = saved.WidthDip > 0 ? saved.WidthDip : WindowFor(active)?.WidthDip ?? 300,
                HeightDip = saved.HeightDip > 0 ? saved.HeightDip : WindowFor(active)?.HeightDip ?? 160,
            };

            group.Widgets.AddRange(members);
            _stacks.Add(group);
            foreach (var kind in members) _stackOf[kind] = group;
        }

        foreach (var group in _stacks) ApplyStack(group);
    }

    private void SaveStacks()
    {
        _settings.Stacks = _stacks.Select(group => new StackGroupSettings
        {
            Widgets = group.Widgets.Select(kind => kind.ToString()).ToList(),
            Active = group.Active.ToString(),
            X = group.X,
            Y = group.Y,
            WidthDip = WindowFor(group.Active)?.WidthDip ?? group.WidthDip,
            HeightDip = WindowFor(group.Active)?.HeightDip ?? group.HeightDip,
        }).ToList();
    }

    private void ApplyStack(StackGroup group)
    {
        var index = group.Widgets.IndexOf(group.Active);

        foreach (var kind in group.Widgets)
        {
            var widget = WindowFor(kind);
            if (widget is null) continue;

            widget.SetContentTransition(0, 1);
            widget.MoveTo(group.X, group.Y);
            widget.SetStackState(index, group.Widgets.Count);

            if (kind == group.Active && Wanted(kind))
            {
                widget.ShowNoActivate();
            }
            else
            {
                widget.Hide();
            }
        }
    }

    private void CycleStack(StackGroup group, int delta) => AnimateCycle(group, delta, 0);

    /// <summary>Slides the current member out and the next one in, iOS style.</summary>
    /// <summary>
    /// Content-only paging: the acrylic card stays put while the current content
    /// fades and slides out, then the next content fades and slides in. Moving the
    /// window itself made the card pop out of existence at the end.
    /// </summary>
    private void AnimateCycle(StackGroup group, int delta, int startOffset)
    {
        if (_animating || group.Widgets.Count < 2) return;

        var count = group.Widgets.Count;
        var index = group.Widgets.IndexOf(group.Active);
        var newIndex = ((index + delta) % count + count) % count;
        if (newIndex == index) return;

        var oldWindow = WindowFor(group.Active);
        var newWindow = WindowFor(group.Widgets[newIndex]);
        if (oldWindow is null || newWindow is null) return;

        _animating = true;

        var sign = Math.Sign(delta);
        var startOpacity = oldWindow.ContentOpacity;
        var outgoingEnd = -sign * 70.0;
        var incomingStart = sign * 55.0;

        // Stack members keep their own size; morph between them on page turn.
        var oldWidth = oldWindow.WidthDip;
        var oldHeight = oldWindow.HeightDip;
        var newWidth = newWindow.WidthDip;
        var newHeight = newWindow.HeightDip;

        newWindow.MoveTo(group.X, group.Y);
        newWindow.SetStackState(newIndex, count);
        oldWindow.ShowNoActivate();

        var started = DateTime.UtcNow;
        var switched = false;
        var timer = _dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(15);
        timer.Tick += (_, _) =>
        {
            var t = Math.Clamp((DateTime.UtcNow - started).TotalMilliseconds / 320.0, 0, 1);

            if (t < 0.5)
            {
                var progress = t / 0.5;
                var eased = 1 - Math.Pow(1 - progress, 3);
                oldWindow.SetContentTransition(
                    startOffset + (outgoingEnd - startOffset) * eased,
                    startOpacity * (1 - eased));
            }
            else
            {
                if (!switched)
                {
                    switched = true;
                    oldWindow.Hide();
                    newWindow.MoveTo(group.X, group.Y);
                    newWindow.SetSizeDip(oldWidth, oldHeight);
                    newWindow.SetContentTransition(incomingStart, 0);
                    newWindow.ShowNoActivate();
                }

                var progress = (t - 0.5) / 0.5;
                var eased = 1 - Math.Pow(1 - progress, 3);
                newWindow.SetSizeDip(
                    oldWidth + (newWidth - oldWidth) * eased,
                    oldHeight + (newHeight - oldHeight) * eased);
                newWindow.SetContentTransition(incomingStart * (1 - eased), eased);
            }

            if (t < 1) return;

            timer.Stop();
            newWindow.SetSizeDip(newWidth, newHeight);
            newWindow.SetContentTransition(0, 1);
            group.Active = group.Widgets[newIndex];
            _animating = false;

            ApplyStack(group);
            SaveStacks();
            SettingsStore.Save(_settings);
        };
        timer.Start();
    }

    /// <summary>Eases a half-completed swipe back into place.</summary>
    private void AnimateContentReturn(WidgetWindow window)
    {
        var start = window.ContentOffsetX;
        if (Math.Abs(start) < 0.5) return;

        var started = DateTime.UtcNow;
        var timer = _dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(15);
        timer.Tick += (_, _) =>
        {
            var t = Math.Clamp((DateTime.UtcNow - started).TotalMilliseconds / 160.0, 0, 1);
            var eased = 1 - Math.Pow(1 - t, 3);
            window.SetContentTransition(start * (1 - eased), 1);
            if (t >= 1) timer.Stop();
        };
        timer.Start();
    }

    private void StackWidgets(WidgetWindow dragged, WidgetWindow target)
    {
        var targetGroup = _stackOf.GetValueOrDefault(target.Kind);
        var draggedGroup = _stackOf.GetValueOrDefault(dragged.Kind);

        StackGroup group;
        if (targetGroup is not null)
        {
            group = targetGroup;
        }
        else
        {
            var rect = target.GetScreenRect();
            group = new StackGroup
            {
                Active = target.Kind,
                X = rect.Left,
                Y = rect.Top,
                WidthDip = target.WidthDip,
                HeightDip = target.HeightDip,
            };
            group.Widgets.Add(target.Kind);
            _stacks.Add(group);
        }

        var incoming = draggedGroup is not null
            ? draggedGroup.Widgets.ToList()
            : new List<WidgetKind> { dragged.Kind };

        if (draggedGroup is not null && !ReferenceEquals(draggedGroup, group))
        {
            _stacks.Remove(draggedGroup);
            foreach (var kind in draggedGroup.Widgets) _stackOf.Remove(kind);
        }

        foreach (var kind in incoming)
        {
            if (!group.Widgets.Contains(kind)) group.Widgets.Add(kind);
        }

        if (!group.Widgets.Contains(target.Kind)) group.Widgets.Add(target.Kind);

        // The widget you dropped onto stays in front.
        group.Active = target.Kind;
        foreach (var kind in group.Widgets) _stackOf[kind] = group;

        ApplyStack(group);
        SaveStacks();
        SettingsStore.Save(_settings);
    }

    private void Unstack(WidgetKind kind)
    {
        if (_animating) return;

        if (!_stackOf.TryGetValue(kind, out var group)) return;

        group.Widgets.Remove(kind);
        _stackOf.Remove(kind);

        var widget = WindowFor(kind);
        if (widget is not null)
        {
            widget.MoveTo(group.X + 24, group.Y + 24);
            widget.SetStackState(0, 1);
            widget.ShowNoActivate();
        }

        if (group.Widgets.Count <= 1)
        {
            _stacks.Remove(group);
            foreach (var remaining in group.Widgets)
            {
                _stackOf.Remove(remaining);
                var other = WindowFor(remaining);
                if (other is null) continue;

                other.SetStackState(0, 1);
                other.MoveTo(group.X, group.Y);
                other.ShowNoActivate();
            }
        }
        else
        {
            if (group.Active == kind) group.Active = group.Widgets[0];
            ApplyStack(group);
        }

        SaveStacks();
        SettingsStore.Save(_settings);
    }

    private WidgetWindow? FindStackTarget(WidgetWindow dragged)
    {
        var rect = dragged.GetScreenRect();
        var draggedArea = (double)rect.Width * rect.Height;
        WidgetWindow? best = null;
        var bestOverlap = 0.0;

        foreach (var other in Widgets)
        {
            if (ReferenceEquals(other, dragged) || !other.IsShown) continue;

            if (_stackOf.TryGetValue(other.Kind, out var otherGroup) &&
                _stackOf.TryGetValue(dragged.Kind, out var draggedGroup) &&
                ReferenceEquals(otherGroup, draggedGroup))
            {
                continue;
            }

            var bounds = other.GetScreenRect();
            var overlapX = Math.Max(0, Math.Min(rect.Right, bounds.Right) - Math.Max(rect.Left, bounds.Left));
            var overlapY = Math.Max(0, Math.Min(rect.Bottom, bounds.Bottom) - Math.Max(rect.Top, bounds.Top));
            var overlap = (double)overlapX * overlapY;
            var smaller = Math.Min(draggedArea, (double)bounds.Width * bounds.Height);

            if (smaller <= 0 || overlap / smaller < 0.35) continue;
            if (overlap > bestOverlap)
            {
                bestOverlap = overlap;
                best = other;
            }
        }

        return best;
    }

    private WidgetWindow? WindowFor(WidgetKind kind) => kind switch
    {
        WidgetKind.Clock => _clockWindow,
        WidgetKind.Weather => _weatherWindow,
        WidgetKind.Music => _musicWindow,
        WidgetKind.Mouse => _mouseWindow,
        WidgetKind.Volume => _volumeWindow,
        WidgetKind.StreamDeck => _deckWindow,
        WidgetKind.Ai => _aiWindow,
        _ => _audioWindow,
    };

    private bool Wanted(WidgetKind kind) => kind switch
    {
        WidgetKind.Clock => _settings.ShowClock,
        WidgetKind.Weather => _settings.ShowWeather,
        WidgetKind.Music => _settings.ShowMusic,
        WidgetKind.Mouse => _settings.ShowMouse,
        WidgetKind.Volume => _settings.ShowVolume,
        WidgetKind.StreamDeck => _settings.ShowStreamDeck,
        WidgetKind.Ai => _settings.ShowAi,
        _ => _settings.ShowAudio,
    };

    private static WidgetKind? ParseKind(string? name) =>
        Enum.TryParse<WidgetKind>(name, ignoreCase: true, out var kind) ? kind : null;

    private sealed class StackGroup
    {
        public List<WidgetKind> Widgets { get; } = new();

        public WidgetKind Active { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public double WidthDip { get; set; }

        public double HeightDip { get; set; }
    }

    private enum DragMode
    {
        None,
        Move,
        Swipe,
    }

    private void OnResizeEnded(WidgetWindow widget)
    {
        SaveSize(widget);

        if (_stackOf.TryGetValue(widget.Kind, out var group))
        {
            group.WidthDip = widget.WidthDip;
            group.HeightDip = widget.HeightDip;
            SaveStacks();
        }

        SettingsStore.Save(_settings);
    }

    private void SaveSize(WidgetWindow widget)
    {
        switch (widget.Kind)
        {
            case WidgetKind.Clock:
                _settings.ClockW = widget.WidthDip;
                _settings.ClockH = widget.HeightDip;
                break;
            case WidgetKind.Weather:
                _settings.WeatherW = widget.WidthDip;
                _settings.WeatherH = widget.HeightDip;
                break;
            case WidgetKind.Music:
                _settings.MusicW = widget.WidthDip;
                _settings.MusicH = widget.HeightDip;
                break;
            case WidgetKind.Mouse:
                _settings.MouseW = widget.WidthDip;
                _settings.MouseH = widget.HeightDip;
                break;
            case WidgetKind.Volume:
                _settings.VolumeW = widget.WidthDip;
                _settings.VolumeH = widget.HeightDip;
                break;
            case WidgetKind.StreamDeck:
                _settings.StreamDeckW = widget.WidthDip;
                _settings.StreamDeckH = widget.HeightDip;
                break;
            case WidgetKind.Ai:
                _settings.AiW = widget.WidthDip;
                _settings.AiH = widget.HeightDip;
                break;
            case WidgetKind.Audio:
                _settings.AudioW = widget.WidthDip;
                _settings.AudioH = widget.HeightDip;
                break;
        }
    }

    private void SavePosition(WidgetWindow widget, int x, int y)
    {
        switch (widget.Kind)
        {
            case WidgetKind.Clock:
                _settings.ClockX = x;
                _settings.ClockY = y;
                break;
            case WidgetKind.Weather:
                _settings.WeatherX = x;
                _settings.WeatherY = y;
                break;
            case WidgetKind.Music:
                _settings.MusicX = x;
                _settings.MusicY = y;
                break;
            case WidgetKind.Mouse:
                _settings.MouseX = x;
                _settings.MouseY = y;
                break;
            case WidgetKind.Volume:
                _settings.VolumeX = x;
                _settings.VolumeY = y;
                break;
            case WidgetKind.StreamDeck:
                _settings.StreamDeckX = x;
                _settings.StreamDeckY = y;
                break;
            case WidgetKind.Ai:
                _settings.AiX = x;
                _settings.AiY = y;
                break;
            case WidgetKind.Audio:
                _settings.AudioX = x;
                _settings.AudioY = y;
                break;
        }
    }

    private void ApplyDefaultSizes()
    {
        _clockWindow.SetSizeDip(ClockWidth, CardHeight);
        _weatherWindow.SetSizeDip(WeatherWidth, CardHeight);
        _musicWindow.SetSizeDip(MusicWidth, CardHeight);
        _mouseWindow.SetSizeDip(MouseWidth, MouseHeight);
        _volumeWindow.SetSizeDip(VolumeWidth, VolumeHeight);
        _deckWindow.SetSizeDip(DeckWidth, DeckHeight);
        _aiWindow.SetSizeDip(AiWidth, AiHeight);
        _audioWindow.SetSizeDip(AudioWidth, AudioHeight);
    }

    private void ResetLayout()
    {
        if (_animating) return;

        foreach (var group in _stacks)
        {
            foreach (var kind in group.Widgets) WindowFor(kind)?.SetStackState(0, 1);
        }

        _stacks.Clear();
        _stackOf.Clear();
        _settings.Stacks = new();
        ApplyDefaultSizes();

        var scale = GetDpiForWindow(_clockWindow.Hwnd) / 96.0;
        var work = DisplayArea.Primary.WorkArea;
        var gap = (int)Math.Round(GapDip * scale);
        var margin = (int)Math.Round(MarginDip * scale);

        var colA = work.X + work.Width - margin - _aiWindow.PixelWidth;
        var colB = colA - _musicWindow.PixelWidth - gap;
        var colC = colB - _clockWindow.PixelWidth - gap;

        var ay = work.Y + margin;
        MoveAndSave(_aiWindow, colA, ay);
        ay += _aiWindow.PixelHeight + gap;
        MoveAndSave(_volumeWindow, colA, ay);
        ay += _volumeWindow.PixelHeight + gap;
        MoveAndSave(_audioWindow, colA, ay);

        var by = work.Y + margin;
        MoveAndSave(_musicWindow, colB, by);
        by += _musicWindow.PixelHeight + gap;
        MoveAndSave(_deckWindow, colB, by);
        by += _deckWindow.PixelHeight + gap;
        MoveAndSave(_mouseWindow, colB, by);

        var cy = work.Y + margin;
        MoveAndSave(_clockWindow, colC, cy);
        cy += _clockWindow.PixelHeight + gap;
        MoveAndSave(_weatherWindow, colC, cy);

        SettingsStore.Save(_settings);
    }

    private void MoveAndSave(WidgetWindow widget, int x, int y)
    {
        widget.MoveTo(x, y);
        SavePosition(widget, x, y);
    }

    // -------------------------------------------------------------- visibility

    private void ApplyVisibility(bool save = true)
    {
        // A widget that gets switched off must leave its stack first.
        foreach (var widget in Widgets.ToList())
        {
            if (!Wanted(widget.Kind) && _stackOf.ContainsKey(widget.Kind))
            {
                Unstack(widget.Kind);
                widget.Hide();
            }
        }

        foreach (var widget in Widgets)
        {
            if (_stackOf.ContainsKey(widget.Kind)) continue;
            SetVisible(widget, Wanted(widget.Kind));
        }

        foreach (var group in _stacks) ApplyStack(group);

        SyncTray();

        if (save) SettingsStore.Save(_settings);
    }

    private static void SetVisible(WidgetWindow widget, bool visible)
    {
        if (visible) widget.ShowNoActivate();
        else widget.Hide();
    }

    private void RestoreDesktopWindows()
    {
        if (_closing || _animating) return;

        foreach (var widget in Widgets)
        {
            if (!Wanted(widget.Kind)) continue;
            if (_stackOf.TryGetValue(widget.Kind, out var group) && group.Active != widget.Kind) continue;

            if (!widget.IsShown)
            {
                widget.ShowNoActivate();
            }
            else if (!widget.IsActive)
            {
                widget.SendToBottom();
            }
        }
    }

    // ------------------------------------------------------------------- tray

    private void SetupTray()
    {
        try
        {
            _tray = new TrayIcon(_clockWindow.Hwnd);
            _tray.Command += OnTrayCommand;
            SyncTray();
        }
        catch (Exception ex)
        {
            Log.Write("tray failed: " + ex.Message);
        }
    }

    private void SyncTray()
    {
        if (_tray is null) return;

        _tray.ShowClock = _settings.ShowClock;
        _tray.ShowWeather = _settings.ShowWeather;
        _tray.ShowMusic = _settings.ShowMusic;
        _tray.ShowMouse = _settings.ShowMouse;
        _tray.ShowVolume = _settings.ShowVolume;
        _tray.ShowStreamDeck = _settings.ShowStreamDeck;
        _tray.ShowAi = _settings.ShowAi;
        _tray.ShowAudio = _settings.ShowAudio;
        _tray.StartWithWindows = _settings.StartWithWindows;
    }

    private void OnTrayCommand(int id)
    {
        switch (id)
        {
            case CommandIds.Settings:
                OpenSettings();
                break;
            case CommandIds.ToggleClock:
                _settings.ShowClock = !_settings.ShowClock;
                ApplyVisibility();
                break;
            case CommandIds.ToggleWeather:
                _settings.ShowWeather = !_settings.ShowWeather;
                ApplyVisibility();
                break;
            case CommandIds.ToggleMusic:
                _settings.ShowMusic = !_settings.ShowMusic;
                ApplyVisibility();
                break;
            case CommandIds.ToggleMouse:
                _settings.ShowMouse = !_settings.ShowMouse;
                ApplyVisibility();
                break;
            case CommandIds.ToggleVolume:
                _settings.ShowVolume = !_settings.ShowVolume;
                ApplyVisibility();
                break;
            case CommandIds.ToggleStreamDeck:
                _settings.ShowStreamDeck = !_settings.ShowStreamDeck;
                ApplyVisibility();
                break;
            case CommandIds.ToggleAi:
                _settings.ShowAi = !_settings.ShowAi;
                ApplyVisibility();
                break;
            case CommandIds.ToggleAudio:
                _settings.ShowAudio = !_settings.ShowAudio;
                ApplyVisibility();
                break;
            case CommandIds.RefreshWeather:
                _ = RefreshWeatherAsync(showLoading: true);
                break;
            case CommandIds.ResetLayout:
                ResetLayout();
                break;
            case CommandIds.CheckForUpdates:
                OpenSettings(checkUpdates: true);
                break;
            case CommandIds.ToggleAutostart:
                ToggleAutostart();
                break;
            case CommandIds.Exit:
                ExitApp();
                break;
        }
    }

    // ---------------------------------------------------------------- settings

    private void OpenSettings(bool checkUpdates = false)
    {
        try
        {
            if (_settingsWindow is not null)
            {
                _settingsWindow.Activate();
                if (checkUpdates) _settingsWindow.BeginUpdateCheck();
                return;
            }

            var window = new SettingsWindow(
                _settings, _weather, (info, report) => InstallUpdateAsync(info, report));
            window.Saved += (_, _) =>
            {
                ApplyVisibility();
                ApplyAutostartPreference();
                _ = RefreshWeatherAsync(showLoading: true);
                SyncTray();
            };

            window.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow = window;
            window.Activate();
            if (checkUpdates) window.BeginUpdateCheck();
        }
        catch (Exception ex)
        {
            Log.Write("settings window failed: " + ex);
        }
    }

    private void ApplyAutostartPreference()
    {
        if (_settings.StartWithWindows)
        {
            Autostart.Set(true);
        }

        _settings.StartWithWindows = Autostart.IsEnabled();
    }

    private void ToggleAutostart()
    {
        _settings.StartWithWindows = !_settings.StartWithWindows;
        Autostart.Set(_settings.StartWithWindows);
        _settings.StartWithWindows = Autostart.IsEnabled();
        SettingsStore.Save(_settings);
        SyncTray();
    }

    // -------------------------------------------------------------------- data

    private async void OnTick(DispatcherQueueTimer sender, object args)
    {
        try
        {
            _clockCard.Update(DateTime.Now);

            _tickCount++;
            if (_tickCount % 2 == 0)
            {
                await UpdateMediaAsync();
            }
        }
        catch (Exception ex)
        {
            Log.Write("tick failed: " + ex.Message);
        }
    }

    private async Task RefreshWeatherAsync(bool showLoading)
    {
        try
        {
            if (showLoading) _weatherCard.ShowLoading();

            var snapshot = await _weather.FetchAsync(_settings.UseFahrenheit);
            _weatherCard.Apply(snapshot, _settings.UseFahrenheit);

            if (_settings.Latitude is null && _weather.Latitude is not null)
            {
                _settings.Latitude = _weather.Latitude;
                _settings.Longitude = _weather.Longitude;
                _settings.PlaceName = _weather.PlaceName;
                SettingsStore.Save(_settings);
            }
        }
        catch (Exception ex)
        {
            _weatherCard.ShowError("Weather unavailable");
            Log.Write("weather failed: " + ex.Message);
        }
    }

    private async Task WeatherLoopAsync()
    {
        while (!_closing)
        {
            await Task.Delay(TimeSpan.FromMinutes(15));
            if (_closing) break;
            await RefreshWeatherAsync(showLoading: false);
        }
    }

    private async Task UpdateMediaAsync()
    {
        if (_mediaBusy || _closing) return;

        _mediaBusy = true;
        try
        {
            var snapshot = await _media.QueryAsync();
            if (snapshot is null)
            {
                _musicCard.Clear();
            }
            else
            {
                await _musicCard.ApplyAsync(snapshot);
            }
        }
        catch (Exception ex)
        {
            Log.Write("media failed: " + ex.Message);
        }
        finally
        {
            _mediaBusy = false;
        }
    }

    private void TrackForeground()
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return;

        GetWindowThreadProcessId(foreground, out var pid);
        if (pid != _ourPid)
        {
            _lastForeground = foreground;
        }
    }

    /// <summary>
    /// Widgets are non-activating, but WinUI can still pull the foreground to the
    /// clicked window. Put the previous app back before sending a macro.
    /// </summary>
    private void RunMacro(string keys)
    {
        var foreground = GetForegroundWindow();
        if (foreground != IntPtr.Zero)
        {
            GetWindowThreadProcessId(foreground, out var pid);
            if (pid == _ourPid && _lastForeground != IntPtr.Zero)
            {
                SetForegroundWindow(_lastForeground);
                Thread.Sleep(80);
            }
        }

        MacroService.Execute(keys);
    }

    private async Task RefreshAudioAsync()
    {
        if (_audioBusy || _closing) return;

        _audioBusy = true;
        try
        {
            var (snapshot, outputs, inputs) = await Task.Run(() => (
                AudioService.GetSnapshot(),
                AudioService.GetDevices(AudioDataFlow.Render),
                AudioService.GetDevices(AudioDataFlow.Capture)));

            _volumeCard.Apply(snapshot);
            _audioCard.Refresh(outputs, inputs);
        }
        catch (Exception ex)
        {
            Log.Write("audio refresh failed: " + ex.Message);
        }
        finally
        {
            _audioBusy = false;
        }
    }

    private void RunDeckAction(DeckActionDefinition action)
    {
        try
        {
            switch ((action.Type ?? string.Empty).ToLowerInvariant())
            {
                case "macro":
                    RunMacro(action.Value);
                    break;
                default:
                    if (!string.IsNullOrWhiteSpace(action.Value))
                    {
                        Process.Start(new ProcessStartInfo(action.Value) { UseShellExecute = true });
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Write("deck action failed: " + ex.Message);
        }
    }

    private async Task AskAiAsync(string prompt)
    {
        var key = SecretStore.Unprotect(_settings.AiKeyProtected ?? string.Empty);

        _aiCard.ShowThinking();

        try
        {
            var answer = await _ai.AskAsync(prompt, key, _settings.AiModel, _settings.AiBaseUrl, _settings.AiProvider);
            _aiCard.ShowAnswer(answer, _settings.AiModel);
        }
        catch (Exception ex)
        {
            _aiCard.ShowError(ex.Message);
            Log.Write("ai failed: " + ex.Message);
        }
    }

    // ----------------------------------------------------------------- updates

    private async Task AutoUpdateStartupAsync()
    {
        // Give the widgets and tray time to come up before touching the network.
        await Task.Delay(TimeSpan.FromSeconds(12));
        if (_closing) return;
        await AutoUpdateTickAsync();
    }

    private async Task AutoUpdateTickAsync()
    {
        if (_closing || !_settings.AutoUpdate) return;

        try
        {
            var info = await UpdateService.CheckAsync(_http);
            if (_closing) return;

            if (info is null)
            {
                Log.Write($"update check: v{UpdateService.CurrentVersionText} is up to date");
                return;
            }

            Log.Write($"update available: v{info.VersionText} ({info.AssetName}, checksum={info.ChecksumSource ?? "none"})");

            if (!_settings.AutoUpdate) return;

            if (string.IsNullOrEmpty(info.Sha256))
            {
                Log.Write("update skipped: release has no SHA-256 checksum");
                return;
            }

            if (UpdateService.WasRecentAttempt(
                    _settings.LastUpdateAttempt, info.VersionText, DateTime.UtcNow, UpdateService.AutoInstallRetryWindow))
            {
                Log.Write($"update skipped: v{info.VersionText} was attempted recently");
                return;
            }

            if (_dragMode != DragMode.None)
            {
                Log.Write("update postponed: a widget is being dragged");
                return;
            }

            await InstallUpdateAsync(info, progress: null);
        }
        catch (Exception ex)
        {
            Log.Write("update check failed: " + ex.Message);
        }
    }

    private async Task<bool> InstallUpdateAsync(UpdateInfo info, Action<string>? progress)
    {
        if (_closing) return false;
        if (_updateInstalling) return true;

        if (!await _updateGate.WaitAsync(0))
        {
            progress?.Invoke("Another update check is already in progress.");
            return false;
        }

        try
        {
            if (string.IsNullOrEmpty(info.Sha256))
            {
                progress?.Invoke("This release does not publish an installer checksum.");
                return false;
            }

            progress?.Invoke($"Downloading WidgetDesk {info.VersionText}\u2026");

            var lastPercent = -1;
            var downloadProgress = new Progress<double>(value =>
            {
                var percent = (int)Math.Round(Math.Clamp(value, 0, 1) * 100);
                if (percent == lastPercent) return;
                lastPercent = percent;
                progress?.Invoke($"Downloading WidgetDesk {info.VersionText}\u2026 {percent}%");
            });

            using var downloadTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            var installer = await UpdateService.DownloadAsync(
                _http, info, downloadProgress, ct: downloadTimeout.Token);
            if (_closing) return false;

            Log.Write($"update ready: {info.AssetName} v{info.VersionText}, SHA-256 verified ({info.ChecksumSource})");

            // Record the attempt before launching the installer so a failed
            // install/relaunch cannot turn into an update loop.
            _settings.LastUpdateAttempt = UpdateService.FormatAttempt(info.VersionText, DateTime.UtcNow);
            SettingsStore.Save(_settings);

            _updateInstalling = true;
            progress?.Invoke($"Installing WidgetDesk {info.VersionText}\u2026");
            UpdateService.StartInstaller(installer);
            Log.Write($"update installer started: {Path.GetFileName(installer)}; exiting v{UpdateService.CurrentVersionText}");

            ExitApp();
            return true;
        }
        catch (Exception ex)
        {
            _updateInstalling = false;
            Log.Write("update install failed: " + ex);
            progress?.Invoke("Update failed: " + ex.Message);
            return false;
        }
        finally
        {
            _updateGate.Release();
        }
    }

    // -------------------------------------------------------------------- exit

    private void ExitApp()
    {
        if (_closing) return;

        _closing = true;
        _tick.Stop();
        _audioTick.Stop();
        _trim.Stop();
        _guard.Stop();
        _updateCheck.Stop();
        _tray?.Dispose();
        _tray = null;

        SettingsStore.Save(_settings);

        foreach (var widget in Widgets.ToList())
        {
            widget.Close();
        }

        Application.Current.Exit();
    }
}
