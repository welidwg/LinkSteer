using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using LinkSteer.Core.Adapters;
using LinkSteer.Core.Rules;
using LinkSteer.Engine;
using LinkSteer.Service.Adapters;

namespace LinkSteer.Service;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Contains("--list-adapters", StringComparer.OrdinalIgnoreCase))
        {
            PrintSnapshot(NetworkAdapterReader.GetSnapshot());
            return 0;
        }

        if (args.Contains("--watch-adapters", StringComparer.OrdinalIgnoreCase))
        {
            return WatchAdapters();
        }

        if (args.Length >= 3 && string.Equals(args[0], "--smoke-route", StringComparison.OrdinalIgnoreCase))
        {
            return RunSmokeRoute(args[1], args[2]);
        }

        HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddWindowsService(o => o.ServiceName = "LinkSteerService");
        builder.Services.AddHostedService<LinkSteerWorker>();

        using IHost host = builder.Build();
        await host.RunAsync().ConfigureAwait(false);
        return 0;
    }

    private static int RunSmokeRoute(string exeNameOrPath, string adapterName)
    {
        using var monitor = new AdapterMonitor();
        NetworkAdapterInfo? target = monitor.Current.FirstOrDefault(a =>
            string.Equals(a.Name, adapterName, StringComparison.OrdinalIgnoreCase) && a.IsRoutable);
        if (target is null)
        {
            Console.WriteLine($"Routable adapter '{adapterName}' not found.");
            return 2;
        }

        var rule = new AppRule(Guid.NewGuid(), exeNameOrPath, target.ToRef(), IncludeChildProcesses: true);
        using var engine = new RoutingEngine();
        monitor.AdaptersChanged += (_, e) => engine.ApplyPolicy([rule], e.Current, true);
        engine.ApplyPolicy([rule], monitor.Current, true);

        Console.WriteLine($"Routing {exeNameOrPath} -> {target.Name} ({target.IPv4Addresses[0]}). Ctrl+C to panic-reset and exit.");
        using var done = new ManualResetEventSlim(false);
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.Set(); };

        while (!done.Wait(TimeSpan.FromSeconds(5)))
        {
            var s = engine.GetStats();
            Console.WriteLine($"[stats] out={s.RoutedOutPackets} in={s.RoutedInPackets} block={s.BlockedPackets} dropV6={s.DroppedV6Packets} pass={s.PassedPackets} nat={s.ActiveNatEntries}");
        }

        engine.PanicReset();
        Console.WriteLine("Panic reset complete; network restored.");
        return 0;
    }

    private static int WatchAdapters()
    {
        using var done = new ManualResetEventSlim(false);
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.Set(); };

        using var monitor = new AdapterMonitor();
        Console.WriteLine("Initial adapters:");
        PrintSnapshot(monitor.Current);
        Console.WriteLine("\nWatching for adapter changes (Ctrl+C to stop)...");

        monitor.AdaptersChanged += (_, e) =>
        {
            string ts = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            foreach (var a in e.Diff.Added)
            {
                Console.WriteLine($"[{ts}] + ADDED   {FormatLine(a)}");
            }
            foreach (var a in e.Diff.Updated)
            {
                Console.WriteLine($"[{ts}] ~ UPDATED {FormatLine(a)}");
            }
            foreach (var a in e.Diff.Removed)
            {
                Console.WriteLine($"[{ts}] - REMOVED {a.Name} ({a.InterfaceGuid})");
            }
        };

        done.Wait();
        return 0;
    }

    private static void PrintSnapshot(IReadOnlyList<NetworkAdapterInfo> adapters)
    {
        foreach (var a in adapters)
        {
            Console.WriteLine(FormatLine(a));
        }
    }

    private static string FormatLine(NetworkAdapterInfo a)
    {
        string ip = a.IPv4Addresses.Count > 0 ? string.Join(",", a.IPv4Addresses) : "-";
        string gw = a.IPv4Gateways.Count > 0 ? string.Join(",", a.IPv4Gateways) : "-";
        string speed = a.LinkSpeedBps > 0 ? $"{a.LinkSpeedBps / 1_000_000.0:F0} Mbps" : "-";
        return $"{a.Name,-28} | {a.Kind,-9} | {a.Status,-5} | if={a.InterfaceIndex,-3} | IP={ip,-15} | GW={gw,-15} | {speed,-10} | MAC={a.MacAddress,-17} | GUID={a.InterfaceGuid}";
    }
}
