using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Cactus.Core;

namespace Cactus.Desktop;

/// <summary>
/// Follows the mouse while its right button is down on a page. A page gets all of its mouse events from Windows and doesn't
/// pass them on, so this listens to the mouse itself, but only while the window is in use.
/// </summary>
/// <remarks>
/// It never does anything alone: the window asks for the gesture when the page wants to open its menu. A site that uses the
/// right button for itself, such as a map, opens none, and so no gesture gets in its way.
/// </remarks>
public sealed class MouseWatcher : IDisposable
{
    private const int InputMessage = 0x00FF;
    private const int RightDown = 0x0004;
    private const int RightUp = 0x0008;
    private const uint InBackground = 0x0100;
    private const uint Remove = 0x0001;

    // The menu opens soon after the button is up
    private const long MaxWait = 700;

    private readonly Window window;
    private readonly Func<nint, bool> isPage;
    private HwndSource? source;
    private Place? start;
    private Place? end;
    private long endedAt;

    /// <param name="isPage">If this window of Windows belongs to the page of the selected tab.</param>
    public MouseWatcher(Window window, Func<nint, bool> isPage)
    {
        (this.window, this.isPage) = (window, isPage);
        window.Activated += OnActivated;
        window.Deactivated += OnDeactivated;
    }

    /// <summary>What it would be if the user let go now. Comes with every change, and with none at the end.</summary>
    public event Action<MouseGesture>? Changed;

    public MouseGesture Current { get; private set; }

    public bool IsEnabled
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (window.IsActive) Listen(value);
        }
    }

    public void Dispose()
    {
        window.Activated -= OnActivated;
        window.Deactivated -= OnDeactivated;
        Listen(false);
        source?.RemoveHook(OnMessage);
    }

    /// <summary>The gesture that just ended, or none. Each one is only given once.</summary>
    public MouseGesture Take()
    {
        // The page can be faster than the message about the mouse
        if (start is not null && end is null && GetCursorPos(out var now)) End(now);
        var gesture = start is { } from && end is { } to && Environment.TickCount64 - endedAt < MaxWait ? Between(from, to) : MouseGesture.None;
        Forget();
        return gesture;
    }

    internal void Begin(Place place)
    {
        Forget();
        start = place;
    }

    internal void Move(Place place)
    {
        if (start is { } from && end is null) Show(Between(from, place));
    }

    internal void End(Place place)
    {
        if (start is null || end is not null) return;
        end = place;
        endedAt = Environment.TickCount64;
        Show(MouseGesture.None);
    }

    private void Forget()
    {
        start = end = null;
        Show(MouseGesture.None);
    }

    private void Show(MouseGesture gesture)
    {
        if (gesture == Current) return;
        Current = gesture;
        Changed?.Invoke(gesture);
    }

    private MouseGesture Between(Place from, Place to)
    {
        var scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        return MouseGestures.Recognize((to.X - from.X) / scale, (to.Y - from.Y) / scale);
    }

    private void OnActivated(object? sender, EventArgs e) => Listen(IsEnabled);

    private void OnDeactivated(object? sender, EventArgs e)
    {
        Listen(false);
        Forget();
    }

    private void Listen(bool on)
    {
        if (source is null)
        {
            if (!on || PresentationSource.FromVisual(window) is not HwndSource found) return;
            source = found;
            source.AddHook(OnMessage);
        }
        // Without the flag nothing comes, because the page and not this window has the keyboard
        var device = new Device { Page = 1, Usage = 2, Flags = on ? InBackground : Remove, Target = on ? source.Handle : 0 };
        RegisterRawInputDevices([device], 1, Marshal.SizeOf<Device>());
        if (!on) Forget();
    }

    private nint OnMessage(nint handle, int message, nint wide, nint data, ref bool handled)
    {
        if (message != InputMessage) return 0;
        var size = Marshal.SizeOf<MouseInput>();
        if (GetRawInputData(data, 0x10000003, out var input, ref size, Marshal.SizeOf<InputHeader>()) <= 0 || input.Header.Type != 0) return 0;
        if ((input.Buttons & (RightDown | RightUp)) == 0 && start is null) return 0;
        if (!GetCursorPos(out var place)) return 0;
        if ((input.Buttons & RightDown) != 0)
        {
            if (window.IsActive && isPage(WindowFromPoint(place))) Begin(place);
            else Forget();
        }
        else if ((input.Buttons & RightUp) != 0) End(place);
        else Move(place);
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal record struct Place(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct Device
    {
        public ushort Page;
        public ushort Usage;
        public uint Flags;
        public nint Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InputHeader
    {
        public int Type;
        public int Size;
        public nint Device;
        public nint Wide;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public InputHeader Header;
        public ushort Flags;
        private readonly ushort gap;
        public ushort Buttons;
        public ushort ButtonData;
        public uint RawButtons;
        public int LastX;
        public int LastY;
        public uint Extra;
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterRawInputDevices(Device[] devices, int count, int size);

    [DllImport("user32.dll")]
    private static extern int GetRawInputData(nint input, uint command, out MouseInput data, ref int size, int headerSize);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Place place);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Place place);
}
