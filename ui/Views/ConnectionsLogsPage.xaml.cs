using System.Windows;
using System.Windows.Controls;

namespace Tunor.Views;

public partial class ConnectionsLogsPage : UserControl
{
    private readonly ConnectionsPage _connections = new();
    private readonly LogsPage _logs = new();

    public ConnectionsLogsPage()
    {
        InitializeComponent();
        InnerPage.Content = _connections;
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (InnerPage == null || sender is not RadioButton rb) return;
        InnerPage.Content = (string?)rb.Tag == "logs" ? _logs : _connections;
    }
}
