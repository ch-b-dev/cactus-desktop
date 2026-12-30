using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cactus.Desktop.ViewModels;

namespace Cactus.Desktop.Views;

public partial class BookmarkEditor : UserControl
{
    public BookmarkEditor() => InitializeComponent();

    /// <summary>The user is done. The window closes the editor, which saves the changes.</summary>
    public event EventHandler? Done;

    public event EventHandler? Cancelled;

    public void FocusName()
    {
        NameBox.Focus();
        NameBox.SelectAll();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) Cancelled?.Invoke(this, EventArgs.Empty);
        // Enter on a button presses the button
        else if (e.Key == Key.Enter && e.OriginalSource is not Button) Done?.Invoke(this, EventArgs.Empty);
        else return;
        e.Handled = true;
    }

    private void OnDone(object sender, RoutedEventArgs e) => Done?.Invoke(this, EventArgs.Empty);

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        var editor = (BookmarkEditorViewModel)DataContext;
        Done?.Invoke(this, EventArgs.Empty);
        editor.Remove();
    }
}
