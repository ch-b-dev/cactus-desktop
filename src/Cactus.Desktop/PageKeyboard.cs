using System.Windows;

namespace Cactus.Desktop;

/// <summary>A web page is a window of its own, and keeps the keyboard when a box in a popup is only selected.</summary>
public static class PageKeyboard
{
    /// <summary>Brings the keyboard from the page to the interface. Call it before a box in a popup gets the focus.</summary>
    /// <remarks>Only the focus of an element in the main window does that. A popup never has the keyboard itself.</remarks>
    public static void Take(DependencyObject part)
    {
        if (Window.GetWindow(part) is not { } window) return;
        window.Focusable = true;
        window.Focus();
    }
}
