using System.Windows;
using System.Windows.Input;

namespace Cactus.Desktop.Views;

/// <summary>What the lists of bookmarks and history have in common.</summary>
public static class Rows
{
    public static T Of<T>(object sender) => (T)((FrameworkElement)sender).DataContext;

    /// <summary>As with links: Ctrl opens a new tab.</summary>
    public static bool WantsNewTab => Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
}
