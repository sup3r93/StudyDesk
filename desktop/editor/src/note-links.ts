import { Mark } from '@tiptap/core';
import type { Editor } from '@tiptap/core';
import { requireExactFields, validatePlainText } from './study-node-views';

/** Accept only stable canonical note identities, never a URL, filesystem path or executable scheme. */
export function isCanonicalPageId(value: unknown): value is string {
  return (
    typeof value === 'string' &&
    /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/.test(value) &&
    value !== '00000000-0000-0000-0000-000000000000'
  );
}

/** Preserve the exact one-field note-reference contract consumed by the native graph. */
export function validateNoteLink(value: unknown): asserts value is { pageId: string } {
  requireExactFields(value, ['pageId']);
  if (!isCanonicalPageId(value.pageId)) throw new Error('Invalid internal note identity.');
}

/** Store an inert semantic reference; click navigation will be added only with a separately audited native protocol. */
export const NoteLink = Mark.create({
  name: 'noteLink',
  excludes: 'noteLink link',
  inclusive: false,
  addAttributes() {
    return { pageId: { default: null } };
  },
  parseHTML() {
    return [
      {
        tag: 'span[data-note-link]',
        getAttrs: (element) => {
          const pageId = (element as HTMLElement).dataset.noteLink;
          return isCanonicalPageId(pageId) ? { pageId } : false;
        },
      },
    ];
  },
  renderHTML({ mark }) {
    validateNoteLink(mark.attrs);
    return ['span', { class: 'note-link', 'data-note-link': mark.attrs.pageId }, 0];
  },
});

/** Insert literal labeled note text only where the schema permits its mark, acknowledging only a retained real edit. */
export function insertInternalNoteLink(
  editor: Editor,
  pageId: unknown,
  label: unknown,
  hasDocument: boolean,
): boolean {
  if (!hasDocument || !editor.extensionManager || !editor.isEditable || !isCanonicalPageId(pageId))
    return false;
  try {
    validatePlainText(label, 200, false);
  } catch {
    return false;
  }
  if (!(label as string).trim()) return false;
  const mark = editor.schema.marks.noteLink;
  const selection = editor.state.selection;
  if (
    !mark ||
    !selection.$from.parent.isTextblock ||
    !selection.$to.parent.isTextblock ||
    !selection.$from.parent.type.allowsMarkType(mark) ||
    !selection.$to.parent.type.allowsMarkType(mark)
  )
    return false;
  const before = editor.state.doc;
  const applied = editor
    .chain()
    .insertContent({
      type: 'text',
      text: label as string,
      marks: [{ type: 'noteLink', attrs: { pageId } }],
    })
    .command(({ tr }) => {
      if (!tr.docChanged || tr.doc.eq(before)) {
        tr.setMeta('preventDispatch', true);
        return false;
      }
      return true;
    })
    .run();
  return applied && !editor.state.doc.eq(before);
}
