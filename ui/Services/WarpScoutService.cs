using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Tunor.Services;

public sealed record WarpScoutProgress(string Text, int? Percent = null);
public sealed record WarpScoutResult(string ConfigPath, string Endpoint, string Node,
    string Country, double? PingMs, double? TunnelPingMs, double? LossPercent);
public enum WarpScoutTarget { MainWarp, GeoWarp }

/// <summary>Runs the bundled warpscout CLI for the Windows WARP setup flow.</summary>
public static class WarpScoutService
{
    private static string AccountDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppIdentity.Name);

    private static string AccountPath(WarpScoutTarget target) => Path.Combine(AccountDir,
        target == WarpScoutTarget.GeoWarp ? "warpscout-geo-account.json" : "warpscout-account.json");
    private static string ExecutablePath => Path.Combine(Paths.BuildDir, "warpscout.exe");

    public static async Task<WarpScoutResult> FindBestAsync(
        WarpScoutTarget target, bool allowMoscowExit,
        IProgress<WarpScoutProgress>? progress, CancellationToken cancellationToken)
    {
        if (!File.Exists(ExecutablePath))
            throw new FileNotFoundException(
                "В этой сборке пока нет warpscout.exe. Пересоберите пакет Tunor с warpscout.", ExecutablePath);

        Directory.CreateDirectory(AccountDir);
        var accountPath = AccountPath(target);
        if (!File.Exists(accountPath))
        {
            progress?.Report(new WarpScoutProgress("Создаём аккаунт WARP…"));
            var registration = await RunAsync(new[] { "register", "--account", accountPath, "--plain" },
                null, cancellationToken);
            if (registration.ExitCode != 0 || !File.Exists(accountPath))
                throw new InvalidOperationException(UsefulError(registration,
                    "Не удалось зарегистрировать аккаунт WARP."));
        }

        var configPath = Path.Combine(AccountDir, $"warpscout-selected-{Guid.NewGuid():N}.conf");
        try
        {
            progress?.Report(new WarpScoutProgress("Проверяем WARP-узлы и задержку внутри туннеля…"));
            var scanArgs = new System.Collections.Generic.List<string>
            {
                "scan", "--proto", "awg", "--tun-ping", "--stream-json", "--no-report",
            };
            if (!allowMoscowExit)
            {
                scanArgs.Add("--exclude-node");
                scanArgs.Add("DME");
            }
            scanArgs.AddRange(new[] { "--account", accountPath, "--conf", configPath });
            var run = await RunAsync(scanArgs.ToArray(), progress, cancellationToken);

            // WarpScout recommends QUIC I1 when the default first packet gets blocked.
            // Retry once automatically so the in-app flow can recover instead of only
            // showing the CLI hint to the user.
            if (run.ExitCode != 0 && run.StandardError.Contains("-gen-i1 quic", StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(configPath);
                configPath = Path.Combine(AccountDir, $"warpscout-selected-{Guid.NewGuid():N}.conf");
                progress?.Report(new WarpScoutProgress(
                    "Узлы не ответили с обычным пакетом. Повторяем проверку с QUIC…"));
                // Keep each flag immediately before its value. Go's flag parser stops
                // at the first positional argument, so removing only --conf would leave
                // the old config path in the middle of the argument list.
                var quicArgs = scanArgs.Take(scanArgs.Count - 2).ToList();
                quicArgs.Add("--gen-i1");
                quicArgs.Add("quic");
                quicArgs.Add("--conf");
                quicArgs.Add(configPath);
                run = await RunAsync(quicArgs.ToArray(), progress, cancellationToken);
            }

            if (run.ExitCode != 0 || !File.Exists(configPath))
                throw new InvalidOperationException(UsefulError(run, allowMoscowExit
                    ? "Не удалось найти работающий WARP-узел."
                    : "Не удалось найти работающий WARP-узел вне Москвы. Разреши московский выход и попробуй снова."));

            var endpoint = "";
            string node = "—", country = "—";
            double? ping = null, tunPing = null, loss = null;
            using (var doc = JsonDocument.Parse(run.JsonResult ?? "{}"))
            {
                var root = doc.RootElement;
                if (root.TryGetProperty("best", out var best) && best.ValueKind == JsonValueKind.String)
                    endpoint = best.GetString() ?? "";

                if (root.TryGetProperty("working", out var working) && working.ValueKind == JsonValueKind.Array)
                {
                    foreach (var candidate in working.EnumerateArray())
                    {
                        if (!candidate.TryGetProperty("endpoint", out var candidateEndpoint) ||
                            candidateEndpoint.GetString() != endpoint) continue;
                        node = String(candidate, "node") ?? node;
                        country = String(candidate, "node_country") ?? node;
                        ping = Number(candidate, "ping_ms");
                        tunPing = Number(candidate, "tun_ping_ms");
                        loss = Number(candidate, "loss_pct");
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(endpoint))
                throw new InvalidOperationException("Сканирование завершилось без рабочего WARP-узла.");
            return new WarpScoutResult(configPath, endpoint, node, country, ping, tunPing, loss);
        }
        catch
        {
            TryDelete(configPath);
            throw;
        }
    }

    private static async Task<CommandResult> RunAsync(string[] args,
        IProgress<WarpScoutProgress>? progress, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(ExecutablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AccountDir,
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new InvalidOperationException("Не удалось запустить warpscout.");

        var stdout = new System.Text.StringBuilder();
        var stderr = new System.Text.StringBuilder();
        var outTask = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            {
                if (args.Contains("--stream-json", StringComparer.Ordinal))
                {
                    try
                    {
                        using var item = JsonDocument.Parse(line);
                        var root = item.RootElement;
                        var kind = String(root, "event");
                        if (kind == "progress")
                        {
                            var phase = String(root, "phase") == "ports"
                                ? "Поиск доступных портов" : "Проверка узлов внутри туннеля";
                            int? percent = null;
                            if (root.TryGetProperty("done", out var done) &&
                                root.TryGetProperty("total", out var total) && total.GetInt32() > 0)
                                percent = Math.Clamp(done.GetInt32() * 100 / total.GetInt32(), 0, 100);
                            progress?.Report(new WarpScoutProgress(phase, percent));
                        }
                        else if (kind == "done" && root.TryGetProperty("result", out var result))
                            stdout.Append(result.GetRawText());
                        else if (kind == "error") stderr.AppendLine(String(root, "error"));
                    }
                    catch (JsonException) { }
                }
            }
        });
        var errTask = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync(cancellationToken) is { } line)
                if (!string.IsNullOrWhiteSpace(line)) stderr.AppendLine(line);
        });

        try
        {
            await process.WaitForExitAsync(cancellationToken);
            await Task.WhenAll(outTask, errTask);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw;
        }
        return new CommandResult(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    private static string UsefulError(CommandResult result, string fallback)
    {
        var detail = result.StandardError.Trim();
        return string.IsNullOrWhiteSpace(detail) ? fallback : fallback + "\n\n" + detail;
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetDouble(out var number) ? number : null;

    public static void DeleteTemporaryConfig(string path) => TryDelete(path);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private sealed record CommandResult(int ExitCode, string JsonResult, string StandardError);
}
