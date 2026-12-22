using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace WidgetDesk;

/// <summary>
/// Acrylic with a lighter tint than the stock <see cref="DesktopAcrylicBackdrop"/>,
/// so the blurred wallpaper reads through the way it does in the Windows 11
/// Start menu. Mica is deliberately not used here: its tint is much heavier and
/// looks flat on a desktop surface.
/// </summary>
internal sealed class AcrylicBackdrop : SystemBackdrop
{
    private DesktopAcrylicController? _controller;
    private SystemBackdropConfiguration? _configuration;

    public static bool IsSupported => DesktopAcrylicController.IsSupported();

    protected override void OnTargetConnected(
        ICompositionSupportsSystemBackdrop connectedTarget,
        XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);

        var dark = Application.Current.RequestedTheme == ApplicationTheme.Dark;

        _configuration = new SystemBackdropConfiguration
        {
            IsInputActive = true,
            Theme = dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light,
        };

        _controller = new DesktopAcrylicController
        {
            Kind = DesktopAcrylicKind.Base,
            TintColor = dark
                ? Color.FromArgb(255, 24, 24, 27)
                : Color.FromArgb(255, 246, 246, 248),
            TintOpacity = dark ? 0.22f : 0.35f,
            LuminosityOpacity = dark ? 0.85f : 0.9f,
        };

        _controller.AddSystemBackdropTarget(connectedTarget);
        _controller.SetSystemBackdropConfiguration(_configuration);
    }

    protected override void OnTargetDisconnected(
        ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        _controller?.RemoveSystemBackdropTarget(disconnectedTarget);
        _controller?.Dispose();
        _controller = null;
        _configuration = null;

        base.OnTargetDisconnected(disconnectedTarget);
    }
}
