import { getMarkRange } from '@tiptap/core';
import type { Editor } from '@tiptap/core';
import { Mark } from '@tiptap/pm/model';
import type { Node as DocumentNode } from '@tiptap/pm/model';
import { isSafeLink } from './document-model';

/** Apply an existing-policy web mark without focus and only acknowledge the state retained after dispatch. */
export function applyRibbonLink(editor: Editor, href: string): boolean {
  if (
    !editor.extensionManager ||
    !editor.isEditable ||
    !editor.schema.marks.link ||
    !isSafeLink(href)
  )
    return false;
  return changeLink(editor, href);
}

/** Remove an actual web-link target without dispatching a no-op on plain text or internal references. */
export function removeRibbonLink(editor: Editor): boolean {
  if (!editor.extensionManager || !editor.isEditable) return false;
  const type = editor.schema.marks.link;
  if (!type) return false;
  const { selection, storedMarks, doc } = editor.state;
  const present = selection.empty
    ? !!getMarkRange(selection.$from, type) || !!type.isInSet(storedMarks ?? [])
    : doc.rangeHasMark(selection.from, selection.to, type);
  return present && changeLink(editor, null);
}

/** Preflight is dispatch-free; comparing the planned and retained state detects DocumentGuard rejection. */
function changeLink(editor: Editor, href: string | null): boolean {
  const available = editor.can().chain().extendMarkRange('link');
  if (!(href === null ? available.unsetLink() : available.setLink({ href, target: null })).run())
    return false;
  let expectedDocument: DocumentNode | undefined;
  let expectedMarks = editor.state.storedMarks;
  const command = editor.chain().extendMarkRange('link');
  const applied = (href === null ? command.unsetLink() : command.setLink({ href, target: null }))
    .command(({ tr }) => {
      expectedDocument = tr.doc;
      expectedMarks = tr.storedMarks;
      return true;
    })
    .run();
  return (
    applied &&
    expectedDocument !== undefined &&
    editor.state.doc.eq(expectedDocument) &&
    Mark.sameSet(editor.state.storedMarks ?? [], expectedMarks ?? [])
  );
}
