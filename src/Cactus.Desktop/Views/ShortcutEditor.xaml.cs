using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cactus.Desktop.ViewModels;

namespace Cactus.Desktop.Views;

public partial class ShortcutEditor : UserControl
{
    public ShortcutEditor() => InitializeComponent();

    /// <summary>The user is done, with or without changes.</summary>
    public event EventHandler? Done;

    public void FocusAddress()
    {
        AddressBox.Focus();
        AddressBox.SelectAll();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) Done?.Invoke(this, EventArgs.Empty);
        // Enter on a button presses the button
        else if (e.Key == Key.Enter && e.OriginalSource is not Button) Save();
        else return;
        e.Handled = true;
    }

    private void Save()
    {
        if (((ShortcutEditorViewModel)DataContext).Save()) Done?.Invoke(this, EventArgs.Empty);
    }

    private void OnSave(object sender, RoutedEventArgs e) => Save();

    private void OnCancel(object sender, RoutedEventArgs e) => Done?.Invoke(this, EventArgs.Empty);

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        var editor = (ShortcutEditorViewModel)DataContext;
        Done?.Invoke(this, EventArgs.Empty);
        editor.Remove();
    }
}
