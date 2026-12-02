namespace StudyDesk.Desktop.Core.Storage;

/// <summary>Reports that a text draft's loaded baseline no longer matches durable content, without including private text in the error.</summary>
public sealed class LocalPageContentConflictException : InvalidOperationException
{
    /// <summary>Identifies the page whose newer content has been preserved without saving the stale draft.</summary>
    public LocalPageContentConflictException(Guid pageId)
        : base("The page text or hierarchy changed after this editor draft was loaded; no text was saved.")
    {
        PageId = pageId;
    }

    /// <summary>Gets the stable page identity, never its title, body or recovery payload.</summary>
    public Guid PageId { get; }
}
