import { Extension, Node } from '@tiptap/core';
import type { AnyExtension, Editor, JSONContent } from '@tiptap/core';
import { Plugin } from '@tiptap/pm/state';
import type { Transaction } from '@tiptap/pm/state';
import { Fragment, Slice } from '@tiptap/pm/model';
import type { Node as DocumentNode } from '@tiptap/pm/model';
import { closeHistory } from '@tiptap/pm/history';
import {
  parseEquation,
  serializeEquation,
  validateEquation,
  equationToText,
} from './equation-model';
import type { Equation, EquationExpression } from './equation-model';
import {
  validateDrawing,
  validateTextBoxLayout,
  drawingToText,
  planTextBoxGeometry,
} from './drawing-model';
import type { DrawingData, TextBoxLayout } from './drawing-model';
import { createDrawingView, createEquationView, createTextBoxView } from './rich-object-views';
import type { RichObjectBounds } from './rich-object-views';
import { getDocumentPageLayout } from './document-page-layout';
import { registerStudyNodeView, requireExactFields } from './study-node-views';
import type { StudyTranslate } from './study-node-views';

export type RichObjectType = 'equation' | 'drawing' | 'textBox';
export type RichPayload = Equation | DrawingData | TextBoxLayout;
export const richClipboardLimits = Object.freeze({
  maximumHtmlBytes: 4_194_304,
  maximumTextBytes: 1_048_576,
  equationBytes: 32768,
  drawingBytes: 16384,
  textBoxBytes: 2048,
});
export const richDocumentNodeNames: readonly string[] = Object.freeze([
  'doc',
  'paragraph',
  'text',
  'heading',
  'blockquote',
  'bulletList',
  'orderedList',
  'listItem',
  'codeBlock',
  'hardBreak',
  'horizontalRule',
  'table',
  'tableRow',
  'tableCell',
  'tableHeader',
  'image',
  'taskList',
  'taskItem',
  'pageBreak',
  'studyCallout',
  'guidedDiagram',
  'questionAnswer',
  'equation',
  'drawing',
  'textBox',
]);
export const textBoxNodeNames = Object.freeze(
  richDocumentNodeNames.filter(
    (name) => !['doc', 'textBox', 'guidedDiagram', 'questionAnswer', 'pageBreak'].includes(name),
  ),
);
const marker = 'data-studydesk-rich-object';
const field = (type: RichObjectType) => (type === 'textBox' ? 'layout' : type);
const attribute = (type: RichObjectType) => `data-studydesk-${field(type)}`;

/** Produce an owned immutable model snapshot before it can become a persisted node attribute. */
export function canonicalRichPayload(type: RichObjectType, value: unknown): RichPayload {
  if (type !== 'equation' && type !== 'drawing' && type !== 'textBox')
    throw new Error('Unsupported rich object type.');
  if (type === 'equation') {
    const equation = JSON.parse(serializeEquation(value)) as Equation;
    return parseEquation(equation.source);
  }
  if (type === 'drawing') {
    validateDrawing(value);
    return Object.freeze({
      kind: value.kind,
      alignment: value.alignment,
      widthUm: value.widthUm,
      heightUm: value.heightUm,
      strokeWidthUm: value.strokeWidthUm,
      strokeColor: value.strokeColor,
      fillColor: value.fillColor,
      text: value.text,
    });
  }
  validateTextBoxLayout(value);
  return Object.freeze({
    alignment: value.alignment,
    widthUm: value.widthUm,
    minHeightUm: value.minHeightUm,
    strokeWidthUm: value.strokeWidthUm,
    strokeColor: value.strokeColor,
    fillColor: value.fillColor,
    paddingUm: value.paddingUm,
  });
}

/** Wrapper attributes stay exact, independently of ProseMirror's schema-default materialization. */
export function validateRichObjectAttributes(node: JSONContent): void {
  if (node.type === 'equation') {
    requireExactFields(node.attrs, ['equation']);
    validateEquation(node.attrs.equation);
  } else if (node.type === 'drawing') {
    requireExactFields(node.attrs, ['drawing']);
    validateDrawing(node.attrs.drawing);
  } else if (node.type === 'textBox') {
    requireExactFields(node.attrs, ['layout']);
    validateTextBoxLayout(node.attrs.layout);
  } else throw new Error('Unsupported rich object node.');
}

/** Occurrences, not unique object identities: count only validated equation AST nodes in addition to document nodes. */
export function richAggregateCost(node: JSONContent): number {
  if (node.type !== 'equation') return 0;
  validateRichObjectAttributes(node);
  const count = (value: EquationExpression): number =>
    1 +
    Object.values(value).reduce<number>(
      (sum, child) =>
        sum +
        (child !== null && typeof child === 'object' ? count(child as EquationExpression) : 0),
      0,
    );
  return count((node.attrs!.equation as Equation).expression);
}
export function richNodeText(node: JSONContent): string {
  validateRichObjectAttributes(node);
  return node.type === 'equation'
    ? equationToText(node.attrs!.equation)
    : node.type === 'drawing'
      ? drawingToText(node.attrs!.drawing)
      : '';
}

/** Bound the complete clipboard input before ProseMirror parses HTML or chooses a plain-text fallback. */
export function richClipboardInputWithinLimit(html: string, text: string): boolean {
  return (
    bounded(html, richClipboardLimits.maximumHtmlBytes) &&
    bounded(text, richClipboardLimits.maximumTextBytes) &&
    richClipboardMarkerCount(html) <= 10_000
  );
}
/** Detect the reserved attribute only in a tag, outside quoted values; this is not an HTML-to-document parser. */
export function hasRichClipboardMarker(html: string): boolean {
  return richClipboardMarkerCount(html) > 0;
}
function richClipboardMarkerCount(html: string): number {
  if (!bounded(html, richClipboardLimits.maximumHtmlBytes)) return 10_001;
  let count = 0;
  let tag = false,
    quote: string | null = null;
  for (let index = 0; index < html.length; index++) {
    const character = html[index]!;
    if (!tag) {
      if (character === '<') tag = true;
      continue;
    }
    if (quote) {
      if (character === quote) quote = null;
      continue;
    }
    if (character === '"' || character === "'") {
      quote = character;
      continue;
    }
    if (character === '>') {
      tag = false;
      continue;
    }
    if (
      (character === 'd' || character === 'D') &&
      /[\t\n\f\r /]/u.test(html[index - 1] ?? '') &&
      html.slice(index, index + marker.length).toLowerCase() === marker &&
      /[\t\n\f\r =]/u.test(html[index + marker.length] ?? '')
    ) {
      if (++count > 10_000) return count;
    }
  }
  return count;
}

/** A code/plain-text fallback must not turn a reserved rich marker into silently stripped ordinary content. */
export function richClipboardSliceAllowed(html: string, content: Fragment): boolean {
  const expected = richClipboardMarkerCount(html);
  if (expected === 0) return true;
  let retained = 0,
    valid = true;
  content.descendants((node) => {
    if (['equation', 'drawing', 'textBox'].includes(node.type.name)) {
      retained++;
      try {
        validateRichObjectAttributes(node.toJSON());
      } catch {
        valid = false;
      }
    }
  });
  return valid && retained === expected;
}

/** A valid rich paste is an explicit user edit: insert its Slice and promote geometry in one guarded transaction. */
export function applyRichPaste(editor: Editor, slice: Slice): boolean {
  if (!editor.extensionManager || !editor.isEditable || !(slice instanceof Slice)) return false;
  let rich = false,
    count = 0;
  const clone = (content: Fragment, depth: number): Fragment => {
    if (depth > 48) throw new Error('Rich clipboard content is too deeply nested.');
    const nodes = [];
    for (let index = 0; index < content.childCount; index++) {
      const node = content.child(index);
      if ((count += 1 + richAggregateCost(node.toJSON())) > 10_000)
        throw new Error('Rich clipboard content exceeds its node budget.');
      const type = node.type.name;
      const richNode = type === 'equation' || type === 'drawing' || type === 'textBox';
      if (richNode) rich = true;
      const attributes = richNode
        ? { [field(type)]: canonicalRichPayload(type, node.attrs[field(type)]) }
        : node.attrs;
      nodes.push(
        node.isText
          ? node
          : node.type.create(attributes, clone(node.content, depth + 1), node.marks),
      );
    }
    return Fragment.from(nodes);
  };
  let transaction: Transaction;
  try {
    const content = clone(slice.content, 0);
    if (
      !rich ||
      !Number.isInteger(slice.openStart) ||
      !Number.isInteger(slice.openEnd) ||
      slice.openStart < 0 ||
      slice.openEnd < 0 ||
      slice.openStart > 48 ||
      slice.openEnd > 48
    )
      return false;
    const layout = getDocumentPageLayout(editor.state.doc.attrs);
    transaction = editor.state.tr.replaceSelection(
      new Slice(content, slice.openStart, slice.openEnd),
    );
    if (transaction.doc.eq(editor.state.doc) || !retainsRichPaste(editor, content, transaction))
      return false;
    transaction
      .setDocAttribute('documentFormatVersion', 3)
      .setDocAttribute('layout', layout)
      .setStoredMarks(editor.state.storedMarks);
  } catch {
    return false;
  }
  const before = editor.state.doc;
  editor.view.dispatch(closeHistory(transaction).scrollIntoView());
  return !editor.state.doc.eq(before);
}

/** ProseMirror may fit an open Slice by dropping wrappers; reject any loss of rich payloads or pasted text-box bodies. */
function retainsRichPaste(editor: Editor, pasted: Fragment, transaction: Transaction): boolean {
  const expected = new Map<string, number>(),
    actual = new Map<string, number>();
  const expectedBoxes = new Map<string, number>(),
    actualBoxes = new Map<string, number>();
  const changingBoxes = new Map<number, string>();
  const add = (counts: Map<string, number>, key: string) =>
    counts.set(key, (counts.get(key) ?? 0) + 1);
  const payloadKey = (node: DocumentNode): string | null => {
    const type = node.type.name;
    return type === 'equation' || type === 'drawing' || type === 'textBox'
      ? type + ':' + JSON.stringify(canonicalRichPayload(type, node.attrs[field(type)]))
      : null;
  };
  const { from, to } = editor.state.selection;
  editor.state.doc.descendants((node, position) => {
    const key = payloadKey(node);
    if (!key) return;
    const end = position + node.nodeSize;
    const replaced = position >= from && end <= to;
    if (!replaced) add(expected, key);
    if (node.type.name !== 'textBox') return;
    const intersects = from === to ? position < from && end > to : position < to && end > from;
    if (!intersects) add(expectedBoxes, JSON.stringify(node.toJSON()));
    else if (!replaced) changingBoxes.set(transaction.mapping.map(position, 1), key);
  });
  pasted.descendants((node) => {
    const key = payloadKey(node);
    if (key) add(expected, key);
    if (node.type.name === 'textBox') add(expectedBoxes, JSON.stringify(node.toJSON()));
  });
  transaction.doc.descendants((node, position) => {
    const key = payloadKey(node);
    if (key) add(actual, key);
    // Existing ancestor bodies may change intentionally. Their wrapper/payload is still required above.
    if (node.type.name === 'textBox' && changingBoxes.get(position) !== key)
      add(actualBoxes, JSON.stringify(node.toJSON()));
  });
  const equal = (left: Map<string, number>, right: Map<string, number>) =>
    left.size === right.size && [...left].every(([key, count]) => right.get(key) === count);
  return equal(expected, actual) && equal(expectedBoxes, actualBoxes);
}

function bounded(value: unknown, maximum: number): value is string {
  return (
    typeof value === 'string' &&
    value.length <= maximum &&
    new TextEncoder().encode(value).length <= maximum
  );
}

/** Invalid metadata yields a sentinel, never a false parse rule that could strip its ordinary body into the document. */
export function readRichClipboardPayload(
  type: RichObjectType,
  raw: string | null,
): RichPayload | null {
  if (type !== 'equation' && type !== 'drawing' && type !== 'textBox') return null;
  const maximum =
    type === 'equation'
      ? richClipboardLimits.equationBytes
      : type === 'drawing'
        ? richClipboardLimits.drawingBytes
        : richClipboardLimits.textBoxBytes;
  if (!bounded(raw, maximum)) return null;
  try {
    const payload = canonicalRichPayload(type, JSON.parse(raw));
    const canonical = type === 'equation' ? serializeEquation(payload) : JSON.stringify(payload);
    // Our controlled clipboard writer is canonical: reject duplicate/aliased keys instead of normalizing them away.
    return raw === canonical ? payload : null;
  } catch {
    return null;
  }
}

export function createRichObjectExtensions(
  translate: StudyTranslate,
  rejected: () => void,
): AnyExtension[] {
  const equation = Node.create({
    name: 'equation',
    group: 'block',
    atom: true,
    selectable: true,
    draggable: false,
    addAttributes: () => ({ equation: { default: undefined } }),
    parseHTML: () => [
      {
        tag: `[${marker}="equation"]`,
        priority: 60,
        getAttrs: (element) => pastedAttributes(element as HTMLElement, 'equation'),
      },
      { tag: `[${marker}]`, priority: 1, getAttrs: () => ({ equation: null }) },
    ],
    renderHTML: ({ node }) => [
      'figure',
      {
        [marker]: 'equation',
        [attribute('equation')]: serializeEquation(node.attrs.equation),
        contenteditable: 'false',
      },
      ['pre', equationToText(node.attrs.equation)],
    ],
    addNodeView:
      () =>
      ({ node, editor }) => {
        let current = node;
        const dom = document.createElement('div');
        dom.contentEditable = 'false';
        const refresh = () =>
          dom.replaceChildren(createEquationView(current.attrs.equation, translate));
        refresh();
        const unregister = registerStudyNodeView(editor, refresh);
        return {
          dom,
          update(updated) {
            if (updated.type !== current.type) return false;
            current = updated;
            refresh();
            return true;
          },
          destroy: unregister,
        };
      },
  });
  const drawing = Node.create({
    name: 'drawing',
    group: 'block',
    atom: true,
    selectable: true,
    draggable: false,
    addAttributes: () => ({ drawing: { default: undefined } }),
    parseHTML: () => [
      {
        tag: `[${marker}="drawing"]`,
        priority: 60,
        getAttrs: (element) => pastedAttributes(element as HTMLElement, 'drawing'),
      },
    ],
    renderHTML: ({ node }) => [
      'figure',
      {
        [marker]: 'drawing',
        [attribute('drawing')]: JSON.stringify(canonicalRichPayload('drawing', node.attrs.drawing)),
        contenteditable: 'false',
      },
      ['pre', drawingToText(node.attrs.drawing)],
    ],
    addNodeView:
      () =>
      ({ node, editor, getPos }) => {
        let current = node;
        const dom = document.createElement('div');
        dom.contentEditable = 'false';
        const refresh = () =>
          dom.replaceChildren(
            createDrawingView(current.attrs.drawing, translate, richBounds(editor, getPos())),
          );
        refresh();
        const unregister = registerStudyNodeView(editor, refresh);
        return {
          dom,
          update(updated) {
            if (updated.type !== current.type) return false;
            current = updated;
            refresh();
            return true;
          },
          destroy: unregister,
        };
      },
  });
  const textBox = Node.create({
    name: 'textBox',
    group: 'block',
    content: 'block+',
    defining: true,
    isolating: true,
    selectable: true,
    draggable: false,
    addAttributes: () => ({ layout: { default: undefined } }),
    parseHTML: () => [
      {
        tag: `[${marker}="textBox"]`,
        priority: 60,
        getAttrs: (element) => pastedAttributes(element as HTMLElement, 'textBox'),
      },
    ],
    renderHTML: ({ node }) => [
      'section',
      {
        [marker]: 'textBox',
        [attribute('textBox')]: JSON.stringify(canonicalRichPayload('textBox', node.attrs.layout)),
      },
      0,
    ],
    addNodeView:
      () =>
      ({ node, editor, getPos }) => {
        let current = node;
        const view = createTextBoxView(
          current.attrs.layout,
          translate,
          richBounds(editor, getPos()),
        );
        const refresh = () => {
          const next = createTextBoxView(
            current.attrs.layout,
            translate,
            richBounds(editor, getPos()),
          );
          view.dom.style.cssText = next.dom.style.cssText;
          view.contentDOM.style.cssText = next.contentDOM.style.cssText;
          view.dom.setAttribute('aria-label', next.dom.getAttribute('aria-label')!);
        };
        const unregister = registerStudyNodeView(editor, refresh);
        return {
          dom: view.dom,
          contentDOM: view.contentDOM,
          update(updated) {
            if (updated.type !== current.type) return false;
            current = updated;
            refresh();
            return true;
          },
          destroy: unregister,
        };
      },
  });
  const boundary = Extension.create({
    name: 'richClipboardBoundary',
    priority: 1000,
    addProseMirrorPlugins() {
      return [new ClipboardPlugin(this.editor, rejected)];
    },
  });
  return [equation, drawing, textBox, boundary];
}

class ClipboardPlugin extends Plugin {
  constructor(editor: Editor, rejected: () => void) {
    super({
      props: {
        handlePaste(_view, event, slice) {
          const html = event.clipboardData?.getData('text/html') ?? '';
          if (!richClipboardSliceAllowed(html, slice.content)) {
            event.preventDefault();
            rejected();
            return true;
          }
          let rich = false;
          slice.content.descendants((node) => {
            if (['equation', 'drawing', 'textBox'].includes(node.type.name)) rich = true;
          });
          if (!rich) return false;
          event.preventDefault();
          if (!applyRichPaste(editor, slice)) rejected();
          return true;
        },
        handleDOMEvents: {
          paste(_view, event) {
            const data = event.clipboardData;
            if (
              data &&
              !richClipboardInputWithinLimit(data.getData('text/html'), data.getData('text/plain'))
            ) {
              event.preventDefault();
              rejected();
              return true;
            }
            return false;
          },
        },
      },
    });
  }
}

function pastedAttributes(element: HTMLElement, type: RichObjectType): Record<string, unknown> {
  const payload = readRichClipboardPayload(type, element.getAttribute(attribute(type)));
  const allowed = [
    marker,
    attribute(type),
    'data-pm-slice',
    ...(type === 'textBox' ? [] : ['contenteditable']),
  ];
  if (
    !payload ||
    element.namespaceURI !== 'http://www.w3.org/1999/xhtml' ||
    element.tagName.toLowerCase() !== (type === 'textBox' ? 'section' : 'figure') ||
    Array.from(element.attributes).some((item) => !allowed.includes(item.name)) ||
    (type !== 'textBox' && element.getAttribute('contenteditable') !== 'false')
  )
    return { [field(type)]: null };
  if (type !== 'textBox') {
    const children = element.childNodes;
    const pre =
      children.length === 1 && children[0]!.nodeType === 1 ? (children[0] as HTMLElement) : null;
    const expected = type === 'equation' ? equationToText(payload) : drawingToText(payload);
    if (
      !pre ||
      pre.tagName.toLowerCase() !== 'pre' ||
      pre.attributes.length !== 0 ||
      Array.from(pre.childNodes).some((child) => child.nodeType !== 3) ||
      pre.textContent !== expected
    )
      return { [field(type)]: null };
  }
  return { [field(type)]: payload };
}

/** Derive display bounds from page body and any allowed ancestor text box; payload geometry is never rewritten to fit. */
function richBounds(editor: Editor, position: number | undefined): RichObjectBounds {
  const layout = getDocumentPageLayout(editor.state.doc.attrs);
  let widthUm = layout.widthUm - layout.marginLeftUm - layout.marginRightUm,
    heightUm = layout.heightUm - layout.marginTopUm - layout.marginBottomUm;
  if (position !== undefined) {
    const resolved = editor.state.doc.resolve(position);
    for (let depth = 1; depth <= resolved.depth; depth++)
      if (resolved.node(depth).type.name === 'textBox') {
        const plan = planTextBoxGeometry(resolved.node(depth).attrs.layout);
        const scale = Math.min(1, widthUm / plan.widthUm, heightUm / plan.minHeightUm);
        widthUm = Math.max(1, Math.floor((plan.widthUm - 2 * plan.contentInsets.leftUm) * scale));
        heightUm = Math.max(
          1,
          Math.floor((plan.minHeightUm - 2 * plan.contentInsets.topUm) * scale),
        );
      }
  }
  return Object.freeze({ widthUm, heightUm });
}
