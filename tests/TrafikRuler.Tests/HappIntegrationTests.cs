using TrafikRuler.Core;

namespace TrafikRuler.Tests;

public class HappIntegrationTests
{
    private static AdapterInfo Adapter(string name) => new()
    {
        Id = "test", Name = name, Description = "test"
    };

    [Theory]
    [InlineData(@"C:\Program Files\FlyFrogLLC\Happ\core\xray.exe")]
    [InlineData(@"C:\Program Files\FlyFrogLLC\Happ\core\sing-box.exe")]
    [InlineData(@"C:\Program Files\FlyFrogLLC\Happ\happd.exe")]
    public void HappCoreMustNotUseItsOwnTunnel(string path)
    {
        Assert.True(HappIntegration.IsTunnelLoop(path, Adapter("happ-tun")));
        Assert.False(HappIntegration.IsTunnelLoop(path, Adapter("Wi-Fi")));
    }

    [Theory]
    [InlineData(@"C:\Other\xray.exe")]
    [InlineData(@"C:\Program Files\FlyFrogLLC\Happ\Happ.exe")]
    public void UnrelatedProcessesAreNotIdentifiedAsHappCore(string path) =>
        Assert.False(HappIntegration.IsTunnelLoop(path, Adapter("happ-tun")));
}
