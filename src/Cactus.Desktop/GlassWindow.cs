using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Cactus.Desktop;

/// <summary>Lets the blurred desktop shine through the background of a window.</summary>
/// <remarks>
/// Windows 10 has no official way for a program like this one. When a version of Windows ignores the request for the blur,
/// the bars are still dark or light enough to read them.
/// </remarks>
public static class GlassWindow
{
    // How much of its own color the window keeps
    private const byte Tint = 0xB8;

    /// <param name="page">The place of the pages, which always has a solid background.</param>
    public static void Apply(Window window, System.Windows.Controls.Panel page, bool isOn)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource { CompositionTarget: { } target } source) return;
        if (isOn)
        {
            var color = window.FindResource("Background") is SolidColorBrush { Color: var solid } ? solid : Colors.Black;
            color.A = Tint;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            page.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "Background");
            window.Background = brush;
            target.BackgroundColor = Colors.Transparent;
        }
        else
        {
            page.ClearValue(System.Windows.Controls.Panel.BackgroundProperty);
            window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Background");
            target.BackgroundColor = Colors.Black;
        }

        // With an empty region, Windows respects see-through pixels, but draws no frame or buttons of its own
        var region = CreateRectRgn(0, 0, -1, -1);
        var behind = new BlurBehind { Flags = 1 | 2, IsOn = isOn, Region = region };
        _ = DwmEnableBlurBehindWindow(source.Handle, ref behind);
        DeleteObject(region);

        var accent = new Accent { State = isOn ? 3 : 0 };
        var memory = Marshal.AllocHGlobal(Marshal.SizeOf<Accent>());
        try
        {
            Marshal.StructureToPtr(accent, memory, false);
            var data = new CompositionData { Attribute = 19, Data = memory, Size = Marshal.SizeOf<Accent>() };
            _ = SetWindowCompositionAttribute(source.Handle, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlurBehind
    {
        public uint Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool IsOn;
        public nint Region;
        [MarshalAs(UnmanagedType.Bool)] public bool OnMaximized;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Accent
    {
        public int State;
        public int Flags;
        public uint Color;
        public int Animation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CompositionData
    {
        public int Attribute;
        public nint Data;
        public int Size;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmEnableBlurBehindWindow(nint window, ref BlurBehind blur);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(nint window, ref CompositionData data);

    [DllImport("gdi32.dll")]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint thing);
}
