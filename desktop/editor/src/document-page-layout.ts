import type { Editor } from '@tiptap/core';
import { closeHistory } from '@tiptap/pm/history';

export interface DocumentPageLayout {
  readonly widthUm: number;
  readonly heightUm: number;
  readonly marginTopUm: number;
  readonly marginRightUm: number;
  readonly marginBottomUm: number;
  readonly marginLeftUm: number;
}

type PresetKey =
  | 'a3'
  | 'a4'
  | 'a5'
  | 'letter'
  | 'legal'
  | 'tabloid'
  | 'statement'
  | 'executive'
  | 'b4jis'
  | 'b5jis'
  | 'envelope9'
  | 'envelope10'
  | 'sheetC'
  | 'envelopeDL'
  | 'envelopeC5'
  | 'envelopeC4'
  | 'envelopeB5'
  | 'envelopeMonarch';
export const pageLayoutPresets: readonly Readonly<{
  key: PresetKey;
  widthUm: number;
  heightUm: number;
}>[] = Object.freeze([
  Object.freeze({ key: 'a3', widthUm: 297_000, heightUm: 420_000 }),
  Object.freeze({ key: 'a4', widthUm: 210_000, heightUm: 297_000 }),
  Object.freeze({ key: 'a5', widthUm: 148_000, heightUm: 210_000 }),
  Object.freeze({ key: 'letter', widthUm: 215_900, heightUm: 279_400 }),
  Object.freeze({ key: 'legal', widthUm: 215_900, heightUm: 355_600 }),
  Object.freeze({ key: 'tabloid', widthUm: 279_400, heightUm: 431_800 }),
  Object.freeze({ key: 'statement', widthUm: 139_700, heightUm: 215_900 }),
  Object.freeze({ key: 'executive', widthUm: 184_200, heightUm: 266_700 }),
  Object.freeze({ key: 'b4jis', widthUm: 257_000, heightUm: 364_000 }),
  Object.freeze({ key: 'b5jis', widthUm: 182_000, heightUm: 257_000 }),
  Object.freeze({ key: 'envelope9', widthUm: 98_400, heightUm: 225_400 }),
  Object.freeze({ key: 'envelope10', widthUm: 104_800, heightUm: 241_300 }),
  Object.freeze({ key: 'sheetC', widthUm: 431_800, heightUm: 558_800 }),
  Object.freeze({ key: 'envelopeDL', widthUm: 110_000, heightUm: 220_000 }),
  Object.freeze({ key: 'envelopeC5', widthUm: 162_000, heightUm: 229_000 }),
  Object.freeze({ key: 'envelopeC4', widthUm: 229_000, heightUm: 324_000 }),
  Object.freeze({ key: 'envelopeB5', widthUm: 176_000, heightUm: 250_000 }),
  Object.freeze({ key: 'envelopeMonarch', widthUm: 98_400, heightUm: 190_500 }),
]);
const layoutFields = [
  'widthUm',
  'heightUm',
  'marginTopUm',
  'marginRightUm',
  'marginBottomUm',
  'marginLeftUm',
] as const;
const documentFields = [
  'pageFormat',
  'pageOrientation',
  'pageMarginMm',
  'documentFormatVersion',
  'layout',
];

/** Resolve only the closed physical-layout contract; reading legacy geometry never changes its stored attributes. */
export function getDocumentPageLayout(attributes: Record<string, unknown>): DocumentPageLayout {
  if (!record(attributes) || Object.keys(attributes).some((key) => !documentFields.includes(key)))
    throw new Error('Unsupported document page layout.');
  if (
    (attributes.pageFormat !== undefined &&
      !['a4', 'letter'].includes(attributes.pageFormat as string)) ||
    (attributes.pageOrientation !== undefined &&
      !['portrait', 'landscape'].includes(attributes.pageOrientation as string)) ||
    (attributes.pageMarginMm !== undefined &&
      ![15, 20, 25].includes(attributes.pageMarginMm as number))
  )
    throw new Error('Unsupported legacy page layout.');
  if (attributes.documentFormatVersion === undefined) {
    if (attributes.layout !== undefined)
      throw new Error('Page layout requires a supported document format.');
    let widthUm = attributes.pageFormat === 'letter' ? 215_900 : 210_000;
    let heightUm = attributes.pageFormat === 'letter' ? 279_400 : 297_000;
    if (attributes.pageOrientation === 'landscape') [widthUm, heightUm] = [heightUm, widthUm];
    const marginUm = ((attributes.pageMarginMm as number | undefined) ?? 20) * 1000;
    return Object.freeze({
      widthUm,
      heightUm,
      marginTopUm: marginUm,
      marginRightUm: marginUm,
      marginBottomUm: marginUm,
      marginLeftUm: marginUm,
    });
  }
  if (attributes.documentFormatVersion !== 2 && attributes.documentFormatVersion !== 3)
    throw new Error('Unsupported document format.');
  return readLayout(attributes.layout);
}

/** Apply an explicit geometry change atomically; identical physical settings do not upgrade a legacy note. */
export function applyPageLayout(editor: Editor, layout: DocumentPageLayout): boolean {
  if (!editor.extensionManager || !editor.isEditable) return false;
  const supported = editor.schema.nodes.doc?.spec.attrs;
  if (
    !supported ||
    !Object.hasOwn(supported, 'documentFormatVersion') ||
    !Object.hasOwn(supported, 'layout')
  )
    return false;
  let next: DocumentPageLayout, current: DocumentPageLayout;
  try {
    next = readLayout(layout);
    current = getDocumentPageLayout(editor.state.doc.attrs);
  } catch {
    return false;
  }
  if (sameLayout(current, next)) return false;
  const before = editor.state.doc;
  const transaction = editor.state.tr
    .setDocAttribute(
      'documentFormatVersion',
      editor.state.doc.attrs.documentFormatVersion === 3 ? 3 : 2,
    )
    .setDocAttribute('layout', next)
    .setStoredMarks(editor.state.storedMarks);
  editor.view.dispatch(closeHistory(transaction).scrollIntoView());
  return !editor.state.doc.eq(before);
}

function sameLayout(left: DocumentPageLayout, right: DocumentPageLayout): boolean {
  return layoutFields.every((key) => left[key] === right[key]);
}

function record(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === 'object' && !Array.isArray(value);
}

/** Copy all six exact integer fields so later caller mutations cannot change the persisted ProseMirror attributes. */
function readLayout(value: unknown): DocumentPageLayout {
  if (
    !record(value) ||
    Object.keys(value).length !== layoutFields.length ||
    layoutFields.some((key) => !Object.hasOwn(value, key))
  )
    throw new Error('Incomplete or unsupported physical page layout.');
  for (const key of layoutFields) {
    const amount = value[key];
    const dimension = key === 'widthUm' || key === 'heightUm';
    if (
      typeof amount !== 'number' ||
      !Number.isSafeInteger(amount) ||
      amount < (dimension ? 50_000 : 0) ||
      amount > (dimension ? 600_000 : 100_000)
    )
      throw new Error('Invalid physical page dimension.');
  }
  const result = Object.freeze({
    widthUm: value.widthUm as number,
    heightUm: value.heightUm as number,
    marginTopUm: value.marginTopUm as number,
    marginRightUm: value.marginRightUm as number,
    marginBottomUm: value.marginBottomUm as number,
    marginLeftUm: value.marginLeftUm as number,
  });
  if (
    result.widthUm - result.marginLeftUm - result.marginRightUm < 20_000 ||
    result.heightUm - result.marginTopUm - result.marginBottomUm < 20_000
  )
    throw new Error('The printable page body is too small.');
  return result;
}
