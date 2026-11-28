using MagickCrop.Services;
using System.Windows;

namespace MagickCrop.Workspace;

internal sealed class WorkspaceTab(EditorDocumentSession session, EditorSurface surface)
{
    internal EditorDocumentSession Session { get; } = session;
    internal EditorSurface Surface { get; } = surface;
    public FrameworkElement View => Surface;
    internal string Title => Session.DisplayName + (Session.IsDirty ? " *" : "");
}

internal sealed class WorkspacePane(string id, string title)
{
    internal string Id { get; } = id;
    internal string Title { get; } = title;
    public WorkspacePaneView View { get; } = new();
}
