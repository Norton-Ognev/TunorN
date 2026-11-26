using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Tunor.Services;

namespace Tunor.Views;

public partial class WarpScoutDialog : DialogPanel
{
    private CancellationTokenSource? _scanCancellation;
    private WarpScoutResult? _result;
    private bool _busy;

    public WarpScoutDialog() => InitializeComponent();

    public override void Dismiss()
    {
        _scanCancellation?.Cancel();
        if (_result != null) WarpScoutService.DeleteTemporaryConfig(_result.ConfigPath);
        Close();
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        _scanCancellation = new CancellationTokenSource();
        ScanButton.IsEnabled = false;
        ApplyButton.IsEnabled = false;
        ResultCard.Visibility = Visibility.Collapsed;
        PrivacyText.Visibility = Visibility.Visible;
        ScanProgress.IsIndeterminate = true;
        StatusText.Text = "Подготавливаем сканирование…";

        var progress = new Progress<WarpScoutProgress>(p =>
        {
            StatusText.Text = p.Text;
            if (p.Percent is int percent)
            {
                ScanProgress.IsIndeterminate = false;
                ScanProgress.Value = percent;
            }
            else ScanProgress.IsIndeterminate = true;
        });

        try
        {
            _result = await WarpScoutService.FindBestAsync(progress, _scanCancellation.Token);
            EndpointText.Text = $"{_result.Endpoint}  ·  узел {_result.Node}";
            MetricsText.Text =
                $"Задержка до адреса: {Format(_result.PingMs)} · внутри туннеля: {Format(_result.TunnelPingMs)} · потери: {FormatPercent(_result.LossPercent)}";
            ResultCard.Visibility = Visibility.Visible;
            StatusText.Text = "Сканирование завершено. Проверьте результат и примените конфиг.";
            ScanProgress.IsIndeterminate = false;
            ScanProgress.Value = 100;
            ApplyButton.IsEnabled = true;
            ScanButton.Content = "Сканировать снова";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Сканирование отменено.";
            ScanProgress.IsIndeterminate = false;
            ScanProgress.Value = 0;
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            ScanProgress.IsIndeterminate = false;
            ScanProgress.Value = 0;
        }
        finally
        {
            _scanCancellation.Dispose();
            _scanCancellation = null;
            _busy = false;
            ScanButton.IsEnabled = true;
        }
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_result == null) return;
        if (Window.GetWindow(this) is not MainWindow main)
        {
            StatusText.Text = "Не удалось открыть мастер импорта Tunor.";
            return;
        }

        ApplyButton.IsEnabled = false;
        try
        {
            await main.ImportConfigsAsync(new[] { _result.ConfigPath });
            WarpScoutService.DeleteTemporaryConfig(_result.ConfigPath);
            _result = null;
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось применить конфиг: " + ex.Message;
            ApplyButton.IsEnabled = true;
        }
    }

    private static string Format(double? value) => value is double ms
        ? ms.ToString("0.#", CultureInfo.CurrentCulture) + " мс" : "—";

    private static string FormatPercent(double? value) => value is double loss
        ? loss.ToString("0.#", CultureInfo.CurrentCulture) + "%" : "—";

    private void Close_Click(object sender, RoutedEventArgs e) => Dismiss();
}
