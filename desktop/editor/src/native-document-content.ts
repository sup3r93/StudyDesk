import type { JSONContent } from '@tiptap/core';

/** Retain the original validated JSON until a real edit, preventing schema defaults from dirtying viewed legacy notes. */
export class NativeDocumentContent {
  private json = '';

  /** Remember the native document verbatim only after the caller validates and successfully loads it. */
  load(validatedJson: string): void {
    this.json = validatedJson;
  }

  /** Adopt canonical editor JSON only after an actual document-changing transaction. */
  changed(content: JSONContent): void {
    this.json = JSON.stringify(content);
  }

  /** Embed the validated raw object without reordering fields, inserting defaults or changing internal whitespace. */
  snapshot(identity: {
    pageId: string;
    sessionId: string;
    sequence: number;
    channel: string | null;
  }): string {
    if (!this.json) throw new Error('No validated native document is loaded.');
    return JSON.stringify(identity).slice(0, -1) + ',"content":' + this.json + '}';
  }

  /** Drop the previous document when native code clears the current note. */
  clear(): void {
    this.json = '';
  }
}
