using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Cactus.Desktop.ViewModels;

namespace Cactus.Desktop.Views;

public partial class SuggestionsPopup : Popup
{
    public SuggestionsPopup() => InitializeComponent();

    /// <summary>The keys that work in the list while the user types in <paramref name="box"/>.</summary>
    public static void HandleKey(TextBox box, SuggestionsViewModel list, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = e.Key switch
        {
            Key.Down => list.Move(1),
            Key.Up => list.Move(-1),
            Key.Escape => list.Cancel(),
            _ => false
        };
        if (e.Handled) box.CaretIndex = box.Text.Length;
    }
}
