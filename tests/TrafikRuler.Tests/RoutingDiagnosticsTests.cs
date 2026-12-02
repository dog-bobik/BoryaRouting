using System.IO;
using TrafikRuler.Core;

namespace TrafikRuler.Tests;

[Collection("Localization")]
public class RoutingDiagnosticsTests
{
    [Fact]
    public void SessionIsOptInAndWritesBoundedReportWithFinalSummary()
    {
        string path = Path.Combine(Path.GetTempPath(), $"borya-diag-{Guid.NewGuid():N}.txt");
        try
        {
            Assert.False(RoutingDiagnostics.Enabled);
            RoutingDiagnostics.Start(path);
            RoutingDiagnostics.Write("test-event");
            RoutingDiagnostics.Stop();
            Assert.False(RoutingDiagnostics.Enabled);
            string report = File.ReadAllText(path);
            Assert.Contains("test-event", report);
            Assert.Contains("END received=", report);
        }
        finally
        {
            RoutingDiagnostics.Stop();
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
