import type { Editor } from '@tiptap/core';

export type StudyTranslate = (key: string, ...values: unknown[]) => string;
const views = new WeakMap<Editor, Set<(reset: boolean) => void>>();

/** Register view-only language/mode refresh callbacks without adding document attributes or transactions. */
export function registerStudyNodeView(
  editor: Editor,
  refresh: (reset: boolean) => void,
): () => void {
  let callbacks = views.get(editor);
  if (!callbacks) {
    callbacks = new Set();
    views.set(editor, callbacks);
  }
  callbacks.add(refresh);
  return () => {
    callbacks.delete(refresh);
  };
}

/** Refresh native language/read-only state, or reset transient disclosure state after loading another note. */
export function refreshStudyNodeViews(editor: Editor, reset = false): void {
  for (const refresh of views.get(editor) ?? []) refresh(reset);
}

/** Accept bounded ordinary text only; markup-looking labels are always displayed through textContent/value. */
export function validatePlainText(
  value: unknown,
  maximum: number,
  multiline: boolean,
): asserts value is string {
  if (
    typeof value !== 'string' ||
    Array.from(value).length > maximum ||
    /[\uD800-\uDFFF]/u.test(value) ||
    (multiline ? /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]/u : /[\u0000-\u001f\u007f]/u).test(
      value,
    )
  ) {
    throw new Error('Structured study text is invalid or exceeds its limit.');
  }
}

/** Reject additional fields so future content is never silently discarded or interpreted as active HTML. */
export function requireExactFields(
  value: unknown,
  fields: readonly string[],
): asserts value is Record<string, unknown> {
  if (
    !value ||
    typeof value !== 'object' ||
    Array.isArray(value) ||
    Object.keys(value).length !== fields.length ||
    fields.some((field) => !Object.hasOwn(value, field))
  ) {
    throw new Error('Structured study data contains unsupported fields.');
  }
}
