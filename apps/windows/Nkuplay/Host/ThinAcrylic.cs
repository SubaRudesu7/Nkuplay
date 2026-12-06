using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Nkuplay.Host;

/// <summary>
/// 单独的小窗口（登录）的底：调淡的亚克力，和应用里的玻璃一样（浅色 rgba(243,243,243,.6)，深色 #1c1c1c），
/// 透出后面模糊的主窗口。窗口不在前台时系统换成实色。
/// </summary>
internal sealed partial class ThinAcrylic(bool dark) : SystemBackdrop
{
    private DesktopAcrylicController? controller;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        controller = new DesktopAcrylicController
        {
            TintColor = dark ? Color.FromArgb(0xFF, 0x1C, 0x1C, 0x1C) : Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3),
            TintOpacity = 0,
            LuminosityOpacity = 0.6f,
            FallbackColor = dark ? Color.FromArgb(0xFF, 0x2B, 0x2B, 0x2B) : Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3),
        };
        controller.AddSystemBackdropTarget(target);
        controller.SetSystemBackdropConfiguration(GetDefaultSystemBackdropConfiguration(target, root));
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        controller?.RemoveSystemBackdropTarget(target);
        controller?.Dispose();
        controller = null;
    }
}
