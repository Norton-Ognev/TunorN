using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Tunor.Services;

namespace Tunor.Views;

public partial class FirstRunDialog : DialogPanel
{
    private readonly Dictionary<CheckBox, CatalogEntry> _entries = new();
    private bool _busy;

    public FirstRunDialog()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            var (entries, _) = await Catalog.LoadAsync(askRepository: false);
            var current = RulesService.Load();
            var defaults = new HashSet<string>(new[] { "block", "news", "hdrezka", "anime", "youtube", "discord" }, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries.Where(e => e.Id != "porn"))
            {
                var added = Catalog.IsAdded(entry, current);
                var box = new CheckBox
                {
                    Content = entry.Title + (entry.About.Length > 0 ? "  ·  " + entry.About : ""),
                    IsChecked = added || defaults.Contains(entry.Id), IsEnabled = !added,
                    Margin = new Thickness(0, 5, 0, 5), ToolTip = entry.About,
                };
                _entries[box] = entry;
                ListsPanel.Children.Add(box);
            }
            RefreshVpnStatus();
        };
    }

    private void RefreshVpnStatus()
    {
        var vpn = TunnelService.Load().FirstOrDefault(t => t.Id == "vpn");
        VpnStatus.Text = vpn == null ? "Можно настроить сейчас или позже" : "Подключение добавлено";
    }

    private void Vpn_Click(object sender, RoutedEventArgs e)
    {
        new AddVpnDialog(TunnelService.Load().FirstOrDefault(t => t.Id == "vpn")) { Owner = Window.GetWindow(this) }.ShowDialog();
        RefreshVpnStatus();
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => Close();

    private async void Finish_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        FinishButton.IsEnabled = false;
        try
        {
            var picks = _entries.Where(x => x.Key.IsChecked == true && x.Key.IsEnabled).Select(x => x.Value).ToList();
            if (picks.Count > 0)
            {
                StatusText.Text = $"Скачиваю списки ({picks.Count})…";
                await Catalog.AddAsync(picks, entry => entry.Id.Equals("youtube", StringComparison.OrdinalIgnoreCase)
                    ? "geo" : entry.Route);
            }
            if (AutostartBox.IsChecked == true)
            {
                StatusText.Text = "Настраиваю запуск вместе с Windows…";
                var (ok, output) = await TaskService.InstallAsync();
                if (!ok)
                {
                    StatusText.Text = "Списки сохранены. Автозапуск не включился: " + output + " Можно попробовать позже в настройках.";
                    AutostartBox.IsChecked = false;
                    _busy = false;
                    FinishButton.IsEnabled = true;
                    return;
                }
            }
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось сохранить настройки: " + ex.Message;
            _busy = false;
            FinishButton.IsEnabled = true;
        }
    }
}
