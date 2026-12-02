import type { Editor } from '@tiptap/core';
import { Fragment } from '@tiptap/pm/model';
import { closeHistory } from '@tiptap/pm/history';
import { TextSelection } from '@tiptap/pm/state';
import type { Translate } from './study-templates';

export type CoverStyle = 'simple' | 'academic';

/** Prepend an original editable title page without copying, replacing or normalizing the existing body. */
export function insertCoverPage(editor: Editor, style: CoverStyle, translate: Translate): boolean {
  if (
    !editor.extensionManager ||
    !editor.isEditable ||
    (style !== 'simple' && style !== 'academic') ||
    typeof translate !== 'function'
  )
    return false;
  const schema = editor.schema;
  const heading = schema.nodes.heading,
    paragraph = schema.nodes.paragraph,
    pageBreak = schema.nodes.pageBreak;
  if (!heading || !paragraph || !pageBreak) return false;
  const keys = [
    'title',
    'subtitle',
    'author',
    ...(style === 'academic' ? ['course', 'subject', 'academicYear'] : []),
  ];
  const labels: Record<string, string> = {};
  try {
    for (const key of keys) {
      const value = translate(`editor.cover.${key}`);
      if (
        typeof value !== 'string' ||
        !value.trim() ||
        value.length > 200 ||
        /[\u0000-\u001f\u007f]/u.test(value)
      )
        return false;
      labels[key] = value;
    }
  } catch {
    return false;
  }
  const alignment = style === 'simple' ? 'center' : 'left';
  const line = (value?: string) =>
    paragraph.createChecked(
      { textAlign: alignment },
      value === undefined ? undefined : schema.text(value),
    );
  const nodes = [
    heading.createChecked({ level: 1, textAlign: alignment }, schema.text(labels.title!)),
    line(labels.subtitle),
    line(),
    ...(style === 'academic'
      ? [line(labels.course), line(labels.subject), line(labels.academicYear), line()]
      : []),
    line(labels.author),
    pageBreak.createChecked(),
  ];
  const before = editor.state.doc;
  const transaction = editor.state.tr.insert(0, Fragment.from(nodes));
  // Selecting the new placeholder is presentation state; the body's mapped nodes and document attributes are untouched.
  transaction.setSelection(TextSelection.create(transaction.doc, 1, 1 + labels.title!.length));
  if (!transaction.docChanged || transaction.doc.eq(before) || !editor.isEditable) return false;
  editor.view.dispatch(closeHistory(transaction).scrollIntoView());
  return !editor.state.doc.eq(before);
}
