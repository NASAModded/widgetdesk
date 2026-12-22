using System.Runtime.InteropServices;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WidgetDesk.Interop;
using WidgetDesk.Services;
using Windows.Graphics;
using WinRT.Interop;
using static WidgetDesk.Interop.Native;

namespace WidgetDesk;

internal enum WidgetKind
{
    Clock,
    Weather,
    Music,
    Mouse,
    Volume,
    StreamDeck,
    Ai,
    Audio,
}

/// <summary>
/// A single widget window: borderless, acrylic-backed, and kept at the bottom
/// of the z-order so it behaves like part of the desktop. The AI chat is the
/// one interactive window, so it can take keyboard focus while in use.
/// </summary>
internal sealed class WidgetWindow : Window
{
    private readonly IntPtr _hwnd;
    private readonly WndProcDelegate _wndProc;
    private readonly IntPtr _previousProc;
    private double _widthDip;
    private double _heightDip;
    private readonly double _minWidthDip;
    private readonly double _minHeightDip;
    private readonly double _maxWidthDip;
    private readonly double _maxHeightDip;
    private bool _resizing;
    private POINT _resizeCursor;
    private double _resizeStartWidth;
    private double _resizeStartHeight;
    private readonly bool _interactive;
    private readonly Grid _host;
    private readonly TranslateTransform _contentShift = new();
    private bool _isActive;

    private bool _dragging;
    private POINT _dragCursor;
    private RECT _dragRect;

    public WidgetWindow(
        WidgetKind kind,
        FrameworkElement card,
        int widthDip,
        int heightDip,
        string title,
        bool interactive = false,
        int minWidth = 200,
        int minHeight = 120,
        int maxWidth = 800,
        int maxHeight = 800)
    {
        Kind = kind;
        _interactive = interactive;
        _minWidthDip = minWidth;
        _minHeightDip = minHeight;
        _maxWidthDip = maxWidth;
        _maxHeightDip = maxHeight;
        Card = card;
        _widthDip = widthDip;
        _heightDip = heightDip;
        Title = title;

        var backdrop = CreateBackdrop();
        var host = BuildHost(card, backdrop);
        _host = host;
        host.RenderTransform = _contentShift;
        host.Children.Add(CreateResizeGrip());
        host.Children.Add(CreateStackBar());
        Content = host;
        if (backdrop is not null)
        {
            SystemBackdrop = backdrop;
        }

        _hwnd = WindowNative.GetWindowHandle(this);

        AppWindow.IsShownInSwitchers = false;

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = false;
        }

        var style = (long)GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        style |= WS_EX_TOOLWINDOW;
        if (!interactive)
        {
            style |= WS_EX_NOACTIVATE;
        }
        style &= ~WS_EX_APPWINDOW;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (IntPtr)style);

        var corner = DWMWCP_ROUND;
        DwmSetWindowAttribute(_hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

        // Strip the thin dialog frame WinUI leaves behind; it draws as a light
        // 1px outline that fights the acrylic surface.
        var windowStyle = (long)GetWindowLongPtr(_hwnd, GWL_STYLE);
        windowStyle &= ~(WS_CAPTION | WS_DLGFRAME | WS_BORDER | WS_THICKFRAME);
        SetWindowLongPtr(_hwnd, GWL_STYLE, (IntPtr)windowStyle);
        SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);

        _wndProc = WndProc;
        _previousProc = SetWindowLongPtr(_hwnd, GWLP_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(_wndProc));

        ApplySize();

        if (interactive)
        {
            Activated += (_, e) =>
            {
                _isActive = e.WindowActivationState != WindowActivationState.Deactivated;
                if (!_isActive)
                {
                    DispatcherQueue.TryEnqueue(SendToBottom);
                }
            };
        }

        card.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPointerPressed), true);
        card.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnPointerMoved), true);
        card.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnPointerReleased), true);
        card.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(OnPointerReleased), true);
    }

    public WidgetKind Kind { get; }

    public FrameworkElement Card { get; }

    public IntPtr Hwnd => _hwnd;

    public int PixelWidth { get; private set; }

    public int PixelHeight { get; private set; }

    public POINT DragCursor => _dragCursor;

    public RECT DragRect => _dragRect;

    public bool IsShown => IsWindowVisible(_hwnd) && !IsIconic(_hwnd);

    public bool IsActive => _isActive;

    public event Action<WidgetWindow, POINT>? DragMoved;

    public event Action<WidgetWindow, POINT>? DragEnded;

    public event Action<WidgetWindow>? ResizeEnded;

    public double WidthDip => _widthDip;

    public double HeightDip => _heightDip;

    public event Action<WidgetWindow, int>? StackCycleRequested;

    public event Action<WidgetWindow>? StackDetachRequested;

    private Border? _stackBar;
    private TextBlock? _stackCount;

    public double ContentOffsetX => _contentShift.X;

    public double ContentOpacity => _host.Opacity;

    /// <summary>Slides and fades the content without moving the acrylic window.</summary>
    public void SetContentTransition(double offsetX, double opacity)
    {
        _contentShift.X = offsetX;
        _host.Opacity = Math.Clamp(opacity, 0, 1);
    }

    public void SetStackState(int index, int count)
    {
        if (_stackBar is null || _stackCount is null) return;

        if (count <= 1)
        {
            _stackBar.Visibility = Visibility.Collapsed;
            return;
        }

        _stackCount.Text = $"{index + 1} / {count}";
        _stackBar.Visibility = Visibility.Visible;
    }

    private UIElement CreateStackBar()
    {
        _stackCount = new TextBlock
        {
            FontSize = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Application.Current.Resources.TryGetValue(
                "TextFillColorSecondaryBrush", out var value) && value is Brush brush
                ? brush
                : new SolidColorBrush(Microsoft.UI.Colors.Gray),
        };

        var previous = StackButton("\uE76B", -1);
        var next = StackButton("\uE76C", 1);

        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1 };
        panel.Children.Add(previous);
        panel.Children.Add(_stackCount);
        panel.Children.Add(next);

        var detach = new Button
        {
            Width = 18,
            Height = 20,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(9),
            Content = new FontIcon { Glyph = "\uE711", FontSize = 8 },
            Style = (Style)Application.Current.Resources["WidgetIconButton"],
            Margin = new Thickness(2, 0, 0, 0),
        };
        ToolTipService.SetToolTip(detach, "Remove from stack");
        detach.Click += (_, _) =>
        {
            StackDetachRequested?.Invoke(this);
        };
        panel.Children.Add(detach);

        _stackBar = new Border
        {
            Child = panel,
            Background = Application.Current.Resources.TryGetValue(
                "ControlFillColorSecondaryBrush", out var fill) && fill is Brush fillBrush
                ? fillBrush
                : new SolidColorBrush(Microsoft.UI.Colors.Black),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(4, 0, 4, 0),
            Height = 20,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 0, 0),
            Visibility = Visibility.Collapsed,
        };

        return _stackBar;
    }

    private Button StackButton(string glyph, int delta)
    {
        var button = new Button
        {
            Width = 20,
            Height = 20,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(10),
            Content = new FontIcon { Glyph = glyph, FontSize = 9 },
            Style = (Style)Application.Current.Resources["WidgetIconButton"],
        };
        button.Click += (_, _) =>
        {
            StackCycleRequested?.Invoke(this, delta);
        };
        return button;
    }

    public void SetSizeDip(double width, double height)
    {
        _widthDip = Math.Clamp(width, _minWidthDip, _maxWidthDip);
        _heightDip = Math.Clamp(height, _minHeightDip, _maxHeightDip);
        ApplySize();
    }

    private UIElement CreateResizeGrip()
    {
        var grip = new Border
        {
            Width = 18,
            Height = 18,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = new TextBlock
            {
                Text = "\u25E2",
                FontSize = 9,
                Opacity = 0.75,
                Foreground = Application.Current.Resources.TryGetValue(
                    "TextFillColorTertiaryBrush", out var value) && value is Brush brush
                    ? brush
                    : new SolidColorBrush(Microsoft.UI.Colors.Gray),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };

        grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;

            GetCursorPos(out _resizeCursor);
            _resizeStartWidth = _widthDip;
            _resizeStartHeight = _heightDip;
            _resizing = true;
            grip.CapturePointer(e.Pointer);
            e.Handled = true;
        };

        grip.PointerMoved += (_, e) =>
        {
            if (!_resizing) return;

            GetCursorPos(out var cursor);
            var scale = GetDpiForWindow(_hwnd) / 96.0;
            if (scale <= 0) scale = 1;

            SetSizeDip(
                _resizeStartWidth + (cursor.X - _resizeCursor.X) / scale,
                _resizeStartHeight + (cursor.Y - _resizeCursor.Y) / scale);
        };

        void Finish(object sender, PointerRoutedEventArgs e)
        {
            if (!_resizing) return;

            _resizing = false;
            grip.ReleasePointerCapture(e.Pointer);
            ResizeEnded?.Invoke(this);
            e.Handled = true;
        }

        grip.PointerReleased += Finish;
        grip.PointerCaptureLost += Finish;

        return grip;
    }

    private static SystemBackdrop? CreateBackdrop()
    {
        return AcrylicBackdrop.IsSupported ? new AcrylicBackdrop() : null;
    }

    private static Grid BuildHost(FrameworkElement card, SystemBackdrop? backdrop)
    {
        var host = new Grid();

        // Without a system backdrop (older Windows), fall back to the standard
        // window colour so text stays legible.
        if (backdrop is null)
        {
            host.Background = Application.Current.Resources.TryGetValue(
                "SolidBackgroundFillColorBaseBrush", out var fill) && fill is Brush brush
                ? brush
                : new SolidColorBrush(Microsoft.UI.Colors.Black);
        }

        host.Children.Add(card);
        return host;
    }

    public void ApplySize()
    {
        var dpi = GetDpiForWindow(_hwnd);
        if (dpi == 0) dpi = 96;

        var scale = dpi / 96.0;
        PixelWidth = (int)Math.Ceiling(_widthDip * scale);
        PixelHeight = (int)Math.Ceiling(_heightDip * scale);

        AppWindow.ResizeClient(new SizeInt32(PixelWidth, PixelHeight));
    }

    public RECT GetScreenRect()
    {
        GetWindowRect(_hwnd, out var rect);
        return rect;
    }

    public void MoveTo(int x, int y) => AppWindow.Move(new PointInt32(x, y));

    public void ShowNoActivate()
    {
        EnableWindow(_hwnd, true);
        ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
        SendToBottom();
    }

    /// <summary>Keeps the widget behind every normal app window.</summary>
    public void SendToBottom()
    {
        // An active interactive widget (the AI chat) must stay above apps.
        if (_interactive && _isActive) return;

        SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void Hide()
    {
        // A hidden WinUI window can still own a live input island, so disable
        // it as well; otherwise clicks fall into the invisible stacked card.
        ShowWindow(_hwnd, SW_HIDE);
        EnableWindow(_hwnd, false);
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_WINDOWPOSCHANGING:
                // Never let a widget rise above normal app windows.
                var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                if ((pos.flags & SWP_NOZORDER) == 0 && !(_interactive && _isActive))
                {
                    pos.hwndInsertAfter = HWND_BOTTOM;
                    pos.flags |= SWP_NOACTIVATE;
                    Marshal.StructureToPtr(pos, lParam, false);
                }
                break;

            case WM_MOUSEACTIVATE:
                return _interactive ? MA_ACTIVATE : MA_NOACTIVATE;

            case WM_SYSCOMMAND:
                if ((wParam.ToInt64() & 0xFFF0) == SC_MINIMIZE)
                {
                    return IntPtr.Zero;
                }
                break;

            case WM_SIZE:
                if (wParam.ToInt64() == SIZE_MINIMIZED)
                {
                    ShowWindow(hwnd, SW_SHOWNOACTIVATE);
                    return IntPtr.Zero;
                }
                break;

            case WM_DPICHANGED:
                ApplySize();
                break;
        }

        return CallWindowProc(_previousProc, hwnd, msg, wParam, lParam);
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(Card).Properties;
        if (props.IsRightButtonPressed) return;
        if (IsInteractiveSource(e.OriginalSource)) return;

        GetCursorPos(out _dragCursor);
        GetWindowRect(_hwnd, out _dragRect);
        _dragging = true;
        Card.CapturePointer(e.Pointer);
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;

        GetCursorPos(out var cursor);
        DragMoved?.Invoke(this, cursor);
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;

        _dragging = false;
        Card.ReleasePointerCapture(e.Pointer);

        GetCursorPos(out var cursor);
        DragEnded?.Invoke(this, cursor);
    }

    private bool IsInteractiveSource(object? source)
    {
        var node = source as DependencyObject;
        while (node is not null && !ReferenceEquals(node, Card))
        {
            // Buttons, text entry, sliders and pickers own their pointer input;
            // anything else on the card surface is a drag handle.
            if (node is ButtonBase or TextBox or PasswordBox or ComboBox
                or RangeBase or ToggleSwitch)
            {
                return true;
            }

            node = VisualTreeHelper.GetParent(node);
        }

        return false;
    }
}
