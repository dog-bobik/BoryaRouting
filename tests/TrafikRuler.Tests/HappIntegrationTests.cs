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

    [Fact]
    public void HappCoreBypassesDefaultOnlyWhenTunIsPresent_ExplicitRuleStillWins()
    {
        const string core = @"C:\Program Files\FlyFrogLLC\Happ\core\xray.exe";
        var physical = new AdapterInfo { Id = "wifi", Name = "Wi-Fi", Description = "Wi-Fi", IsUp = true, IfIndex = 5, IPv4 = 1 };
        var tun = new AdapterInfo { Id = "tun", Name = "happ-tun", Description = "sing-tun", IsUp = true, IfIndex = 6, IPv4 = 2 };
        var defaultRule = new ActiveRule { Rule = new Rule { IsDefault = true }, State = RuleState.Active, Target = physical, Stats = new RuleStats() };
        var explicitRule = new ActiveRule { Rule = new Rule { ProgramPath = core }, State = RuleState.Active, Target = physical, Stats = new RuleStats() };
        var adapters = new Dictionary<uint, AdapterInfo> { [5] = physical, [6] = tun };
        var snapshot = new RoutingSnapshot([defaultRule], adapters, true, 1);
        Assert.Null(snapshot.Match(core));
        Assert.Same(defaultRule, snapshot.Match(@"C:\Apps\app.exe"));
        Assert.Same(explicitRule, new RoutingSnapshot([defaultRule, explicitRule], adapters, true, 2).Match(core));
        Assert.Same(defaultRule, new RoutingSnapshot([defaultRule], new Dictionary<uint, AdapterInfo> { [5] = physical }, true, 3).Match(core));
    }
}
