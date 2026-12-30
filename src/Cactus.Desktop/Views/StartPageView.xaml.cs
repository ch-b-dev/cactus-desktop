using System.Windows.Controls;

namespace Cactus.Desktop.Views;

public partial class StartPageView : UserControl
{
    public StartPageView() => InitializeComponent();

    public void FocusBox() => Box.Focus();
}
