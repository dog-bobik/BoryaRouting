using System.Collections.Concurrent;
using System.Diagnostics;
using TrafikRuler.Native;
using TrafikRuler.Localization;

namespace TrafikRuler.Core;

internal interface IProcessResolver
{
    /// <summary>PID владельца локального порта, или null, если определить не удалось.</summary>
    uint? ResolvePid(byte protocol, ushort localPort, UInt128 localAddress, UInt128 remoteAddress, ushort remotePort);

    /// <summary>Полный путь к exe процесса (кэшируется с проверкой времени старта процесса).</summary>
    string? GetImagePath(uint pid);
}

/// <summary>
/// Определяет, какому процессу принадлежит локальный порт. Основной источник данных — события
/// WinDivert на уровне сокетов (BIND/CONNECT/ACCEPT/CLOSE), они приходят до первого пакета соединения.
/// Если событие ещё не обработано, берём данные из таблиц IP Helper.
/// </summary>
internal sealed class ProcessResolver : IProcessResolver, IDisposable
{
    private readonly ConcurrentDictionary<int, uint> _portOwners = new();
    private readonly ConcurrentDictionary<uint, (long Created, string? Path)> _images = new();
    private readonly object _snapshotLock = new();
    private long _lastSnapshotTick;
    private long _lastTcpFlowSnapshotTick;
    private long _lastUdpOwnerSnapshotTick;
    private UdpEndpointInfo[] _udpOwners = [];
    private readonly Dictionary<TcpOwnerKey, uint> _tcpFlowOwners = new();
    private WinDivertHandle? _socketHandle;
    private Thread? _thread;

    public event Action<string>? Log;

    private static int Key(byte proto, ushort port) => (proto << 16) | port;

    public void Start()
    {
        if (_socketHandle != null)
            return;
        _socketHandle = WinDivertHandle.Open("true", WinDivertLayer.Socket, 0,
            WinDivertFlags.Sniff | WinDivertFlags.RecvOnly);
        _thread = new Thread(SocketLoop) { IsBackground = true, Name = "TrafikRuler socket events" };
        _thread.Start();
        // Заполняем кэш сокетами, которые были открыты до запуска утилиты.
        RefreshFromTables(Packet.ProtoTcp);
        RefreshFromTables(Packet.ProtoUdp);
    }

    public void Stop()
    {
        var h = Interlocked.Exchange(ref _socketHandle, null);
        h?.Dispose();
        _thread?.Join(2000);
        _thread = null;
    }

    public void Dispose() => Stop();

    private void SocketLoop()
    {
        var handle = _socketHandle;
        if (handle == null)
            return;
        var buf = new byte[1];
        while (true)
        {
            int n;
            WinDivertAddress addr;
            try
            {
                n = handle.Recv(buf, out addr);
            }
            catch (Exception ex)
            {
                Log?.Invoke(Loc.T("LogSocketEventsError", ex.Message));
                return;
            }
            if (n < 0)
                return;
            if (addr.Loopback)
                continue;
            byte proto = addr.Protocol;
            if (proto != Packet.ProtoTcp && proto != Packet.ProtoUdp)
                continue;

            int key = Key(proto, addr.LocalPort);
            switch (addr.Event)
            {
                case WinDivertEvent.SocketBind:
                case WinDivertEvent.SocketConnect:
                case WinDivertEvent.SocketListen:
                case WinDivertEvent.SocketAccept:
                    if (addr.LocalPort != 0)
                        _portOwners[key] = addr.ProcessId;
                    break;
                case WinDivertEvent.SocketClose:
                    // Удаляем запись, только если порт всё ещё числится за этим процессом.
                    _portOwners.TryRemove(new KeyValuePair<int, uint>(key, addr.ProcessId));
                    break;
            }
        }
    }

    internal readonly record struct TcpOwnerKey(UInt128 LocalAddress, ushort LocalPort, UInt128 RemoteAddress, ushort RemotePort);

    internal static Dictionary<TcpOwnerKey, uint> BuildTcpOwners(IEnumerable<TcpConnectionInfo> connections)
    {
        var result = new Dictionary<TcpOwnerKey, uint>();
        foreach (var c in connections)
        {
            // TIME_WAIT entries can be owned by PID 0/4; never let those overwrite
            // a live connection belonging to a user process on the same local port.
            if (c.Pid <= 4 || c.RemotePort == 0) continue;
            var key = new TcpOwnerKey(Addr.FromIPAddress(c.LocalAddress), c.LocalPort,
                Addr.FromIPAddress(c.RemoteAddress), c.RemotePort);
            if (result.TryGetValue(key, out uint previous) && previous != c.Pid)
                result[key] = 0; // ambiguous: fail closed rather than guess
            else
                result.TryAdd(key, c.Pid);
        }
        return result;
    }

    public uint? ResolvePid(byte protocol, ushort localPort, UInt128 localAddress, UInt128 remoteAddress, ushort remotePort)
    {
        int key = Key(protocol, localPort);
        _portOwners.TryGetValue(key, out uint pid);
        if (protocol == Packet.ProtoUdp && pid is 0 or 4)
        {
            lock (_snapshotLock)
            {
                long now = Environment.TickCount64;
                if (now - _lastUdpOwnerSnapshotTick >= 50)
                {
                    _lastUdpOwnerSnapshotTick = now;
                    var endpoints = IpHelper.GetUdpEndpoints(false);
                    endpoints.AddRange(IpHelper.GetUdpEndpoints(true));
                    _udpOwners = endpoints.ToArray();
                }
                var owner = FindUdpOwner(_udpOwners, localAddress, localPort);
                if (owner.HasValue)
                    return owner;
            }
        }
        if (protocol == Packet.ProtoTcp && pid is 0 or 4)
        {
            lock (_snapshotLock)
            {
                long now = Environment.TickCount64;
                if (now - _lastTcpFlowSnapshotTick >= 50)
                {
                    _lastTcpFlowSnapshotTick = now;
                    try
                    {
                        var connections = IpHelper.GetTcpConnections(false);
                        connections.AddRange(IpHelper.GetTcpConnections(true));
                        var owners = BuildTcpOwners(connections);
                        _tcpFlowOwners.Clear();
                        foreach (var pair in owners) _tcpFlowOwners.Add(pair.Key, pair.Value);
                    }
                    catch (Exception ex) { Log?.Invoke(Loc.T("LogConnTablesError", ex.Message)); }
                }
                var flow = new TcpOwnerKey(localAddress, localPort, remoteAddress, remotePort);
                if (_tcpFlowOwners.TryGetValue(flow, out uint owner) && owner > 4)
                    return owner;
            }
        }
        if (pid != 0)
            return pid;

        // Событие сокета ещё не дошло. Читаем таблицу IP Helper, но не чаще раза в 20 мс:
        // при всплеске новых соединений одна выборка обслуживает все.
        lock (_snapshotLock)
        {
            if (_portOwners.TryGetValue(key, out pid))
                return pid;
            long now = Environment.TickCount64;
            if (now - _lastSnapshotTick < 20)
                return null;
            _lastSnapshotTick = now;
            RefreshFromTables(protocol);
        }
        return _portOwners.TryGetValue(key, out pid) ? pid : null;
    }

    internal static uint? FindUdpOwner(IEnumerable<UdpEndpointInfo> endpoints, UInt128 localAddress, ushort localPort)
    {
        var address = Addr.ToIPAddress(localAddress);
        var wildcard = Addr.IsV4(localAddress) ? System.Net.IPAddress.Any : System.Net.IPAddress.IPv6Any;
        uint? owner = null;
        foreach (var endpoint in endpoints)
        {
            if (endpoint.LocalPort != localPort || endpoint.Pid <= 4
                || (!endpoint.LocalAddress.Equals(address) && !endpoint.LocalAddress.Equals(wildcard)))
                continue;
            if (owner.HasValue && owner.Value != endpoint.Pid)
                return null;
            owner = endpoint.Pid;
        }
        return owner;
    }

    private void RefreshFromTables(byte protocol)
    {
        try
        {
            if (protocol == Packet.ProtoTcp)
            {
                foreach (bool v6 in new[] { false, true })
                    foreach (var c in IpHelper.GetTcpConnections(v6))
                        if (c.LocalPort != 0)
                            _portOwners[Key(Packet.ProtoTcp, c.LocalPort)] = c.Pid;
            }
            else
            {
                foreach (bool v6 in new[] { false, true })
                    foreach (var u in IpHelper.GetUdpEndpoints(v6))
                        if (u.LocalPort != 0)
                            _portOwners[Key(Packet.ProtoUdp, u.LocalPort)] = u.Pid;
            }
        }
        catch (Exception ex)
        {
            Log?.Invoke(Loc.T("LogConnTablesError", ex.Message));
        }
    }

    public string? GetImagePath(uint pid)
    {
        if (pid is 0 or 4)
            return null;
        bool cached = _images.TryGetValue(pid, out var entry);
        if (!ProcessNative.TryQuery(pid, wantPath: !cached, out long created, out string? path))
        {
            _images.TryRemove(pid, out _);
            return null;
        }
        if (cached && entry.Created == created)
            return entry.Path;
        if (cached)
            ProcessNative.TryQuery(pid, wantPath: true, out created, out path);
        _images[pid] = (created, path);
        return path;
    }

    /// <summary>PID всех процессов, которые подпадают под правило (для UI и сброса соединений).</summary>
    public List<uint> FindProcesses(Func<string?, bool> predicate)
    {
        var result = new List<uint>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                uint pid = (uint)p.Id;
                if (predicate(GetImagePath(pid)))
                    result.Add(pid);
            }
        }
        return result;
    }

    /// <summary>Удаляет из кэша процессы, которые уже завершились.</summary>
    public void Prune()
    {
        foreach (var pid in _images.Keys)
            if (!ProcessNative.TryQuery(pid, false, out _, out _))
                _images.TryRemove(pid, out _);
    }
}
