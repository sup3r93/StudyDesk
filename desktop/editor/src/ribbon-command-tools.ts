import { CommandManager } from '@tiptap/core';
import type { Editor } from '@tiptap/core';
import { Mark } from '@tiptap/pm/model';
import { TextSelection } from '@tiptap/pm/state';
import type { Transaction } from '@tiptap/pm/state';
import { fontSizes } from './document-model';

/** Offer bounded literal characters only; callers may show their localized category or name separately. */
export const ribbonSymbols: readonly string[] = Object.freeze([
  '±',
  '×',
  '÷',
  '≠',
  '≤',
  '≥',
  '≈',
  '∞',
  '√',
  '∑',
  '∫',
  '°',
  'α',
  'β',
  'γ',
  'δ',
  'ε',
  'θ',
  'λ',
  'μ',
  'π',
  'σ',
  'φ',
  'ω',
  'Δ',
  'Ω',
  '←',
  '→',
  '↔',
  '↑',
  '↓',
  '✓',
  '•',
  '©',
  '®',
  '™',
  '§',
  '¶',
  '€',
  '£',
  '¥',
]);

/** Stage the installed table command without dispatch, then commit at most one retained document edit. */
export function insertSizedTable(
  editor: Editor,
  rows: number,
  columns: number,
  withHeaderRow: boolean,
): boolean {
  if (
    !editable(editor) ||
    !Number.isInteger(rows) ||
    rows < 1 ||
    rows > 20 ||
    !Number.isInteger(columns) ||
    columns < 1 ||
    columns > 20 ||
    typeof withHeaderRow !== 'boolean' ||
    !editor.schema.nodes.table ||
    !editor.schema.nodes.tableRow ||
    !editor.schema.nodes.tableCell ||
    !editor.schema.nodes.tableHeader ||
    typeof editor.extensionManager.commands.insertTable !== 'function'
  )
    return false;

  let transaction: Transaction | undefined;
  // CommandManager's public custom-state mode builds the real command transaction without dispatching it.
  const staged = new CommandManager({ editor, state: editor.state });
  const planned = staged
    .chain()
    .insertTable({ rows, cols: columns, withHeaderRow })
    .command(({ tr }) => {
      transaction = tr;
      return true;
    })
    .run();
  return planned && transaction !== undefined && applyTransaction(editor, transaction);
}

/** Replace the current selection with a whitelisted Unicode character, never a parsed HTML string. */
export function insertRibbonSymbol(editor: Editor, symbol: string): boolean {
  if (!editable(editor) || !ribbonSymbols.includes(symbol)) return false;
  return insertLiteral(editor, symbol);
}

/** Share the exact local literal date with both the palette preview and its insertion command. */
export function formatRibbonDate(
  language: 'it' | 'en',
  withTime: boolean,
  date: Date = new Date(),
): string | null {
  if (
    (language !== 'it' && language !== 'en') ||
    typeof withTime !== 'boolean' ||
    !(date instanceof Date) ||
    !Number.isFinite(date.getTime())
  )
    return null;
  return new Intl.DateTimeFormat(language === 'it' ? 'it-IT' : 'en-US', {
    calendar: 'gregory',
    numberingSystem: 'latn',
    day: 'numeric',
    month: 'long',
    year: 'numeric',
    ...(withTime ? { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' as const } : {}),
  }).format(date);
}

/** Insert a local Gregorian calendar date as ordinary text; it is a snapshot, not an updating field. */
export function insertRibbonDate(
  editor: Editor,
  language: 'it' | 'en',
  withTime: boolean,
  date: Date = new Date(),
): boolean {
  if (!editable(editor)) return false;
  const value = formatRibbonDate(language, withTime, date);
  return value !== null && insertLiteral(editor, value);
}

/** Step selected runs independently, or change only the future typing mark at a text cursor. */
export function resizeRibbonFont(editor: Editor, direction: -1 | 1): boolean {
  if (!editable(editor) || (direction !== -1 && direction !== 1)) return false;
  const state = editor.state,
    type = editor.schema.marks.textStyle;
  if (!type) return false;
  const transaction = state.tr;
  if (state.selection.empty) {
    if (
      !(state.selection instanceof TextSelection) ||
      !state.selection.$from.parent.type.allowsMarkType(type)
    )
      return false;
    const marks = state.storedMarks ?? state.selection.$from.marks();
    if (marks.some((mark) => mark.type !== type && mark.type.excludes(type))) return false;
    const existing = type.isInSet(marks);
    const next = nextFontSize(existing?.attrs.fontSize ?? 12, direction);
    if (next === undefined || next === null) return false;
    transaction.addStoredMark(type.create({ ...existing?.attrs, fontSize: next }));
    return applyTransaction(editor, transaction, true);
  }
  let unsupported = false;
  for (const range of state.selection.ranges) {
    state.doc.nodesBetween(range.$from.pos, range.$to.pos, (node, position, parent) => {
      if (
        !node.isText ||
        !parent?.type.allowsMarkType(type) ||
        node.marks.some((mark) => mark.type !== type && mark.type.excludes(type))
      )
        return;
      const existing = type.isInSet(node.marks);
      const next = nextFontSize(existing?.attrs.fontSize ?? 12, direction);
      if (next === undefined) {
        unsupported = true;
        return;
      }
      if (next === null) return;
      const from = Math.max(position, range.$from.pos),
        to = Math.min(position + node.nodeSize, range.$to.pos);
      if (from < to)
        transaction.addMark(from, to, type.create({ ...existing?.attrs, fontSize: next }));
    });
  }
  return !unsupported && applyTransaction(editor, transaction);
}

/** Valid imported intermediate sizes step toward the nearest preset in the requested direction. */
function nextFontSize(current: unknown, direction: -1 | 1): number | null | undefined {
  if (typeof current !== 'number' || !Number.isInteger(current) || current < 8 || current > 72)
    return undefined;
  if (direction === 1) return fontSizes.find((size) => size > current) ?? null;
  for (let index = fontSizes.length - 1; index >= 0; index--) {
    if (fontSizes[index]! < current) return fontSizes[index]!;
  }
  return null;
}

/** Check the live edit barrier before staging and immediately before dispatch; no helper changes focus. */
function editable(editor: Editor): boolean {
  return !!editor.extensionManager && editor.isEditable;
}

function insertLiteral(editor: Editor, text: string): boolean {
  return applyTransaction(editor, editor.state.tr.insertText(text));
}

/** Drop no-op plans before dispatch; only caret font changes may commit stored marks without a document edit. */
function applyTransaction(
  editor: Editor,
  transaction: Transaction,
  allowStoredMarks = false,
): boolean {
  const before = editor.state.doc,
    beforeMarks = editor.state.storedMarks;
  const changesDocument = transaction.docChanged && !transaction.doc.eq(transaction.before);
  const changesMarks =
    allowStoredMarks && !Mark.sameSet(transaction.storedMarks ?? [], beforeMarks ?? []);
  if (!editable(editor) || (!changesDocument && !changesMarks) || !before.eq(transaction.before))
    return false;
  editor.view.dispatch(transaction.scrollIntoView());
  // Command booleans alone cannot acknowledge a transaction that DocumentGuard rejected.
  return (
    !editor.state.doc.eq(before) ||
    (allowStoredMarks && !Mark.sameSet(editor.state.storedMarks ?? [], beforeMarks ?? []))
  );
}
