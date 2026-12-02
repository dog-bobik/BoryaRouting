using System.Collections.Concurrent;
using System.IO;
using System.Threading.Channels;
using TrafikRuler.Config;

namespace TrafikRuler.Core;

// Diagnostic data contains connection metadata, not packet contents. Disabled by default.
internal static class RoutingDiagnostics
{
    private const int MaxLines = 30000;
    private static readonly object Gate = new();
    private static Channel<string>? _queue;
    private static Task? _writer;
    private static readonly ConcurrentDictionary<string, byte> Seen = new();
    private static long _dropped;
    public static string FilePath => Path.Combine(SettingsStore.Directory, "routing-diagnostics.txt");
    public static bool Enabled => Volatile.Read(ref _queue) != null;

    public static void Start(string? outputPath = null)
    {
        lock (Gate)
        {
            if (_queue != null) return;
            var path = outputPath ?? FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var stream = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
            var queue = Channel.CreateBounded<string>(new BoundedChannelOptions(4096) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
            Seen.Clear();
            Interlocked.Exchange(ref _dropped, 0);
            _writer = Task.Run(async () =>
            {
                try
                {
                    using (stream)
                    {
                        int count = 0;
                        await stream.WriteLineAsync("Borya Routing diagnostic session; metadata only; addresses and process names are included.");
                        await foreach (var line in queue.Reader.ReadAllAsync())
                            if (++count <= MaxLines) await stream.WriteLineAsync(line);
                        await stream.WriteLineAsync($"END received={count} saved={Math.Min(count, MaxLines)} queue_dropped={Interlocked.Read(ref _dropped)}");
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
                { Logger.Write($"Diagnostics write failed: {ex.Message}"); }
            });
            Volatile.Write(ref _queue, queue);
        }
        Write("START");
    }

    public static void Stop()
    {
        lock (Gate)
        {
            var queue = Interlocked.Exchange(ref _queue, null);
            if (queue == null) return;
            queue.Writer.TryComplete();
            _writer?.Wait(TimeSpan.FromSeconds(5));
            _writer = null;
        }
    }

    public static void Write(string message)
    {
        var queue = Volatile.Read(ref _queue);
        if (queue != null && !queue.Writer.TryWrite($"{DateTimeOffset.Now:O} {message}"))
            Interlocked.Increment(ref _dropped);
    }

    public static void Once(string key, string message)
    {
        if (!Enabled || Seen.Count >= 20000 || !Seen.TryAdd(key, 0)) return;
        Write(message);
    }
}
