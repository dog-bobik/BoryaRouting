using System.Net;
using TrafikRuler.Core;
using TrafikRuler.Native;

namespace TrafikRuler.Tests;

public class ProcessResolverTests
{
    [Fact]
    public void UdpOwnerRecoversFromSystemPidWithoutGuessingBetweenProcesses()
    {
        var local = IPAddress.Parse("192.0.2.10");
        var address = Addr.FromIPAddress(local);
        UdpEndpointInfo[] endpoints = [new(local, 49323, 4), new(IPAddress.Any, 49323, 27052)];
        Assert.Equal(27052u, ProcessResolver.FindUdpOwner(endpoints, address, 49323));
        Assert.Null(ProcessResolver.FindUdpOwner([.. endpoints, new(local, 49323, 1234)], address, 49323));
        Assert.Null(ProcessResolver.FindUdpOwner(endpoints, address, 49324));
    }

    [Fact]
    public void TcpOwnerUsesFullTupleAndIgnoresSystemTimeWaitEntries()
    {
        var local = IPAddress.Parse("172.18.0.1");
        var remote = IPAddress.Parse("172.18.0.2");
        var rows = new[]
        {
            new TcpConnectionInfo(local, 60197, remote, 12001, 5, 27052),
            new TcpConnectionInfo(local, 60197, remote, 12002, 5, 27052),
            new TcpConnectionInfo(local, 60197, remote, 12003, 11, 4),
            new TcpConnectionInfo(local, 60197, remote, 12004, 11, 0),
        };
        var owners = ProcessResolver.BuildTcpOwners(rows);
        Assert.Equal(27052u, owners[new(Addr.FromIPAddress(local), 60197, Addr.FromIPAddress(remote), 12001)]);
        Assert.Equal(27052u, owners[new(Addr.FromIPAddress(local), 60197, Addr.FromIPAddress(remote), 12002)]);
        Assert.False(owners.ContainsKey(new(Addr.FromIPAddress(local), 60197, Addr.FromIPAddress(remote), 12003)));
        Assert.False(owners.ContainsKey(new(Addr.FromIPAddress(local), 60197, Addr.FromIPAddress(remote), 12004)));
    }

    [Fact]
    public void AmbiguousTupleIsNotAttributedToEitherProcess()
    {
        var address = IPAddress.Parse("192.0.2.1");
        var rows = new[] { new TcpConnectionInfo(address, 1234, address, 443, 5, 100),
            new TcpConnectionInfo(address, 1234, address, 443, 5, 200) };
        var owners = ProcessResolver.BuildTcpOwners(rows);
        Assert.Equal(0u, owners[new(Addr.FromIPAddress(address), 1234, Addr.FromIPAddress(address), 443)]);
    }
}
