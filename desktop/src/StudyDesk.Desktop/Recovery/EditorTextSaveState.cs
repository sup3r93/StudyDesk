using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Recovery;

/// <summary>Retains text actually loaded by this editor, independently of whole-page metadata refreshes.</summary>
internal sealed class EditorTextSaveState
{
    internal PageDto? Baseline { get; private set; }
    private string session = string.Empty;
    internal bool HasConflict { get; private set; }

    /// <summary>Starts a baseline only after the matching document has loaded successfully.</summary>
    internal void Loaded(PageDto page, string editorSession)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentException.ThrowIfNullOrWhiteSpace(editorSession);
        Baseline = page;
        session = editorSession;
        HasConflict = false;
    }

    /// <summary>Rejects acknowledgements, captures and conflict notifications from an earlier editor selection.</summary>
    internal bool Matches(Guid? pageId, string editorSession, bool disposed = false) =>
        !disposed && Baseline is not null && Baseline.Id == pageId
        && string.Equals(session, editorSession, StringComparison.Ordinal);

    /// <summary>Marks only the still-selected editor as conflicted without replacing its loaded text.</summary>
    internal void MarkConflict(Guid pageId, string editorSession)
    {
        if (Matches(pageId, editorSession)) { HasConflict = true; }
    }

    /// <summary>Accepts this editor's actual committed DTO, never a later reread or a metadata-save result.</summary>
    internal bool Acknowledge(PageDto committed, string editorSession)
    {
        if (HasConflict || !Matches(committed.Id, editorSession)) { return false; }
        Baseline = committed;
        return true;
    }

    /// <summary>Clears the baseline after the previous editor has been saved or durably recovered.</summary>
    internal void Clear()
    {
        Baseline = null;
        session = string.Empty;
        HasConflict = false;
    }
}
