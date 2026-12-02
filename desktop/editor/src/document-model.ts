import { Extension, Mark, Node, mergeAttributes } from '@tiptap/core';
import type { AnyExtension, Editor, JSONContent } from '@tiptap/core';
import StarterKit from '@tiptap/starter-kit';
import { TableKit } from '@tiptap/extension-table';
import Image from '@tiptap/extension-image';
import { EditorState, Plugin } from '@tiptap/pm/state';
import type { Node as DocumentNode, Schema } from '@tiptap/pm/model';
import { GuidedDiagram, diagramText, validateDiagram } from './guided-diagrams';
import { QuestionAnswer, questionAnswerText, validateQuestionAnswer } from './question-answer';
import { refreshStudyNodeViews } from './study-node-views';
import type { StudyTranslate } from './study-node-views';
import { NoteLink, validateNoteLink } from './note-links';
import { getDocumentPageLayout } from './document-page-layout';
import {
  createRichObjectExtensions,
  validateRichObjectAttributes,
  richNodeText,
  richAggregateCost,
  richDocumentNodeNames,
  textBoxNodeNames,
} from './rich-object-extensions';

/** Keep renderer edits within the same bound as the native DocumentPolicy. */
export const maximumDocumentBytes = 1_048_576;
export const fontFamilies = [
  'Segoe UI',
  'Arial',
  'Calibri',
  'Cambria',
  'Georgia',
  'Times New Roman',
  'Consolas',
] as const;
export const fontSizes = [8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 60, 72] as const;
export const alignments = ['left', 'center', 'right', 'justify'] as const;
export const lineHeights = [1, 1.15, 1.5, 2] as const;

/** Permit inert absolute web references; navigation is always handled outside the renderer. */
export function isSafeLink(value: string): boolean {
  if (value.length > 2048 || /[\s\u0000-\u001f\u007f]/u.test(value)) return false;
  try {
    const url = new URL(value);
    return (
      (url.protocol === 'https:' || url.protocol === 'http:') &&
      !!url.hostname &&
      !url.username &&
      !url.password
    );
  } catch {
    return false;
  }
}

/** Match native PNG/JPEG restrictions without requesting remote content or decoding executable formats. */
export function isAllowedImage(source: string): boolean {
  if (source.length > 350_000 || !/^data:image\/(png|jpeg);base64,[A-Za-z0-9+/=]+$/.test(source))
    return false;
  try {
    const bytes = atob(source.slice(source.indexOf(',') + 1));
    if (bytes.length < 8 || bytes.length > 262_144) return false;
    return source.startsWith('data:image/png;')
      ? [137, 80, 78, 71, 13, 10, 26, 10].every((value, index) => bytes.charCodeAt(index) === value)
      : bytes.charCodeAt(0) === 255 && bytes.charCodeAt(1) === 216 && bytes.charCodeAt(2) === 255;
  } catch {
    return false;
  }
}

/** Acknowledge native image insertion only after the guarded transaction actually changes the document. */
export function insertValidatedImage(
  editor: Editor,
  source: unknown,
  hasDocument: boolean,
): boolean {
  if (
    !hasDocument ||
    !editor.extensionManager ||
    !editor.isEditable ||
    !editor.schema.nodes.image ||
    typeof source !== 'string' ||
    !isAllowedImage(source)
  )
    return false;
  const before = editor.state.doc;
  const applied = editor
    .chain()
    .setImage({ src: source })
    .command(({ tr }) => {
      if (!tr.docChanged || tr.doc.eq(before)) {
        // CommandManager honors preventDispatch before touching selection, plugin state or undo history.
        tr.setMeta('preventDispatch', true);
        return false;
      }
      return true;
    })
    .run();
  // Tiptap command success alone does not prove that a filterTransaction guard accepted its edit.
  return applied && !editor.state.doc.eq(before);
}

/** Restrict formatting values at both JSON loading and HTML rendering boundaries. */
function validStyle(name: string, value: unknown): boolean {
  if (value === null || value === undefined) return true;
  switch (name) {
    case 'color':
    case 'backgroundColor':
      return typeof value === 'string' && /^#[0-9a-f]{6}$/i.test(value);
    case 'fontFamily':
      return fontFamilies.some((font) => font === value);
    case 'fontSize':
      return typeof value === 'number' && Number.isInteger(value) && value >= 8 && value <= 72;
    case 'textAlign':
      return alignments.some((alignment) => alignment === value);
    case 'lineHeight':
      return lineHeights.some((height) => height === value);
    default:
      return false;
  }
}

/** Reject unsafe/oversized drafts before replacing a note or committing a renderer transaction. */
export function validateRichDocument(content: JSONContent): void {
  const version3 = content.attrs?.documentFormatVersion === 3;
  if (
    content.type !== 'doc' ||
    (!version3 && new TextEncoder().encode(JSON.stringify(content)).length > maximumDocumentBytes)
  ) {
    throw new Error('The document is invalid or exceeds its native size limit.');
  }
  let total = 0;
  function visit(node: JSONContent, depth: number, inTextBox = false): void {
    const rich = node.type === 'equation' || node.type === 'drawing' || node.type === 'textBox';
    if (rich && !version3) throw new Error('Rich objects require document format 3.');
    if (version3 && (total += 1 + richAggregateCost(node)) > 10_000)
      throw new Error('The document has too many aggregate nodes.');
    if (version3 && !richDocumentNodeNames.includes(node.type ?? ''))
      throw new Error('Unsupported document node.');
    if (inTextBox && !textBoxNodeNames.includes(node.type ?? ''))
      throw new Error('Unsupported content inside a text box.');
    if (rich) validateRichObjectAttributes(node);

    if (depth > 48) throw new Error('The document is nested too deeply.');
    if (node.type === 'guidedDiagram') validateDiagram(node.attrs);
    if (node.type === 'questionAnswer') validateQuestionAnswer(node.attrs);
    if (node.type === 'doc') getDocumentPageLayout(node.attrs === undefined ? {} : node.attrs);
    if (
      node.type === 'image' &&
      (typeof node.attrs?.src !== 'string' || !isAllowedImage(node.attrs.src))
    ) {
      throw new Error('The document contains an unsupported image.');
    }
    if (
      (node.type === 'heading' &&
        node.attrs?.level !== undefined &&
        ![1, 2, 3].includes(node.attrs.level)) ||
      (node.type === 'taskItem' &&
        node.attrs?.checked !== undefined &&
        typeof node.attrs.checked !== 'boolean') ||
      (node.type === 'studyCallout' &&
        node.attrs?.tone !== undefined &&
        !['definition', 'example', 'warning'].includes(node.attrs.tone))
    ) {
      throw new Error('The document contains unsupported structural formatting.');
    }
    for (const key of ['textAlign', 'lineHeight']) {
      if (!validStyle(key, node.attrs?.[key]))
        throw new Error('The document contains unsupported paragraph formatting.');
    }
    for (const mark of node.marks ?? []) {
      if (mark.type === 'noteLink') validateNoteLink(mark.attrs);
      if (mark.type === 'textStyle') {
        for (const key of ['color', 'backgroundColor', 'fontFamily', 'fontSize']) {
          if (!validStyle(key, mark.attrs?.[key]))
            throw new Error('The document contains unsupported text formatting.');
        }
      }
      if (
        mark.type === 'link' &&
        (typeof mark.attrs?.href !== 'string' || !isSafeLink(mark.attrs.href))
      ) {
        throw new Error('The document contains an unsupported link.');
      }
    }
    for (const child of node.content ?? [])
      visit(child, depth + 1, inTextBox || node.type === 'textBox');
  }
  visit(content, 0);
  if (version3 && new TextEncoder().encode(JSON.stringify(content)).length > maximumDocumentBytes)
    throw new Error('The document exceeds its native size limit.');
}

/** Reject unknown schema fields instead of silently deleting them during a load/save round trip. */
export function readSupportedDocument(schema: Schema, content: JSONContent): DocumentNode {
  validateRichDocument(content);
  function checkAttributes(
    attributes: Record<string, unknown> | undefined,
    supported: Record<string, unknown> | undefined,
  ): void {
    if (attributes === undefined) return;
    if (
      !attributes ||
      typeof attributes !== 'object' ||
      Array.isArray(attributes) ||
      Object.keys(attributes).some((key) => !Object.hasOwn(supported ?? {}, key))
    )
      throw new Error('The document contains an unsupported attribute.');
  }
  function visit(node: JSONContent): void {
    const type =
      node.type && Object.hasOwn(schema.nodes, node.type) ? schema.nodes[node.type] : undefined;
    if (
      !type ||
      Object.keys(node).some((key) => !['type', 'attrs', 'content', 'marks', 'text'].includes(key))
    )
      throw new Error('The document contains an unsupported node.');
    checkAttributes(node.attrs, type.spec.attrs);
    for (const mark of node.marks ?? []) {
      const markType = Object.hasOwn(schema.marks, mark.type) ? schema.marks[mark.type] : undefined;
      if (!markType || Object.keys(mark).some((key) => !['type', 'attrs'].includes(key)))
        throw new Error('The document contains an unsupported mark.');
      checkAttributes(mark.attrs, markType.spec.attrs);
    }
    for (const child of node.content ?? []) visit(child);
  }
  visit(content);
  const document = schema.nodeFromJSON(content);
  document.check();
  validateRichDocument(document.toJSON());
  return document;
}

/** Replace a native-selected note atomically and start fresh plugin/history state, without emitting a document update. */
export function replaceEditorDocument(editor: Editor, content: JSONContent): void {
  const document = readSupportedDocument(editor.schema, content);
  const state = EditorState.create({
    schema: editor.schema,
    doc: document,
    plugins: editor.extensionManager.plugins,
  });
  editor.view.updateState(state);
  refreshStudyNodeViews(editor, true);
}

/** Change native read-only state without manufacturing a document update, history entry or sequence increment. */
export function setEditorReadOnly(editor: Editor, readOnly: boolean): void {
  editor.setEditable(!readOnly, false);
  refreshStudyNodeViews(editor);
}

/** Store bounded text formatting as semantic mark attributes rather than raw inline CSS. */
const TextStyle = Mark.create({
  name: 'textStyle',
  addAttributes() {
    return Object.fromEntries(
      ['color', 'backgroundColor', 'fontFamily', 'fontSize'].map((name) => [
        name,
        {
          default: null,
          parseHTML: (element: HTMLElement) => {
            let value: unknown = null;
            if (name === 'color') value = normalizeColor(element.style.color);
            if (name === 'backgroundColor') value = normalizeColor(element.style.backgroundColor);
            if (name === 'fontFamily')
              value = element.style.fontFamily.replace(/["']/g, '').split(',')[0]?.trim() || null;
            if (name === 'fontSize') {
              const match = /^(\d+(?:\.\d+)?)(pt|px)$/.exec(element.style.fontSize);
              value = match ? Math.round(Number(match[1]) * (match[2] === 'px' ? 0.75 : 1)) : null;
            }
            return validStyle(name, value) ? value : null;
          },
          renderHTML: () => ({}),
        },
      ]),
    );
  },
  parseHTML() {
    return [
      {
        tag: 'span',
        getAttrs: (element) => !!(element as HTMLElement).getAttribute('style') && null,
      },
    ];
  },
  renderHTML({ mark }) {
    const styles: string[] = [];
    for (const [name, property] of [
      ['color', 'color'],
      ['backgroundColor', 'background-color'],
      ['fontFamily', 'font-family'],
      ['fontSize', 'font-size'],
    ]) {
      const value: unknown = mark.attrs[name!];
      if (value !== null && value !== undefined && validStyle(name!, value)) {
        styles.push(`${property}:${String(value)}${name === 'fontSize' ? 'pt' : ''}`);
      }
    }
    return ['span', { style: styles.join(';') }, 0];
  },
});

/** Normalize browser-parsed CSS colors into the deliberately small persisted representation. */
function normalizeColor(value: string): string | null {
  if (/^#[0-9a-f]{6}$/i.test(value)) return value.toLowerCase();
  const rgb = /^rgb\(\s*(\d+),\s*(\d+),\s*(\d+)\s*\)$/.exec(value);
  return rgb
    ? '#' +
        rgb
          .slice(1)
          .map((part) => Number(part).toString(16).padStart(2, '0'))
          .join('')
    : null;
}

/** Keep baseline shifts mutually exclusive and interoperable with ordinary HTML. */
function createScriptMark(name: 'subscript' | 'superscript', tag: 'sub' | 'sup'): AnyExtension {
  return Mark.create({
    name,
    excludes: 'subscript superscript',
    parseHTML() {
      return [{ tag }];
    },
    renderHTML({ HTMLAttributes }) {
      return [tag, HTMLAttributes, 0];
    },
  });
}

/** Persist paragraph layout without allowing pasted arbitrary CSS. */
const ParagraphLayout = Extension.create({
  name: 'paragraphLayout',
  addGlobalAttributes() {
    return [
      {
        types: ['paragraph', 'heading'],
        attributes: {
          textAlign: {
            default: null,
            parseHTML: (element: HTMLElement) =>
              validStyle('textAlign', element.style.textAlign) ? element.style.textAlign : null,
            renderHTML: (attributes) =>
              attributes.textAlign && validStyle('textAlign', attributes.textAlign)
                ? { style: `text-align:${attributes.textAlign}` }
                : {},
          },
          lineHeight: {
            default: null,
            parseHTML: (element: HTMLElement) =>
              validStyle('lineHeight', Number(element.style.lineHeight))
                ? Number(element.style.lineHeight)
                : null,
            renderHTML: (attributes) =>
              attributes.lineHeight && validStyle('lineHeight', attributes.lineHeight)
                ? { style: `line-height:${attributes.lineHeight}` }
                : {},
          },
        },
      },
    ];
  },
});

/** Persist physical paper settings on the document itself, with non-destructive defaults for existing notes. */
const PrintDocument = Node.create({
  name: 'doc',
  topNode: true,
  content: 'block+',
  addAttributes() {
    return {
      pageFormat: { default: 'a4' },
      pageOrientation: { default: 'portrait' },
      pageMarginMm: { default: 20 },
      documentFormatVersion: { default: undefined },
      layout: { default: undefined },
    };
  },
});

/** Represent only deliberate user page breaks; automatically measured sheet backgrounds never enter JSON. */
const PageBreak = Node.create({
  name: 'pageBreak',
  group: 'block',
  atom: true,
  selectable: true,
  parseHTML() {
    return [{ tag: 'div[data-page-break]' }];
  },
  renderHTML() {
    return [
      'div',
      {
        'data-page-break': 'true',
        class: 'page-break',
        contenteditable: 'false',
      },
    ];
  },
});

/** Give study prompts semantic styling without embedding clinical advice or external HTML. */
const StudyCallout = Node.create({
  name: 'studyCallout',
  group: 'block',
  content: 'block+',
  defining: true,
  addAttributes() {
    return {
      tone: {
        default: 'definition',
        parseHTML: (element) =>
          ['definition', 'example', 'warning'].includes(element.dataset.tone ?? '')
            ? element.dataset.tone
            : 'definition',
      },
    };
  },
  parseHTML() {
    return [{ tag: 'aside[data-study-callout]' }];
  },
  renderHTML({ node }) {
    return [
      'aside',
      {
        'data-study-callout': 'true',
        'data-tone': ['definition', 'example', 'warning'].includes(node.attrs.tone)
          ? node.attrs.tone
          : 'definition',
      },
      0,
    ];
  },
});

/** Store checklists as real document nodes with editable, keyboard-reachable native HTML checkboxes. */
const TaskList = Node.create({
  name: 'taskList',
  group: 'block',
  content: 'taskItem+',
  parseHTML() {
    return [{ tag: 'ul[data-type="taskList"]' }];
  },
  renderHTML({ HTMLAttributes }) {
    return ['ul', mergeAttributes(HTMLAttributes, { 'data-type': 'taskList' }), 0];
  },
});
const TaskItem = Node.create<{ label: () => string }>({
  name: 'taskItem',
  content: 'paragraph block*',
  defining: true,
  addOptions() {
    return { label: () => '' };
  },
  addAttributes() {
    return {
      checked: {
        default: false,
        keepOnSplit: false,
        parseHTML: (element) => element.getAttribute('data-checked') === 'true',
        renderHTML: (attributes) => ({
          'data-checked': String(attributes.checked === true),
        }),
      },
    };
  },
  parseHTML() {
    return [{ tag: 'li[data-type="taskItem"]' }];
  },
  renderHTML({ HTMLAttributes }) {
    return ['li', mergeAttributes(HTMLAttributes, { 'data-type': 'taskItem' }), 0];
  },
  addKeyboardShortcuts() {
    return {
      Enter: () => this.editor.commands.splitListItem(this.name),
      Tab: () => this.editor.commands.sinkListItem(this.name),
      'Shift-Tab': () => this.editor.commands.liftListItem(this.name),
    };
  },
  addNodeView() {
    return ({ node, getPos, editor }) => {
      const dom = document.createElement('li');
      dom.dataset.type = 'taskItem';
      const checkbox = document.createElement('input');
      checkbox.type = 'checkbox';
      checkbox.checked = node.attrs.checked === true;
      checkbox.setAttribute('aria-label', this.options.label());
      checkbox.disabled = !editor.isEditable;
      const contentDOM = document.createElement('div');
      dom.append(checkbox, contentDOM);
      const change = () => {
        const position = getPos();
        if (!editor.isEditable || typeof position !== 'number') {
          checkbox.checked = node.attrs.checked === true;
          return;
        }
        editor.view.dispatch(
          editor.state.tr.setNodeMarkup(position, undefined, {
            ...editor.state.doc.nodeAt(position)?.attrs,
            checked: checkbox.checked,
          }),
        );
        checkbox.checked = editor.state.doc.nodeAt(position)?.attrs.checked === true;
      };
      checkbox.addEventListener('change', change);
      return {
        dom,
        contentDOM,
        update(updated) {
          if (updated.type !== node.type) return false;
          node = updated;
          checkbox.checked = updated.attrs.checked === true;
          return true;
        },
        stopEvent: (event) => event.target === checkbox,
        destroy() {
          checkbox.removeEventListener('change', change);
        },
      };
    };
  },
});

/** Reject an unsafe paste or oversized edit atomically, preserving the previous valid draft. */
const DocumentGuard = Extension.create<{ rejected: () => void }>({
  name: 'documentGuard',
  addOptions() {
    return { rejected: () => undefined };
  },
  addProseMirrorPlugins() {
    return [
      new Plugin({
        filterTransaction: (transaction) => {
          if (!transaction.docChanged) return true;
          try {
            validateRichDocument(transaction.doc.toJSON());
            return true;
          } catch {
            this.options.rejected();
            return false;
          }
        },
      }),
    ];
  },
});

/** Supply exactly the same real schema to the browser and headless round-trip tests. */
export function createDocumentExtensions(
  rejected: () => void = () => undefined,
  taskLabel: () => string = () => '',
  translate: StudyTranslate = (key) => key,
): AnyExtension[] {
  return [
    StarterKit.configure({
      document: false,
      heading: { levels: [1, 2, 3] },
      link: {
        openOnClick: false,
        autolink: false,
        linkOnPaste: false,
        isAllowedUri: (value) => isSafeLink(value),
      },
      trailingNode: false,
    }),
    PrintDocument,
    TableKit,
    Image.configure({ allowBase64: true }),
    TextStyle,
    ParagraphLayout,
    createScriptMark('subscript', 'sub'),
    createScriptMark('superscript', 'sup'),
    TaskList,
    TaskItem.configure({ label: taskLabel }),
    PageBreak,
    StudyCallout,
    GuidedDiagram.configure({ translate }),
    QuestionAnswer.configure({ translate }),
    NoteLink,
    ...createRichObjectExtensions(translate, rejected),
    DocumentGuard.configure({ rejected }),
  ];
}

export interface PrintLayout {
  widthMm: number;
  heightMm: number;
  marginMm: number;
  bodyHeightMm: number;
  marginTopMm?: number;
  marginRightMm?: number;
  marginBottomMm?: number;
  marginLeftMm?: number;
  bodyWidthMm?: number;
}

/** Resolve closed saved geometry into millimeters without upgrading or rewriting the user's document. */
export function getPrintLayout(attributes: Record<string, unknown>): PrintLayout {
  const layout = getDocumentPageLayout(attributes);
  const widthMm = layout.widthUm / 1000,
    heightMm = layout.heightUm / 1000,
    marginMm = layout.marginTopUm / 1000;
  if (attributes.documentFormatVersion === 2 || attributes.documentFormatVersion === 3)
    return {
      widthMm,
      heightMm,
      marginMm,
      bodyHeightMm: (layout.heightUm - layout.marginTopUm - layout.marginBottomUm) / 1000,
      marginTopMm: marginMm,
      marginRightMm: layout.marginRightUm / 1000,
      marginBottomMm: layout.marginBottomUm / 1000,
      marginLeftMm: layout.marginLeftUm / 1000,
      bodyWidthMm: (layout.widthUm - layout.marginLeftUm - layout.marginRightUm) / 1000,
    };
  // Retain the exact legacy object shape and floating-point calculation for existing callers and documents.
  return { widthMm, heightMm, marginMm, bodyHeightMm: heightMm - 2 * marginMm };
}

/** Resolve view-only zoom without writing any setting into the user's note. */
export function resolvePaperZoom(widthMm: number, viewportWidth: number, choice: string): number {
  if (choice === 'fit')
    return Math.max(0.5, Math.min(1, (viewportWidth - 48) / (widthMm * (96 / 25.4))));
  const percentage = Number(choice);
  if (![50, 75, 100, 125, 150, 200].includes(percentage))
    throw new Error('Unsupported paper zoom.');
  return percentage / 100;
}

export interface TextMatch {
  from: number;
  to: number;
}

/** Find literal text across adjacent marks, never crossing paragraphs or treating input as a regular expression. */
export function findTextMatches(
  doc: DocumentNode,
  query: string,
  matchCase: boolean,
  maximum = 1000,
): TextMatch[] {
  if (!query || query.length > 256) return [];
  const expression = new RegExp(
    query.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'),
    matchCase ? 'gu' : 'giu',
  );
  const matches: TextMatch[] = [];
  doc.descendants((node, position) => {
    if (!node.isTextblock || matches.length >= maximum) return matches.length < maximum;
    const text = node.textBetween(0, node.content.size, '\n', '\ufffc');
    expression.lastIndex = 0;
    for (const match of text.matchAll(expression)) {
      matches.push({
        from: position + 1 + match.index,
        to: position + 1 + match.index + match[0].length,
      });
      if (matches.length >= maximum) break;
    }
    return false;
  });
  return matches;
}

/** Count visible words without including layout nodes or manufacturing study statistics. */
export function countWords(doc: DocumentNode): number {
  const structured: string[] = [];
  doc.descendants((node) => {
    if (node.type.name === 'guidedDiagram') structured.push(diagramText(node.toJSON()));
    if (node.type.name === 'questionAnswer') structured.push(questionAnswerText(node.toJSON()));
    if (node.type.name === 'equation' || node.type.name === 'drawing')
      structured.push(richNodeText(node.toJSON()));
  });
  return (
    [doc.textBetween(0, doc.content.size, ' '), ...structured]
      .join(' ')
      .trim()
      .match(/[\p{L}\p{N}]+(?:['’][\p{L}\p{N}]+)*/gu)?.length ?? 0
  );
}
