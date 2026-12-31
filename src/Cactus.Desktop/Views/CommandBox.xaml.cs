using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Cactus.Desktop.ViewModels;

namespace Cactus.Desktop.Views;

/// <summary>A search box for everything in Cactus, in the upper middle of the window.</summary>
public partial class CommandBox : Popup
{
    // From the top of the window
    private const double Top = 90;

    public CommandBox()
    {
        InitializeComponent();
        CustomPopupPlacementCallback = (popup, target, _) =>
            [new CustomPopupPlacement(new Point((target.Width - popup.Width) / 2, Math.Min(Top * popup.Width / 624, target.Height / 4)), PopupPrimaryAxis.None)];
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is CommandBoxViewModel model) model.PropertyChanged += OnModelChanged;
        };
    }

    /// <summary>The user closed the box without choosing, so the page gets the keyboard back.</summary>
    public event Action? Left;

    private CommandBoxViewModel Model => (CommandBoxViewModel)DataContext;

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CommandBoxViewModel.IsOpen)) return;
        IsOpen = Model.IsOpen;
        if (!Model.IsOpen) return;
        PageKeyboard.Take(PlacementTarget);
        Box.Focus();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.Down:
                Move(1);
                break;
            case Key.Up:
                Move(-1);
                break;
            case Key.Enter:

                Model.RunCommand.Execute(null);
                break;
            case Key.Escape:
                Model.Close();
                Left?.Invoke();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Move(int step)
    {
        Model.Move(step);
        if (Model.Selected is not { } selected) return;
        Dispatcher.BeginInvoke(() => (List.ItemContainerGenerator.ContainerFromItem(selected) as FrameworkElement)?.BringIntoView(), DispatcherPriority.Background);
    }

    /// <summary>A click into the page or another window. The menu of the box itself doesn't count.</summary>
    private void OnLeft(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Box.ContextMenu?.IsOpen != true) Model.Close();
    }
}
