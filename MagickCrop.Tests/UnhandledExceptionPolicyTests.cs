using MagickCrop.Helpers;
using System.IO;
using System.Reflection;

namespace MagickCrop.Tests;

[TestClass]
public sealed class UnhandledExceptionPolicyTests
{
    private static readonly string UnusedLogs = Path.Combine(Path.GetTempPath(), "MagickCrop-UnusedLogs");

    [TestMethod]
    public void CriticalFailuresAreDetectedEvenWhenWrapped()
    {
        Assert.IsTrue(UnhandledExceptionPolicy.IsCritical(new OutOfMemoryException()));
        Assert.IsTrue(UnhandledExceptionPolicy.IsCritical(new InsufficientMemoryException()));
        Assert.IsTrue(UnhandledExceptionPolicy.IsCritical(new TargetInvocationException(new OutOfMemoryException())));
        Assert.IsTrue(UnhandledExceptionPolicy.IsCritical(new AggregateException(new IOException(), new AccessViolationException())));
        Assert.IsFalse(UnhandledExceptionPolicy.IsCritical(new InvalidDataException("Central Directory corrupt.")));
        Assert.IsFalse(UnhandledExceptionPolicy.IsCritical(new TargetInvocationException(new NullReferenceException())));
    }

    [TestMethod]
    public void OnlyTheWorkspaceWithAVisibleWindowKeepsRunningAfterANonCriticalFailure()
    {
        var now = DateTimeOffset.UtcNow;
        var failure = new InvalidOperationException("boom");
        Assert.IsTrue(new UnhandledExceptionPolicy(UnusedLogs).ShouldContinue(failure, workspace: true, hasVisibleWindow: true, now));
        Assert.IsFalse(new UnhandledExceptionPolicy(UnusedLogs).ShouldContinue(failure, workspace: false, hasVisibleWindow: true, now));
        Assert.IsFalse(new UnhandledExceptionPolicy(UnusedLogs).ShouldContinue(failure, workspace: true, hasVisibleWindow: false, now));
        Assert.IsFalse(new UnhandledExceptionPolicy(UnusedLogs).ShouldContinue(new OutOfMemoryException(), workspace: true, hasVisibleWindow: true, now));
    }

    [TestMethod]
    public void RepeatedFailuresInAShortWindowEndTheProcess()
    {
        var policy = new UnhandledExceptionPolicy(UnusedLogs);
        var start = DateTimeOffset.UtcNow;
        var failure = new InvalidOperationException("render loop");
        for (int i = 0; i < UnhandledExceptionPolicy.MaxFailuresPerWindow; i++)
            Assert.IsTrue(policy.ShouldContinue(failure, workspace: true, hasVisibleWindow: true, start.AddSeconds(i)));
        Assert.IsFalse(policy.ShouldContinue(failure, workspace: true, hasVisibleWindow: true,
            start.AddSeconds(UnhandledExceptionPolicy.MaxFailuresPerWindow)));

        var later = start.AddSeconds(UnhandledExceptionPolicy.MaxFailuresPerWindow) + UnhandledExceptionPolicy.FailureWindow + TimeSpan.FromSeconds(1);
        Assert.IsTrue(policy.ShouldContinue(failure, workspace: true, hasVisibleWindow: true, later));
    }

    [TestMethod]
    public void LogAppendsEntriesFromAnyThreadAndNeverThrows()
    {
        string scratch = Directory.CreateTempSubdirectory("MagickCrop-Logs-").FullName;
        try
        {
            string logs = Path.Combine(scratch, "Logs");
            var policy = new UnhandledExceptionPolicy(logs);
            var failures = Enumerable.Range(0, 16).Select(i => new InvalidDataException($"failure-{i:00}")).ToArray();
            Parallel.ForEach(failures, failure => Assert.IsNotNull(policy.Log("parallel", failure)));

            var once = new InvalidOperationException("logged-once-marker");
            string? path = policy.Log("dispatcher", once);
            Assert.AreEqual(path, policy.Log("domain", once));

            string text = string.Concat(Directory.GetFiles(logs).Select(File.ReadAllText));
            foreach (var failure in failures)
                Assert.Contains(failure.Message, text);
            Assert.Contains(typeof(InvalidDataException).FullName!, text);
            Assert.AreEqual(1, text.Split("logged-once-marker").Length - 1, "The same exception should be logged once.");

            string blocked = Path.Combine(scratch, "blocked");
            File.WriteAllText(blocked, "A file sits where the log folder should be.");
            Assert.IsNull(new UnhandledExceptionPolicy(blocked).Log("blocked", new IOException("unwritable")));
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }
}
