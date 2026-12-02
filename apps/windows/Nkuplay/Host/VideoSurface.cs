using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;

namespace Nkuplay.Host;

/// <summary>
/// 把 <see cref="SwapChainPanel"/> 交给播放内核：内核要的是它的原生接口 <c>ISwapChainPanelNative</c>，
/// 在自己的线程上把交换链设给它。
/// </summary>
internal static class VideoSurface
{
    /// <summary>WinUI 3 的 <c>ISwapChainPanelNative</c>（和系统 XAML 的那个标识符不同）。</summary>
    private static readonly Guid PanelNative = new("63aad0b8-7c24-40ff-85a8-640d944cc325");

    /// <summary>面板的原生接口，已经加过一次引用；用完（放开表面以后）交给 <see cref="Release"/>。</summary>
    public static IntPtr Acquire(SwapChainPanel panel)
    {
        var unknown = WinRT.MarshalInspectable<SwapChainPanel>.FromManaged(panel);
        try
        {
            var iid = PanelNative;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in iid, out var native));
            return native;
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    public static void Release(IntPtr native)
    {
        if (native != IntPtr.Zero)
        {
            Marshal.Release(native);
        }
    }
}
