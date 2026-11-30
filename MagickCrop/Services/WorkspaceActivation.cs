using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace MagickCrop.Services;

internal sealed record WorkspaceActivationRequest(string[] Files, string? TemporaryImage = null)
{
    internal static string[] OpenPaths(IEnumerable<string> arguments) => arguments
        .Where(path => !path.StartsWith("--", StringComparison.Ordinal) && File.Exists(path))
        .Select(Path.GetFullPath).ToArray();

    internal static string NewSharePath() =>
        Path.Combine(Path.GetTempPath(), $"MagickCrop_Share_{Guid.NewGuid():N}.png");

    internal static bool IsSharePath(string path)
    {
        string fullPath = Path.GetFullPath(path);
        const string prefix = "MagickCrop_Share_";
        string name = Path.GetFileNameWithoutExtension(fullPath);
        return StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(fullPath), Path.TrimEndingDirectorySeparator(Path.GetTempPath())) &&
            Path.GetExtension(fullPath).Equals(".png", StringComparison.OrdinalIgnoreCase) &&
            name.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(name[prefix.Length..], "N", out _);
    }
}

internal sealed class WorkspaceActivation : IDisposable
{
    private const int MaxRequestBytes = 256 * 1024;
    private readonly string channel;
    private readonly Mutex mutex;
    private readonly CancellationTokenSource stopping = new();
    private Task? listener;

    internal WorkspaceActivation(string? channel = null)
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        string suffix = AppProfile.OverrideRoot is { } profile
            ? "." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profile.ToUpperInvariant())))
            : "";
        this.channel = channel ?? $"MagickCrop.Workspace.{process.SessionId}.{identity.User?.Value}{suffix}";
        mutex = new(initiallyOwned: true, $@"Local\{this.channel}", out bool isPrimary);
        IsPrimary = isPrimary;
    }

    internal bool IsPrimary { get; }

    internal void Listen(Func<WorkspaceActivationRequest, Task<bool>> deliver)
    {
        if (!IsPrimary || listener is not null)
            throw new InvalidOperationException("Only the primary workspace can accept activations.");
        var token = stopping.Token;
        listener = Task.Run(() => ListenAsync(deliver, token));
    }

    private async Task ListenAsync(Func<WorkspaceActivationRequest, Task<bool>> deliver, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await using var pipe = new NamedPipeServerStream(channel, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token);
                try
                {
                    using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    requestTimeout.CancelAfter(TimeSpan.FromSeconds(15));
                    var header = new byte[4];
                    await pipe.ReadExactlyAsync(header, requestTimeout.Token);
                    int length = BinaryPrimitives.ReadInt32LittleEndian(header);
                    if (length <= 0 || length > MaxRequestBytes)
                        throw new InvalidDataException("Invalid workspace activation request size.");
                    var payload = new byte[length];
                    await pipe.ReadExactlyAsync(payload, requestTimeout.Token);
                    var request = JsonSerializer.Deserialize<WorkspaceActivationRequest>(payload);
                    if (request?.Files is null)
                        throw new InvalidDataException("Missing workspace activation paths.");
                    bool received = await deliver(request).WaitAsync(token);
                    await pipe.WriteAsync(new byte[] { received ? (byte)1 : (byte)0 }, token);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or ArgumentException)
                {
                    Trace.TraceWarning("Could not receive a workspace activation: {0}", ex.Message);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    Trace.TraceWarning("A workspace activation timed out before delivery.");
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceError("Could not listen for workspace activations: {0}", ex.Message);
        }
    }

    internal async Task<bool> ForwardAsync(WorkspaceActivationRequest request)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(request);
        if (payload.Length > MaxRequestBytes)
            throw new InvalidDataException("Too many files to forward to the workspace.");
        await using var pipe = new NamedPipeClientStream(".", channel, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(15_000);
        if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint processId))
            AllowSetForegroundWindow(processId);
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await pipe.WriteAsync(header);
        await pipe.WriteAsync(payload);
        var response = new byte[1];
        await pipe.ReadExactlyAsync(response);
        return response[0] == 1;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);

    public void Dispose()
    {
        stopping.Cancel();
        if (listener is null)
            stopping.Dispose();
        else
            _ = listener.ContinueWith(task =>
            {
                if (task.Exception is { } failure)
                    Trace.TraceError("Workspace activation listener stopped: {0}", failure);
                stopping.Dispose();
            }, TaskScheduler.Default);
        if (IsPrimary)
            mutex.ReleaseMutex();
        mutex.Dispose();
    }
}
