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
public sealed class GlassWindow
{
    private const int StyleIndex = -16;
    private const int StyleChanging = 0x007C;
    private const int WithSystemMenu = 0x00080000;

    // How much of its own color the window keeps
    private const byte Tint = 0xB8;

    private readonly Window window;
    private readonly System.Windows.Controls.Panel page;
    private bool isOn;
    private bool isHooked;

    /// <param name="page">The place of the pages, which always has a solid background.</param>
    public GlassWindow(Window window, System.Windows.Controls.Panel page) => (this.window, this.page) = (window, page);

    public void Apply(bool on)
    {
        // Without it, the window never was anything else than solid
        if (!on && !isOn) return;
        if (PresentationSource.FromVisual(window) is not HwndSource { CompositionTarget: { } target } source) return;
        isOn = on;
        HideSystemButtons(source);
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

    /// <summary>
    /// Windows draws its own title and buttons behind those of Cactus, and only the solid background hides them. It draws
    /// no buttons for a window without a system menu. Minimizing, snapping and Alt+F4 don't need the menu.
    /// </summary>
    private void HideSystemButtons(HwndSource source)
    {
        if (!isHooked) source.AddHook(OnMessage);
        isHooked = true;
        var options = new ThemeOptions { Flags = isOn ? 7u : 0, Mask = 7 };
        _ = SetWindowThemeAttribute(source.Handle, 1, ref options, Marshal.SizeOf<ThemeOptions>());
        var style = GetWindowLong(source.Handle, StyleIndex);
        _ = SetWindowLong(source.Handle, StyleIndex, isOn ? style & ~WithSystemMenu : style | WithSystemMenu);
        // Not moved, sized, activated or put to the front, but the frame is new
        SetWindowPos(source.Handle, 0, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020);
    }

    /// <summary>WPF sets the style again, for example after full screen.</summary>
    private nint OnMessage(nint handle, int message, nint wide, nint data, ref bool handled)
    {
        if (message == StyleChanging && isOn && (int)wide == StyleIndex)
        {
            var style = Marshal.PtrToStructure<StyleChange>(data);
            style.New &= ~WithSystemMenu;
            Marshal.StructureToPtr(style, data, false);
        }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StyleChange
    {
        public int Old;
        public int New;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ThemeOptions
    {
        public uint Flags;
        public uint Mask;
    }

    [DllImport("uxtheme.dll")]
    private static extern int SetWindowThemeAttribute(nint window, int attribute, ref ThemeOptions options, int size);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(nint window, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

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
