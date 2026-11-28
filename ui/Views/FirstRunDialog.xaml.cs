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
    private bool _listsLoaded;

    public FirstRunDialog()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            // WPF can raise Loaded again when the dialog is detached and reattached.
            // Set this before awaiting so overlapping Loaded events cannot append a
            // second copy of the catalog while the first request is still in flight.
            if (_listsLoaded) return;
            _listsLoaded = true;
            ListsPanel.Children.Clear();
            _entries.Clear();

            var (entries, _) = await Catalog.LoadAsync(askRepository: false);
            var current = RulesService.Load();
            var defaults = new HashSet<string>(new[] { "block", "news", "hdrezka", "anime", "youtube", "discord" }, StringComparer.OrdinalIgnoreCase);
            foreach (var group in entries.Where(e => e.Id != "porn").GroupBy(e => e.Category))
            {
                ListsPanel.Children.Add(new TextBlock
                {
                    Text = group.Key, FontWeight = FontWeights.SemiBold, FontSize = 14,
                    Margin = new Thickness(0, ListsPanel.Children.Count == 0 ? 0 : 14, 0, 4),
                });
                foreach (var entry in group)
                {
                    var added = Catalog.IsAdded(entry, current);
                    var content = new StackPanel();
                    content.Children.Add(new TextBlock
                    {
                        Text = entry.Title + (added ? "  — уже в правилах" : ""),
                        TextWrapping = TextWrapping.Wrap,
                    });
                    if (entry.About.Length > 0)
                        content.Children.Add(new TextBlock
                        {
                            Text = entry.About + (entry.Route switch
                            {
                                "geo" => " · по умолчанию через geo",
                                "vpn" => " · по умолчанию через VPN",
                                _ => "",
                            }),
                            Style = (Style)FindResource("Dim"), TextWrapping = TextWrapping.Wrap,
                            FontSize = 12, Margin = new Thickness(0, 1, 0, 0),
                        });
                    var box = new CheckBox
                    {
                        Content = content,
                        IsChecked = added || defaults.Contains(entry.Id),
                        IsEnabled = true,
                        Margin = new Thickness(0, 5, 0, 5), ToolTip = entry.About,
                    };
                    _entries[box] = entry;
                    ListsPanel.Children.Add(box);
                }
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
            var selected = _entries.Where(x => x.Key.IsChecked == true).Select(x => x.Value).ToList();
            var allEntries = _entries.Values.ToList();
            var groups = RulesService.Load();
            var removed = groups.RemoveAll(g => allEntries.Any(entry =>
                xUrlMatches(g.SourceUrl, entry.Url) || xUrlMatches(g.Url, entry.Url))
                && !selected.Any(entry => xUrlMatches(g.SourceUrl, entry.Url) || xUrlMatches(g.Url, entry.Url)));
            if (removed > 0) RulesService.Save(groups);

            var picks = selected.Where(entry => !Catalog.IsAdded(entry, groups)).ToList();
            if (picks.Count > 0)
            {
                StatusText.Text = $"Скачиваю списки ({picks.Count})…";
                await Catalog.AddAsync(picks, entry => entry.Id.Equals("youtube", StringComparison.OrdinalIgnoreCase)
                    ? "geo" : entry.Route);
            }
            else if (removed > 0)
                ConfigGenerator.Generate();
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

    private static bool xUrlMatches(string left, string right)
        => left.Length > 0 && string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
}
