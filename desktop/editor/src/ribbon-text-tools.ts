import type { Editor } from '@tiptap/core';
import { Mark } from '@tiptap/pm/model';
import type { Node as DocumentNode } from '@tiptap/pm/model';
import { closeHistory } from '@tiptap/pm/history';
import { TextSelection } from '@tiptap/pm/state';
import type { Transaction } from '@tiptap/pm/state';
import { alignments, fontFamilies, lineHeights } from './document-model';

export type CaseMode = 'upper' | 'lower' | 'sentence' | 'title' | 'toggle';
type SimpleVisualMark = 'bold' | 'italic' | 'underline' | 'strike' | 'subscript' | 'superscript';
export interface TextStyleFormat {
  readonly color: string | null;
  readonly backgroundColor: string | null;
  readonly fontFamily: string | null;
  readonly fontSize: number | null;
}
export type VisualFormatMark =
  Readonly<{ type: SimpleVisualMark }> | Readonly<{ type: 'textStyle'; attrs: TextStyleFormat }>;
export interface TextFormatSnapshot {
  readonly formatVersion: 1;
  readonly marks: readonly VisualFormatMark[];
  readonly paragraph: Readonly<{
    textAlign: 'left' | 'center' | 'right' | 'justify' | null;
    lineHeight: 1 | 1.15 | 1.5 | 2 | null;
  }>;
}
const visualTypes = [
  'bold',
  'italic',
  'underline',
  'strike',
  'subscript',
  'superscript',
  'textStyle',
] as const;
const modes: readonly string[] = ['upper', 'lower', 'sentence', 'title', 'toggle'];
interface TextPart {
  from: number;
  to: number;
  text: string;
  marks: readonly Mark[];
  virtual?: boolean;
}

/** Case only the selected ordinary text, retaining every mark and block attribute; no typing mode is changed. */
export function changeTextCase(editor: Editor, mode: CaseMode, language: 'it' | 'en'): boolean {
  if (
    !editable(editor) ||
    editor.state.selection.empty ||
    !modes.includes(mode) ||
    (language !== 'it' && language !== 'en')
  )
    return false;
  if (mode === 'title' && typeof Intl.Segmenter !== 'function') return false;
  const state = editor.state,
    edits: TextPart[] = [];
  let invalid = false;
  for (const range of state.selection.ranges) {
    state.doc.nodesBetween(range.$from.pos, range.$to.pos, (node, position) => {
      if (!node.isTextblock) return;
      const parts: TextPart[] = [];
      node.forEach((child, offset) => {
        const start = position + 1 + offset;
        const from = Math.max(start, range.$from.pos),
          to = Math.min(start + child.nodeSize, range.$to.pos);
        if (from >= to) return;
        parts.push(
          child.isText
            ? { from, to, text: child.text!.slice(from - start, to - start), marks: child.marks }
            : {
                from,
                to,
                text: child.type.name === 'hardBreak' ? '\n' : '\ufffc',
                marks: [],
                virtual: true,
              },
        );
      });
      const converted = caseParts(parts, mode, language);
      if (converted === null) {
        invalid = true;
        return false;
      }
      edits.push(...converted);
      return false;
    });
  }
  if (invalid) return false;
  edits.sort((a, b) => a.from - b.from);
  for (let index = 1; index < edits.length; index++)
    if (edits[index - 1]!.to > edits[index]!.from) return false;
  const transaction = state.tr;
  for (const edit of edits.reverse())
    transaction.replaceWith(edit.from, edit.to, editor.schema.text(edit.text, edit.marks));
  preserveSelection(transaction, state.selection);
  transaction.setStoredMarks(state.storedMarks);
  return applyTransaction(editor, transaction);
}

/** Capture the leading selected text run (or caret) and its paragraph only; semantic marks and content never enter the snapshot. */
export function captureTextFormat(editor: Editor): TextFormatSnapshot | null {
  if (!editor.extensionManager) return null;
  const state = editor.state;
  let marks: readonly Mark[] | undefined, block: DocumentNode | undefined;
  if (state.selection.empty) {
    if (!(state.selection instanceof TextSelection)) return null;
    block = state.selection.$from.parent;
    marks = state.storedMarks ?? state.selection.$from.marks();
  } else {
    let first = Infinity;
    for (const range of state.selection.ranges)
      state.doc.nodesBetween(range.$from.pos, range.$to.pos, (node, position, parent) => {
        if (
          node.isText &&
          position < first &&
          Math.max(position, range.$from.pos) < Math.min(position + node.nodeSize, range.$to.pos)
        ) {
          first = position;
          marks = node.marks;
          block = parent ?? undefined;
        }
      });
  }
  if (!block || !paragraph(block) || !marks || marks.some((mark) => mark.type.name === 'code'))
    return null;
  const visual: VisualFormatMark[] = [];
  for (const type of visualTypes) {
    const mark = marks.find((mark) => mark.type.name === type);
    if (!mark) continue;
    if (type !== 'textStyle') visual.push({ type });
    else {
      const attrs: TextStyleFormat = {
        color: mark.attrs.color ?? null,
        backgroundColor: mark.attrs.backgroundColor ?? null,
        fontFamily: mark.attrs.fontFamily ?? null,
        fontSize: mark.attrs.fontSize ?? null,
      };
      if (Object.values(attrs).some((value) => value !== null)) visual.push({ type, attrs });
    }
  }
  return readFormat({
    formatVersion: 1,
    marks: visual,
    paragraph: {
      textAlign: block.attrs.textAlign ?? null,
      lineHeight: block.attrs.lineHeight ?? null,
    },
  });
}

/** Replace only approved visual formatting, preflighting all targets so incompatible content is never partially formatted. */
export function applyTextFormat(editor: Editor, snapshot: TextFormatSnapshot): boolean {
  if (!editable(editor)) return false;
  const format = readFormat(snapshot);
  if (!format) return false;
  const state = editor.state;
  const desired: Mark[] = [];
  for (const mark of format.marks) {
    const type = editor.schema.marks[mark.type];
    if (!type) return false;
    desired.push(type.create(mark.type === 'textStyle' ? mark.attrs : undefined));
  }
  const blocks = new Map<number, DocumentNode>();
  const runs: { from: number; to: number }[] = [];
  let incompatible = false;
  let caretMarks: readonly Mark[] | undefined;
  if (state.selection.empty) {
    if (!(state.selection instanceof TextSelection) || !paragraph(state.selection.$from.parent))
      return false;
    const block = state.selection.$from.parent;
    const current = state.storedMarks ?? state.selection.$from.marks();
    if (!compatible(block, current, desired)) return false;
    caretMarks = Mark.setFrom([...current.filter((mark) => !visual(mark)), ...desired]);
    blocks.set(state.selection.$from.before(), block);
  } else {
    for (const range of state.selection.ranges)
      state.doc.nodesBetween(range.$from.pos, range.$to.pos, (node, position, parent) => {
        if (node.isTextblock) {
          if (!paragraph(node)) incompatible = true;
          else blocks.set(position, node);
        } else if (node.isBlock && node.isAtom) incompatible = true;
        if (node.isText) {
          if (!parent || !compatible(parent, node.marks, desired)) {
            incompatible = true;
            return;
          }
          const from = Math.max(position, range.$from.pos),
            to = Math.min(position + node.nodeSize, range.$to.pos);
          if (from < to) {
            if (!scalars(node.text!.slice(from - position, to - position))) incompatible = true;
            runs.push({ from, to });
          }
        }
      });
  }
  if (incompatible || blocks.size === 0) return false;
  const transaction = state.tr;
  for (const run of runs) {
    for (const name of visualTypes) {
      const type = editor.schema.marks[name];
      if (type) transaction.removeMark(run.from, run.to, type);
    }
    for (const mark of desired) transaction.addMark(run.from, run.to, mark);
  }
  for (const [position, node] of blocks) {
    if (
      (node.attrs.textAlign ?? null) !== format.paragraph.textAlign ||
      (node.attrs.lineHeight ?? null) !== format.paragraph.lineHeight
    )
      transaction.setNodeMarkup(position, undefined, {
        ...node.attrs,
        textAlign: format.paragraph.textAlign,
        lineHeight: format.paragraph.lineHeight,
      });
  }
  preserveSelection(transaction, state.selection);
  if (caretMarks && !Mark.sameSet(caretMarks, effectiveMarks(editor)))
    transaction.setStoredMarks(caretMarks);
  else transaction.setStoredMarks(state.storedMarks);
  return applyTransaction(editor, transaction, state.selection.empty);
}

function caseParts(
  parts: readonly TextPart[],
  mode: CaseMode,
  language: 'it' | 'en',
): TextPart[] | null {
  const source = parts.map((part) => part.text).join('');
  if (!source || !scalars(source)) return source ? null : [];
  const locale = language === 'it' ? 'it-IT' : 'en-US';
  const lower = source.toLocaleLowerCase(locale),
    upper = source.toLocaleUpperCase(locale);
  const capitals = new Uint8Array(source.length);
  if (mode === 'title') {
    const segmenter = new Intl.Segmenter(locale, { granularity: 'word' });
    for (const segment of segmenter.segment(source)) {
      if (!segment.isWordLike) continue;
      let offset = segment.index;
      for (const character of segment.segment) {
        if (/\p{Cased}/u.test(character)) {
          capitals[offset] = 1;
          break;
        }
        offset += character.length;
      }
    }
  } else if (mode === 'sentence') {
    // Sentence case must not depend on the input already starting its next sentence with an uppercase letter.
    let capitalize = true,
      offset = 0;
    for (const character of source) {
      if (/\p{Cased}/u.test(character) && capitalize) {
        capitals[offset] = 1;
        capitalize = false;
      }
      const next = source[offset + character.length];
      if (
        character === '\n' ||
        character === '\r' ||
        (/[.!?…]/u.test(character) && (next === undefined || /[\s"')\]}»”’]/u.test(next)))
      )
        capitalize = true;
      offset += character.length;
    }
  }
  let originalOffset = 0,
    lowerOffset = 0,
    upperOffset = 0;
  const edits: TextPart[] = [];
  for (const part of parts) {
    let result = '';
    for (const character of part.text) {
      const down = character.toLowerCase(),
        up = character.toUpperCase();
      const lowered = lower.slice(lowerOffset, lowerOffset + down.length),
        raised = upper.slice(upperOffset, upperOffset + up.length);
      if (!scalars(lowered) || !scalars(raised)) return null;
      if (mode === 'upper') result += raised;
      else if (mode === 'lower') result += lowered;
      else if (mode === 'toggle')
        result += character === up && character !== down ? lowered : raised;
      else result += capitals[originalOffset] ? raised : lowered;
      originalOffset += character.length;
      lowerOffset += down.length;
      upperOffset += up.length;
    }
    if (!part.virtual && result !== part.text) edits.push({ ...part, text: result });
  }
  return lowerOffset === lower.length && upperOffset === upper.length ? edits : null;
}

function preserveSelection(transaction: Transaction, original: Editor['state']['selection']): void {
  if (original instanceof TextSelection) {
    const forward = original.anchor <= original.head;
    transaction.setSelection(
      TextSelection.create(
        transaction.doc,
        transaction.mapping.map(original.anchor, forward ? -1 : 1),
        transaction.mapping.map(original.head, forward ? 1 : -1),
      ),
    );
  } else transaction.setSelection(original.map(transaction.doc, transaction.mapping));
}
function editable(editor: Editor): boolean {
  return !!editor.extensionManager && editor.isEditable;
}
function paragraph(node: DocumentNode): boolean {
  return node.type.name === 'paragraph' || node.type.name === 'heading';
}
function visual(mark: Mark): boolean {
  return visualTypes.some((type) => type === mark.type.name);
}
function compatible(
  parent: DocumentNode,
  current: readonly Mark[],
  desired: readonly Mark[],
): boolean {
  return (
    paragraph(parent) &&
    desired.every(
      (mark) =>
        parent.type.allowsMarkType(mark.type) &&
        current
          .filter((item) => !visual(item))
          .every((item) => !item.type.excludes(mark.type) && !mark.type.excludes(item.type)),
    )
  );
}
function effectiveMarks(editor: Editor): readonly Mark[] {
  return editor.state.storedMarks ?? editor.state.selection.$from.marks();
}
function applyTransaction(editor: Editor, transaction: Transaction, allowMarks = false): boolean {
  const before = editor.state.doc,
    marks = effectiveMarks(editor);
  const documentChanged = !transaction.doc.eq(before),
    marksChanged =
      allowMarks &&
      !Mark.sameSet(transaction.storedMarks ?? transaction.selection.$from.marks(), marks);
  if (!editable(editor) || (!documentChanged && !marksChanged)) return false;
  editor.view.dispatch(closeHistory(transaction).scrollIntoView());
  return (
    !editor.state.doc.eq(before) || (allowMarks && !Mark.sameSet(marks, effectiveMarks(editor)))
  );
}
function scalars(value: string): boolean {
  for (let index = 0; index < value.length; index++) {
    const code = value.charCodeAt(index);
    if (code >= 0xd800 && code <= 0xdbff) {
      const next = value.charCodeAt(++index);
      if (!(next >= 0xdc00 && next <= 0xdfff)) return false;
    } else if (code >= 0xdc00 && code <= 0xdfff) return false;
  }
  return true;
}
function record(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === 'object' && !Array.isArray(value);
}
function exact(value: unknown, keys: readonly string[]): value is Record<string, unknown> {
  return (
    record(value) &&
    Object.keys(value).length === keys.length &&
    keys.every((key) => Object.hasOwn(value, key))
  );
}
function readFormat(value: unknown): TextFormatSnapshot | null {
  if (
    !exact(value, ['formatVersion', 'marks', 'paragraph']) ||
    value.formatVersion !== 1 ||
    !Array.isArray(value.marks) ||
    value.marks.length > visualTypes.length ||
    !exact(value.paragraph, ['textAlign', 'lineHeight'])
  )
    return null;
  const textAlign = value.paragraph.textAlign,
    lineHeight = value.paragraph.lineHeight;
  if (
    (textAlign !== null && !alignments.some((item) => item === textAlign)) ||
    (lineHeight !== null && !lineHeights.some((item) => item === lineHeight))
  )
    return null;
  const names = new Set<string>(),
    marks: VisualFormatMark[] = [];
  for (const raw of value.marks) {
    if (
      !record(raw) ||
      typeof raw.type !== 'string' ||
      !visualTypes.some((name) => name === raw.type) ||
      names.has(raw.type)
    )
      return null;
    names.add(raw.type);
    if (raw.type !== 'textStyle') {
      if (!exact(raw, ['type'])) return null;
      marks.push(Object.freeze({ type: raw.type as SimpleVisualMark }));
    } else {
      if (
        !exact(raw, ['type', 'attrs']) ||
        !exact(raw.attrs, ['color', 'backgroundColor', 'fontFamily', 'fontSize'])
      )
        return null;
      const { color, backgroundColor, fontFamily, fontSize } = raw.attrs;
      const colorValue = (item: unknown) =>
        item === null ||
        (typeof item === 'string' && item.length === 7 && /^#[0-9a-f]{6}$/iu.test(item));
      if (
        !colorValue(color) ||
        !colorValue(backgroundColor) ||
        (fontFamily !== null && !fontFamilies.some((item) => item === fontFamily)) ||
        (fontSize !== null &&
          (typeof fontSize !== 'number' ||
            !Number.isInteger(fontSize) ||
            fontSize < 8 ||
            fontSize > 72)) ||
        [color, backgroundColor, fontFamily, fontSize].every((item) => item === null)
      )
        return null;
      marks.push(
        Object.freeze({
          type: 'textStyle',
          attrs: Object.freeze({ color, backgroundColor, fontFamily, fontSize }) as TextStyleFormat,
        }),
      );
    }
  }
  if (names.has('subscript') && names.has('superscript')) return null;
  marks.sort((a, b) => visualTypes.indexOf(a.type) - visualTypes.indexOf(b.type));
  return Object.freeze({
    formatVersion: 1,
    marks: Object.freeze(marks),
    paragraph: Object.freeze({ textAlign, lineHeight }) as TextFormatSnapshot['paragraph'],
  });
}
