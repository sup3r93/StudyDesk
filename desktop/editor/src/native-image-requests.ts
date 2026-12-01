/** Request only the existing native picker; this protocol never carries a file path, URL, image or credential. */
export class NativeImageRequests {
  private channel: string | null = null;
  private identity: { pageId: string; sessionId: string } | null = null;
  private requestSequence = 0;

  /** Bind the current native challenge without sharing the document-change sequence counter. */
  connect(channel: string): void {
    if (!/^[a-f0-9]{32}$/i.test(channel)) throw new Error('Invalid native image request channel.');
    if (channel !== this.channel) this.requestSequence = 0;
    this.channel = channel;
  }

  /** Start a new counter only when native code changes the selected page or editor session. */
  select(pageId: string, sessionId: string): void {
    if (pageId !== this.identity?.pageId || sessionId !== this.identity?.sessionId)
      this.requestSequence = 0;
    this.identity = { pageId, sessionId };
  }

  /** Clear the previous page association so a delayed toolbar action cannot request a picker for it. */
  clear(): void {
    this.identity = null;
    this.requestSequence = 0;
  }

  /** Emit exactly the audited five fields, refusing read-only, unbound or exhausted sessions. */
  createRequest(editable: boolean): string | null {
    if (
      !editable ||
      !this.channel ||
      !this.identity ||
      this.requestSequence >= Number.MAX_SAFE_INTEGER
    )
      return null;
    this.requestSequence += 1;
    return JSON.stringify({
      type: 'requestImage',
      channel: this.channel,
      pageId: this.identity.pageId,
      sessionId: this.identity.sessionId,
      requestSequence: this.requestSequence,
    });
  }
}
