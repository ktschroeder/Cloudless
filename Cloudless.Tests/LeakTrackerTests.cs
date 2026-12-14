using System.IO;
using System.Runtime.CompilerServices;
using Cloudless.Diagnostics;
using Xunit;

namespace Cloudless.Tests;

public sealed class LeakTrackerTests
{
    [Fact]
    public void GenerateReport_IncludesRegisteredObjectAndClosedTimestamp()
    {
        string tag = $"tracked-{Guid.NewGuid():N}";
        object trackedObject = new();

        LeakTracker.Register(trackedObject, tag);
        LeakTracker.MarkClosed(trackedObject);

        string report = LeakTracker.GenerateReport(forceGc: false);
        string line = Assert.Single(report.Split(Environment.NewLine), line => line.Contains(tag));

        Assert.Contains("| True |", line);
        Assert.DoesNotContain("| (null) |", line);
    }

    [Fact]
    public void PruneCollected_RemovesDeadObjectsThatWereMarkedClosed()
    {
        string tag = $"prunable-{Guid.NewGuid():N}";
        WeakReference<object> weakReference = RegisterAndCloseTemporaryObject(tag);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(weakReference.TryGetTarget(out _));

        LeakTracker.PruneCollected(TimeSpan.Zero);

        Assert.DoesNotContain(tag, LeakTracker.GenerateReport(forceGc: false));
    }

    [Fact]
    public void WriteReportToTempFile_WritesGeneratedReport()
    {
        string tag = $"file-report-{Guid.NewGuid():N}";
        string prefix = $"CloudlessLeakTrackerTests-{Guid.NewGuid():N}";
        object trackedObject = new();
        LeakTracker.Register(trackedObject, tag);

        string path = LeakTracker.WriteReportToTempFile(prefix);
        try
        {
            Assert.StartsWith(prefix, Path.GetFileName(path));
            Assert.Contains(tag, File.ReadAllText(path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<object> RegisterAndCloseTemporaryObject(string tag)
    {
        object trackedObject = new();
        var weakReference = new WeakReference<object>(trackedObject);
        LeakTracker.Register(trackedObject, tag);
        LeakTracker.MarkClosed(trackedObject);
        return weakReference;
    }
}
