using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Cactus.Core.Library;
using Cactus.Desktop.ViewModels;
using Microsoft.Win32;

namespace Cactus.Desktop.Views;

public partial class BookmarksView : UserControl
{
    private const string FileTypes = "Bookmarks (*.html)|*.html;*.htm";

    public BookmarksView() => InitializeComponent();

    /// <summary>The window shows the editor next to this element.</summary>
    public event Action<UIElement, BookmarkEditorViewModel>? EditorNeeded;

    private BookmarksViewModel Model => (BookmarksViewModel)DataContext;

    public void FocusBox() => SearchBox.Focus();

    private void OnOpen(object sender, RoutedEventArgs e) => Model.Open(Rows.Of<BookmarkRow>(sender), Rows.WantsNewTab);

    private void OnRowMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || Rows.Of<BookmarkRow>(sender) is not { IsFolder: false } row) return;
        Model.Open(row, inNewTab: true);
        e.Handled = true;
    }

    private void OnEdit(object sender, RoutedEventArgs e) => EditorNeeded?.Invoke((UIElement)sender, Model.Edit(Rows.Of<BookmarkRow>(sender)));

    private void OnRemove(object sender, RoutedEventArgs e) => Model.Remove(Rows.Of<BookmarkRow>(sender));

    private void OnNewFolder(object sender, RoutedEventArgs e) => EditorNeeded?.Invoke((UIElement)sender, Model.AddFolder());

    private void OnMore(object sender, RoutedEventArgs e)
    {
        MoreButton.ContextMenu!.PlacementTarget = MoreButton;
        MoreButton.ContextMenu.Placement = PlacementMode.Bottom;
        MoreButton.ContextMenu.IsOpen = true;
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import bookmarks", Filter = FileTypes };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > BookmarkFile.MaxBytes) Model.Notify("This file is too large for a bookmarks file.");
            else Model.Import(await File.ReadAllTextAsync(dialog.FileName));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Model.Notify("Cactus couldn't read this file.");
        }
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export bookmarks", Filter = FileTypes, FileName = "Cactus bookmarks.html" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            await File.WriteAllTextAsync(dialog.FileName, Model.Export());
            Model.Notify("Bookmarks exported.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Model.Notify("Cactus couldn't save this file.");
        }
    }
}
