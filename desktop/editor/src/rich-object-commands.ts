import type { Editor } from '@tiptap/core';
import type { Node as DocumentNode } from '@tiptap/pm/model';
import { NodeSelection, TextSelection } from '@tiptap/pm/state';
import { closeHistory } from '@tiptap/pm/history';
import type { Equation } from './equation-model';
import type { DrawingData, TextBoxLayout } from './drawing-model';
import { getDocumentPageLayout } from './document-page-layout';
import { validateRichDocument } from './document-model';
import { canonicalRichPayload } from './rich-object-extensions';
import type { RichObjectType, RichPayload } from './rich-object-extensions';

export type SelectedRichObject =
  | Readonly<{ type: 'equation'; payload: Equation }>
  | Readonly<{ type: 'drawing'; payload: DrawingData }>
  | Readonly<{ type: 'textBox'; payload: TextBoxLayout }>;
interface Target {
  type: RichObjectType;
  position: number;
  node: DocumentNode;
}

export function insertRichEquation(
  editor: Editor,
  payload: unknown,
  replaceSelected = false,
): boolean {
  return change(editor, 'equation', payload, replaceSelected);
}
export function insertRichDrawing(
  editor: Editor,
  payload: unknown,
  replaceSelected = false,
): boolean {
  return change(editor, 'drawing', payload, replaceSelected);
}
export function insertRichTextBox(
  editor: Editor,
  payload: unknown,
  replaceSelected = false,
): boolean {
  return change(editor, 'textBox', payload, replaceSelected);
}

/** Read only the current compatible node/ancestor; native dialogs separately retain their document and selection stamp. */
export function selectedRichObject(editor: Editor): SelectedRichObject | null {
  if (!editor.extensionManager) return null;
  const target = selectedTarget(editor);
  if (!target) return null;
  try {
    validateRichDocument(editor.getJSON());
    return Object.freeze({
      type: target.type,
      payload: canonicalRichPayload(target.type, target.node.attrs[field(target.type)]),
    }) as SelectedRichObject;
  } catch {
    return null;
  }
}
function rich(name: string): name is RichObjectType {
  return name === 'equation' || name === 'drawing' || name === 'textBox';
}
function field(type: RichObjectType): string {
  return type === 'textBox' ? 'layout' : type;
}
function selectedTarget(editor: Editor): Target | null {
  const selection = editor.state.selection;
  if (selection instanceof NodeSelection && rich(selection.node.type.name))
    return {
      type: selection.node.type.name,
      position: selection.from,
      node: selection.node,
    };
  for (let depth = selection.$from.depth; depth > 0; depth--) {
    const node = selection.$from.node(depth),
      position = selection.$from.before(depth);
    if (rich(node.type.name) && selection.to <= position + node.nodeSize - 1)
      return { type: node.type.name, position, node };
  }
  return null;
}

/** Stage payload, geometry upgrade and node in one transaction; a rejected edit cannot leave a format-3 header behind. */
function change(
  editor: Editor,
  type: RichObjectType,
  payload: unknown,
  replaceSelected: boolean,
): boolean {
  if (!editor.extensionManager || !editor.isEditable || typeof replaceSelected !== 'boolean')
    return false;
  const nodeType = editor.schema.nodes[type];
  if (!nodeType) return false;
  let canonical: RichPayload;
  try {
    validateRichDocument(editor.getJSON());
    canonical = canonicalRichPayload(type, payload);
  } catch {
    return false;
  }
  const state = editor.state,
    before = state.doc,
    target = selectedTarget(editor);
  const transaction = state.tr;
  if (replaceSelected) {
    if (!target || target.type !== type) return false;
    try {
      if (
        JSON.stringify(canonicalRichPayload(type, target.node.attrs[field(type)])) ===
        JSON.stringify(canonical)
      )
        return false;
    } catch {
      return false;
    }
    // setNodeMarkup preserves a text box's ordinary body and never substitutes the dialog's layout for its content.
    transaction.setNodeMarkup(
      target.position,
      undefined,
      { [field(type)]: canonical },
      target.node.marks,
    );
  } else {
    const selection = state.selection;
    const selectedNode = selection instanceof NodeSelection && rich(selection.node.type.name);
    if (!selectedNode && !(selection instanceof TextSelection)) return false;
    if (type === 'textBox' && !selection.empty && !selectedNode) return false;
    if (!selection.empty && !selectedNode) {
      let containsRichOrAtom = false;
      state.doc.nodesBetween(selection.from, selection.to, (node) => {
        if (rich(node.type.name) || (node.isBlock && node.isAtom)) containsRichOrAtom = true;
      });
      if (containsRichOrAtom) return false;
    }
    const content = type === 'textBox' ? editor.schema.nodes.paragraph?.createAndFill() : undefined;
    if (type === 'textBox' && !content) return false;
    const node = nodeType.createChecked({ [field(type)]: canonical }, content);
    const count = (document: DocumentNode): number => {
      let total = 0;
      document.descendants((child) => {
        if (child.type === nodeType) total++;
      });
      return total;
    };
    const previousCount = count(before);
    if (selectedNode) transaction.insert(selection.to, node);
    else transaction.replaceSelectionWith(node);
    if (count(transaction.doc) !== previousCount + 1) return false;
  }
  if (!transaction.docChanged || transaction.doc.eq(before)) return false;
  const layout = getDocumentPageLayout(before.attrs);
  transaction
    .setDocAttribute('documentFormatVersion', 3)
    .setDocAttribute('layout', layout)
    .setStoredMarks(state.storedMarks);
  if (!editor.isEditable) return false;
  editor.view.dispatch(closeHistory(transaction).scrollIntoView());
  return !editor.state.doc.eq(before);
}
