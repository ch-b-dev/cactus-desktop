using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cactus.Core;

namespace Cactus.Desktop;

/// <summary>Sites with a shortcut on the desktop, and a window that looks like a program of its own.</summary>
public static class DesktopApps
{
    private const int MaxName = 60;
    private static readonly int[] IconSizes = [16, 24, 32, 48, 64, 128, 256];

    /// <summary>Tests use another folder.</summary>
    internal static string Desktop { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    /// <summary>Windows puts windows and shortcuts with the same name together on the taskbar.</summary>
    public static string IdOf(string url, AppFolders? folders) => "Cactus.App." + KeyOf(url + "\n" + (folders ?? AppFolders.Default).Root.ToUpperInvariant());

    /// <summary>Puts a shortcut on the desktop. Returns its path, or null when that didn't work.</summary>
    /// <param name="folders">Null uses the logo of Cactus, and the normal data.</param>
    /// <param name="logo">Null for the logo of Cactus.</param>
    public static string? Create(string url, string name, BitmapSource? logo, AppFolders? folders)
    {
        if (StartOptions.ToLink(url) is not { } link || Environment.ProcessPath is not { } program) return null;
        try
        {
            var icon = program;
            if (logo is not null && folders is not null)
            {
                Directory.CreateDirectory(folders.Apps);
                icon = Path.Combine(folders.Apps, KeyOf(link) + ".ico");
                File.WriteAllBytes(icon, MakeIcon(logo));
            }
            var arguments = $"{StartOptions.AppOption} \"{link}\"";
            // Only when it isn't the normal one, so the shortcut also works for a moved user folder
            if (folders is not null && folders != AppFolders.Default) arguments = $"\"--data-folder={folders.Root.TrimEnd('\\')}\" {arguments}";

            var safe = PictureFiles.NameOf(name);
            if (safe.Length > MaxName) safe = safe[..MaxName].TrimEnd();
            var path = Path.Combine(Desktop, safe + ".lnk");
            for (var i = 2; File.Exists(path); i++) path = Path.Combine(Desktop, $"{safe} ({i}).lnk");
            WriteShortcut(path, program, arguments, icon, IdOf(link, folders));
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Gives a window its own place on the taskbar.</summary>
    public static void Mark(nint window, string id)
    {
        var kind = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, ref kind, out var store) != 0) return;
        SetId(store, id);
        Marshal.ReleaseComObject(store);
    }

    /// <summary>An icon file with all sizes that the logo is good enough for.</summary>
    internal static byte[] MakeIcon(BitmapSource logo)
    {
        var largest = Math.Max(48, Math.Max(logo.PixelWidth, logo.PixelHeight));
        var pictures = IconSizes.Where(size => size <= largest).Select(size => (Size: size, File: Resize(logo, size))).ToList();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)pictures.Count);
        var place = 6 + 16 * pictures.Count;
        foreach (var (size, file) in pictures)
        {
            // 256 is written as 0
            writer.Write((byte)size);
            writer.Write((byte)size);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(file.Length);
            writer.Write(place);
            place += file.Length;
        }
        foreach (var (_, file) in pictures) writer.Write(file);
        return stream.ToArray();
    }

    private static byte[] Resize(BitmapSource logo, int size)
    {
        var scale = Math.Min((double)size / logo.PixelWidth, (double)size / logo.PixelHeight);
        var (width, height) = (logo.PixelWidth * scale, logo.PixelHeight * scale);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var context = visual.RenderOpen()) context.DrawImage(logo, new Rect((size - width) / 2, (size - height) / 2, width, height));
        var picture = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static string KeyOf(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 12);

    private static void WriteShortcut(string path, string program, string arguments, string icon, string id)
    {
        var link = (IShellLink)new ShellLink();
        try
        {
            Check(link.SetPath(program));
            Check(link.SetArguments(arguments));
            Check(link.SetIconLocation(icon, 0));
            Check(link.SetWorkingDirectory(Path.GetDirectoryName(program)!));
            SetId((IPropertyStore)link, id);
            ((IPersistFile)link).Save(path, true);
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }

        static void Check(int result) => Marshal.ThrowExceptionForHR(result);
    }

    private static void SetId(IPropertyStore store, string id)
    {
        var key = new PropertyKey { Kind = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
        var value = new PropertyValue { Type = 31, Text = Marshal.StringToCoTaskMemUni(id) };
        try
        {
            if (store.SetValue(ref key, ref value) == 0) store.Commit();
        }
        finally
        {
            Marshal.FreeCoTaskMem(value.Text);
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(nint window, ref Guid kind, out IPropertyStore store);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid Kind;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyValue
    {
        public ushort Type;
        private readonly ushort gap1;
        private readonly ushort gap2;
        private readonly ushort gap3;
        public nint Text;
        private readonly nint rest;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropertyValue value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropertyValue value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    // In the order that Windows has them. Those that aren't used have no parameters.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        void GetPath();
        void GetIDList();
        void SetIDList();
        void GetDescription();
        void SetDescription();
        void GetWorkingDirectory();
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments();
        [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey();
        void SetHotkey();
        void GetShowCmd();
        void SetShowCmd();
        void GetIconLocation();
        [PreserveSig] int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath();
        void Resolve();
        [PreserveSig] int SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }
}
