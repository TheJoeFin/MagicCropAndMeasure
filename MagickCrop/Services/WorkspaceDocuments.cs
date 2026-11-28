using MagickCrop.Models;
using System.Collections.ObjectModel;
using System.IO;

namespace MagickCrop.Services;

internal enum WorkspaceOpenKind { File, Recovery, TemporaryImage }
internal enum WorkspaceCloseChoice { Save, Discard, Cancel }

internal sealed class WorkspaceDocuments
{
    private readonly ObservableCollection<EditorDocumentSession> sessions = [];
    private readonly SemaphoreSlim opens = new(1, 1);
    private readonly HashSet<string> saveTargets = new(StringComparer.OrdinalIgnoreCase);
    private string? openingPath;

    internal WorkspaceDocuments() => Sessions = new(sessions);

    internal ReadOnlyObservableCollection<EditorDocumentSession> Sessions { get; }

    internal async Task<EditorDocumentSession> OpenAsync(string input, WorkspaceOpenKind kind,
        Func<EditorDocumentSession, string, bool, Task> load)
    {
        string path = EditorDocumentSession.NormalizePath(input);
        bool project = kind == WorkspaceOpenKind.Recovery ||
            Path.GetExtension(path).Equals(".mcm", StringComparison.OrdinalIgnoreCase);
        await opens.WaitAsync();
        try
        {
            if (kind != WorkspaceOpenKind.TemporaryImage && Find(path) is { } existing)
                return existing;
            if (saveTargets.Contains(path))
                throw new IOException("That path is being saved by an open document. Try again when the save finishes.");
            openingPath = kind == WorkspaceOpenKind.TemporaryImage ? null : path;

            var session = new EditorDocumentSession(
                kind == WorkspaceOpenKind.TemporaryImage ? null : path,
                Path.GetFileNameWithoutExtension(path), project && kind == WorkspaceOpenKind.File ? path : null);
            try
            {
                await load(session, path, project);
                sessions.Add(session);
                return session;
            }
            catch
            {
                await session.DisposeAsync();
                throw;
            }
        }
        finally
        {
            openingPath = null;
            opens.Release();
            if (kind == WorkspaceOpenKind.TemporaryImage)
                AtomicFile.Delete(path);
        }
    }

    internal bool CanSaveTo(EditorDocumentSession target, string path)
    {
        string fullPath = EditorDocumentSession.NormalizePath(path);
        return !StringComparer.OrdinalIgnoreCase.Equals(openingPath, fullPath) &&
            !saveTargets.Contains(fullPath) &&
            (Find(fullPath) is not { } other || other == target);
    }

    internal async Task SaveAsync(EditorDocumentSession session, string destination,
        Func<EditorDocumentSnapshot, string, Task>? write = null)
    {
        string path = EditorDocumentSession.NormalizePath(destination);
        if (!CanSaveTo(session, path))
            throw new InvalidOperationException("That path is already open or in use by another operation.");

        saveTargets.Add(path);
        try
        {
            await session.SaveAsync(path, recovery: false, write);
        }
        finally
        {
            saveTargets.Remove(path);
        }
    }

    private EditorDocumentSession? Find(string fullPath) =>
        sessions.FirstOrDefault(session => session.MatchesPath(fullPath));

    internal static async Task<bool> ApproveCloseAsync(EditorDocumentSession session,
        Func<Task<WorkspaceCloseChoice>> ask, Func<Task<bool>> save)
    {
        if (session.IsBusy)
            return false;
        if (!session.IsDirty)
            return true;

        return (await ask()) switch
        {
            WorkspaceCloseChoice.Discard => true,
            WorkspaceCloseChoice.Save => await save() && !session.IsDirty,
            _ => false
        };
    }

    internal async Task RemoveAsync(EditorDocumentSession session)
    {
        if (sessions.Remove(session))
            await session.DisposeAsync();
    }
}
