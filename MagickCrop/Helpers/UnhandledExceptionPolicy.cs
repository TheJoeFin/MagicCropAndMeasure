using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MagickCrop.Helpers;

/// <summary>
/// Last-resort policy for exceptions nothing else handled: writes a log entry and decides whether
/// the process may keep running. Safe to call from any thread; it never throws.
/// </summary>
internal sealed class UnhandledExceptionPolicy(string logDirectory)
{
    /// <summary>More failures than this inside <see cref="FailureWindow"/> end the process.</summary>
    internal const int MaxFailuresPerWindow = 3;
    internal static readonly TimeSpan FailureWindow = TimeSpan.FromSeconds(10);

    private readonly object gate = new();
    private readonly Queue<DateTimeOffset> failures = new();
    private Exception? lastLogged;

    internal string LogDirectory => logDirectory;

    internal static UnhandledExceptionPolicy ForCurrentUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MagickCrop", "Logs"));

    /// <summary>
    /// Records a UI-thread failure and returns true when the app should mark it handled and keep running.
    /// </summary>
    /// <param name="workspace">Only the workspace shell keeps running; the legacy shell keeps its crash behavior.</param>
    /// <param name="hasVisibleWindow">Without a visible window, continuing would leave a process the user cannot see or close.</param>
    internal bool ShouldContinue(Exception exception, bool workspace, bool hasVisibleWindow, DateTimeOffset now)
    {
        lock (gate)
        {
            failures.Enqueue(now);
            while (failures.Count > 0 && now - failures.Peek() > FailureWindow)
                failures.Dequeue();
            return workspace && hasVisibleWindow && failures.Count <= MaxFailuresPerWindow && !IsCritical(exception);
        }
    }

    /// <summary>
    /// True for failures after which the process state cannot be trusted, including when one is wrapped.
    /// </summary>
    internal static bool IsCritical(Exception exception)
    {
        var pending = new Stack<Exception>([exception]);
        while (pending.TryPop(out var current))
        {
            if (current is OutOfMemoryException or StackOverflowException or AccessViolationException
                or SEHException or InsufficientExecutionStackException)
                return true;
            if (current is AggregateException aggregate)
                foreach (var inner in aggregate.InnerExceptions)
                    pending.Push(inner);
            else if (current.InnerException is { } inner)
                pending.Push(inner);
        }
        return false;
    }

    /// <summary>
    /// Appends the exception to today's log file and returns its path, or null when the log could not be written.
    /// </summary>
    internal string? Log(string source, Exception exception)
    {
        Trace.TraceError("{0}: {1}", source, exception);
        string path = Path.Combine(logDirectory, $"unhandled-{DateTime.Now:yyyyMMdd}.log");
        lock (gate)
        {
            // An exception the dispatcher did not handle reaches AppDomain.UnhandledException as well.
            if (ReferenceEquals(exception, lastLogged))
                return path;
            try
            {
                Directory.CreateDirectory(logDirectory);
                var entry = new StringBuilder()
                    .Append('[').Append(DateTimeOffset.Now.ToString("O")).Append("] ").AppendLine(source)
                    .Append("MagickCrop ").Append(typeof(UnhandledExceptionPolicy).Assembly.GetName().Version)
                    .Append(", ").Append(RuntimeInformation.FrameworkDescription)
                    .Append(", ").Append(RuntimeInformation.OSDescription)
                    .Append(", ").AppendLine(RuntimeInformation.ProcessArchitecture.ToString())
                    .AppendLine(exception.ToString())
                    .AppendLine();
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                stream.Write(Encoding.UTF8.GetBytes(entry.ToString()));
                lastLogged = exception;
                return path;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("Could not write the crash log {0}: {1}", path, ex.Message);
                return null;
            }
        }
    }
}
