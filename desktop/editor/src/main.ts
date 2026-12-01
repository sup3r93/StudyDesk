import { Editor } from '@tiptap/core';
import type { JSONContent } from '@tiptap/core';
import {
  countWords,
  createDocumentExtensions,
  getPrintLayout,
  insertValidatedImage,
  replaceEditorDocument,
  setEditorReadOnly,
} from './document-model';
import { EditorRibbon } from './ribbon';
import { pageLayoutPresets } from './document-page-layout';
import { resolveEditorPaperZoom } from './editor-presentation';
import { DocumentOutlineView } from './outline-view';
import { insertInternalNoteLink } from './note-links';
import { refreshStudyNodeViews } from './study-node-views';
import { NativeImageRequests } from './native-image-requests';
import { NativeDocumentContent } from './native-document-content';
import english from './resources/en.json?raw';
import italian from './resources/it.json?raw';
import './style.css';

interface EditorState {
  pageId: string;
  sessionId: string;
  sequence: number;
  content: JSONContent;
}
interface NativeDocument {
  pageId: string;
  sessionId: string;
  contentJson: string;
}

declare global {
  interface Window {
    CefSharp?: { PostMessage(message: string): void };
    studyDesk: {
      connect(challenge: string): boolean;
      clear(): void;
      setLanguage(language: string, dictionary: Readonly<Record<string, string>>): void;
      setTheme(theme: 'light' | 'dark'): void;
      load(document: NativeDocument): void;
      snapshot(): string | null;
      insertImage(source: string): boolean;
      insertNoteLink(pageId: string, label: string): boolean;
      setReadOnly(value: boolean): void;
    };
  }
}

let current: Omit<EditorState, 'content'> | null = null;
let nativeChannel: string | null = null;
let measuring = false;
let outline: DocumentOutlineView | null = null;
let paperZoom = 1;
let zoomChoice = 'fit';
const imageRequests = new NativeImageRequests();
const documentContent = new NativeDocumentContent();
const catalogs: Readonly<Record<string, Readonly<Record<string, string>>>> = {
  en: JSON.parse(english),
  it: JSON.parse(italian),
};
let translations = catalogs.en!;
const stage = required<HTMLElement>('paper-stage');
const sheets = required<HTMLElement>('sheets');
const notice = required<HTMLElement>('notice');
const paperStatus = required<HTMLElement>('paper-status');
const statusText = document.createElement('span');
// Word/page counters are inspectable text; typing must not announce the footer controls repeatedly.
paperStatus.setAttribute('aria-live', 'off');
let noticeKey: 'editor.editRejected' | 'editor.layoutLimit' | 'editor.layoutUnsupported' | null =
  null;
const zoomControl = document.createElement('select');
for (const value of ['fit', '50', '75', '100', '125', '150', '200']) {
  const option = document.createElement('option');
  option.value = value;
  option.textContent = value === 'fit' ? translate('editor.fitWidth') : value + '%';
  zoomControl.append(option);
}
zoomControl.setAttribute('aria-label', translate('editor.viewZoom'));
zoomControl.addEventListener('change', () => setPaperZoom(zoomControl.value));
paperStatus.replaceChildren(statusText, zoomControl);
const nativeColumns = CSS.supports('column-wrap', 'wrap') && CSS.supports('column-height', '100px');
const pageGapMm = 12;
const printStyle = document.createElement('style');
document.head.append(printStyle);

/** Resolve dedicated UI resources without translating any user-authored document or worksheet after insertion. */
function translate(key: string, ...values: unknown[]): string {
  const template = translations[key] ?? `[${key}]`;
  return template.replace(/\{(\d+)\}/g, (_match, index: string) =>
    String(values[Number(index)] ?? ''),
  );
}

/** Resolve required packaged elements while failing clearly on an invalid editor bundle. */
function required<T extends HTMLElement>(id: string): T {
  const element = document.getElementById(id);
  if (!element) throw new Error('The packaged editor layout is incomplete.');
  return element as T;
}

/** Send a narrowly typed document event; the renderer never receives a server credential. */
function notifyNative(type: string, state?: EditorState): boolean {
  if (!nativeChannel || typeof window.CefSharp?.PostMessage !== 'function') return false;
  window.CefSharp.PostMessage(JSON.stringify({ type, channel: nativeChannel, ...state }));
  return true;
}

/** Return a final native-readable flush with the same page/session/sequence contract. */
function snapshot(): string | null {
  return current ? documentContent.snapshot({ ...current, channel: nativeChannel }) : null;
}

/** Present rejected edits without acknowledging or replacing the previous valid document. */
function editRejected(): void {
  showNotice('editor.editRejected');
}

/** Relocalize only the current transient notice; rejected content never enters this presentation state. */
function showNotice(key: typeof noticeKey): void {
  noticeKey = key;
  notice.textContent = key ? translate(key) : '';
  notice.hidden = key === null;
}

/** Fit the actual saved paper width while preserving print dimensions and the user's stored content. */
function fitPaper(): void {
  const viewport = required<HTMLElement>('paper-scroll');
  const layout = getPrintLayout(editor.state.doc.attrs);
  paperZoom = resolveEditorPaperZoom(layout.widthMm, viewport.clientWidth, zoomChoice);
  stage.style.zoom = String(paperZoom);
  measurePages();
}

/** Keep both read-view and ribbon zoom controls synchronized without adding an editor transaction. */
function setPaperZoom(value: string): void {
  resolveEditorPaperZoom(
    getPrintLayout(editor.state.doc.attrs).widthMm,
    required('paper-scroll').clientWidth,
    value,
  );
  zoomChoice = value;
  zoomControl.value = value;
  for (const select of document.querySelectorAll<HTMLSelectElement>(
    '#toolbar select[data-title="editor.viewZoom"]',
  ))
    select.value = value;
  fitPaper();
}

/** Reset scroll only when native code selects or clears a note. */
function resetDocumentScroll(): void {
  const viewport = required('paper-scroll');
  viewport.scrollTop = 0;
  viewport.scrollLeft = 0;
}

/** Repaint presentation-only pages from the saved paper settings; measured boundaries never enter the document. */
function measurePages(): void {
  if (measuring) return;
  measuring = true;
  requestAnimationFrame(() => {
    measuring = false;
    const layout = getPrintLayout(editor.state.doc.attrs);
    const root = document.documentElement.style;
    root.setProperty('--page-width', `${layout.widthMm}mm`);
    root.setProperty('--page-height', `${layout.heightMm}mm`);
    const top = layout.marginTopMm ?? layout.marginMm;
    const right = layout.marginRightMm ?? layout.marginMm;
    const bottom = layout.marginBottomMm ?? layout.marginMm;
    const left = layout.marginLeftMm ?? layout.marginMm;
    root.setProperty('--page-margin', `${layout.marginMm}mm`);
    root.setProperty('--page-margin-top', `${top}mm`);
    root.setProperty('--page-margin-right', `${right}mm`);
    root.setProperty('--page-margin-bottom', `${bottom}mm`);
    root.setProperty('--page-margin-left', `${left}mm`);
    root.setProperty(
      '--body-width',
      `${layout.bodyWidthMm ?? layout.widthMm - 2 * layout.marginMm}mm`,
    );
    root.setProperty('--body-height', `${layout.bodyHeightMm}mm`);
    root.setProperty('--page-gap', `${pageGapMm}mm`);
    printStyle.textContent = `@page { size:${layout.widthMm}mm ${layout.heightMm}mm; margin:${top}mm ${right}mm ${bottom}mm ${left}mm; }`;
    const step = (layout.heightMm + pageGapMm) * (96 / 25.4);
    const bodyHeight = layout.bodyHeightMm * (96 / 25.4);
    const gap = (top + bottom + pageGapMm) * (96 / 25.4);
    const count = Math.max(
      1,
      Math.ceil(
        (Math.max(bodyHeight, editor.view.dom.getBoundingClientRect().height / paperZoom) +
          gap -
          1) /
          step,
      ),
    );
    if (count > 200) showNotice('editor.layoutLimit');
    const shown = Math.min(200, count);
    sheets.replaceChildren(
      ...Array.from({ length: shown }, (_, index) => {
        const sheet = document.createElement('div');
        sheet.className = 'sheet';
        sheet.style.top = `${index * (layout.heightMm + pageGapMm)}mm`;
        return sheet;
      }),
    );
    stage.style.minHeight = `${shown * layout.heightMm + Math.max(0, shown - 1) * pageGapMm}mm`;
    const preset = pageLayoutPresets.find(
      (paper) =>
        (paper.widthUm === Math.round(layout.widthMm * 1000) &&
          paper.heightUm === Math.round(layout.heightMm * 1000)) ||
        (paper.heightUm === Math.round(layout.widthMm * 1000) &&
          paper.widthUm === Math.round(layout.heightMm * 1000)),
    );
    const number = new Intl.NumberFormat(
      document.documentElement.lang === 'it' ? 'it-IT' : 'en-US',
      { maximumFractionDigits: 3 },
    );
    const paperName = preset
      ? translate(`editor.paperPreset.${preset.key}`)
      : translate(
          'editor.pageLayout.dimensions',
          number.format(layout.widthMm),
          number.format(layout.heightMm),
        );
    statusText.textContent = `${translate(editor.isEditable ? 'editor.mode.editing' : 'editor.mode.readOnly')} · ${translate(count === 1 ? 'editor.printStatusSingle' : 'editor.printStatusPlural', paperName, count)} · ${translate('editor.zoom', Math.round(paperZoom * 100))} · ${translate('editor.words', countWords(editor.state.doc))}`;
  });
}

const editor = new Editor({
  element: required('editor'),
  extensions: createDocumentExtensions(
    editRejected,
    () => translate('editor.taskStatus'),
    translate,
  ),
  editable: false,
  content: { type: 'doc', content: [{ type: 'paragraph' }] },
  editorProps: {
    attributes: {
      'aria-label': translate('editor.label'),
      role: 'textbox',
      'aria-multiline': 'true',
      spellcheck: 'true',
    },
    handleDOMEvents: {
      /** Keep files, remote image requests and drag navigation outside the native bridge origin. */
      drop(_view, event): boolean {
        if (event.dataTransfer?.files.length || event.dataTransfer?.getData('text/uri-list')) {
          event.preventDefault();
          return true;
        }
        return false;
      },
    },
  },
  /** Changes retain native identifiers and are acknowledged only after the host's durable SQLite save. */
  onUpdate: () => {
    if (!current) return;
    current.sequence += 1;
    showNotice(nativeColumns ? null : 'editor.layoutUnsupported');
    documentContent.changed(editor.getJSON());
    notifyNative('documentChanged', { ...current, content: editor.getJSON() });
    outline?.documentChanged();
    fitPaper();
  },
});
outline = new DocumentOutlineView(editor, required('paper-scroll'), paperStatus, translate, () =>
  current
    ? { pageId: current.pageId, sessionId: current.sessionId, document: editor.state.doc }
    : null,
);
const ribbon = new EditorRibbon(
  editor,
  translate,
  setPaperZoom,
  () => {
    if (typeof window.CefSharp?.PostMessage !== 'function') return;
    const message = imageRequests.createRequest(editor.isEditable);
    if (message) window.CefSharp.PostMessage(message);
  },
  {
    toggle: () => outline?.toggle(),
    isOpen: () => outline?.isOpen ?? false,
    available: () => current !== null,
  },
);
outline.onVisibilityChanged = () => {
  ribbon.refresh();
  fitPaper();
};
editor.on('transaction', () => ribbon.refresh());

/** Expose native editability without writing attributes into document JSON or moving its selection. */
function refreshEditorMode(): void {
  editor.view.dom.setAttribute('aria-readonly', String(!editor.isEditable));
  ribbon.refresh();
  measurePages();
}

window.studyDesk = {
  /** Acknowledge a repeated native challenge only after the real post-message API is available. */
  connect(challenge: string): boolean {
    if (!/^[a-f0-9]{32}$/i.test(challenge)) return false;
    nativeChannel = challenge;
    imageRequests.connect(challenge);
    return notifyNative('editorReady');
  },
  /** Clear only after native code has saved the previous note, without leaking it through a stale snapshot. */
  clear(): void {
    current = null;
    imageRequests.clear();
    documentContent.clear();
    replaceEditorDocument(editor, { type: 'doc', content: [{ type: 'paragraph' }] });
    setEditorReadOnly(editor, true);
    showNotice(null);
    ribbon.resetContext();
    refreshEditorMode();
    outline?.documentChanged(true);
    fitPaper();
    resetDocumentScroll();
  },
  /** Refresh only UI resources and accessibility names; existing note content and worksheet titles stay unchanged. */
  setLanguage(language: string, dictionary: Readonly<Record<string, string>>): void {
    if (language !== 'it' && language !== 'en') throw new Error('Unsupported editor UI language.');
    translations = { ...catalogs[language], ...dictionary };
    zoomControl.setAttribute('aria-label', translate('editor.viewZoom'));
    zoomControl.options[0]!.textContent = translate('editor.fitWidth');
    document.documentElement.lang = language;
    document.title = translate('editor.title');
    required('paper-scroll').setAttribute('aria-label', translate('editor.documentSheets'));
    editor.view.dom.setAttribute('aria-label', translate('editor.label'));
    for (const checkbox of editor.view.dom.querySelectorAll<HTMLInputElement>(
      'input[type="checkbox"]',
    ))
      checkbox.setAttribute('aria-label', translate('editor.taskStatus'));
    if (!current) showNotice(null);
    else showNotice(!nativeColumns ? 'editor.layoutUnsupported' : noticeKey);
    refreshStudyNodeViews(editor);
    ribbon.refreshLanguage();
    outline?.refreshLanguage();
    fitPaper();
  },
  /** Follow native appearance while retaining white paper and readable document colors in either theme. */
  setTheme(theme: 'light' | 'dark'): void {
    if (theme !== 'light' && theme !== 'dark') throw new Error('Unsupported editor appearance.');
    document.documentElement.dataset.theme = theme;
  },
  /** Validate against the actual schema before replacing the displayed note or its native identity. */
  load(document: NativeDocument): void {
    const parsed: JSONContent = JSON.parse(document.contentJson);
    replaceEditorDocument(editor, parsed);
    documentContent.load(document.contentJson);
    current = { pageId: document.pageId, sessionId: document.sessionId, sequence: 0 };
    imageRequests.select(document.pageId, document.sessionId);
    setEditorReadOnly(editor, true);
    ribbon.resetContext();
    refreshEditorMode();
    outline?.documentChanged(true);
    showNotice(nativeColumns ? null : 'editor.layoutUnsupported');
    for (const checkbox of editor.view.dom.querySelectorAll<HTMLInputElement>(
      'input[type="checkbox"]',
    ))
      checkbox.disabled = true;
    fitPaper();
    resetDocumentScroll();
  },
  snapshot,
  /** Insert only bounded PNG/JPEG data selected and validated by the existing native picker. */
  insertImage(source: string): boolean {
    const inserted = insertValidatedImage(editor, source, current !== null);
    if (inserted) editor.commands.focus();
    return inserted;
  },
  /** Add a stable note reference without a navigable URL or any additional bridge privilege. */
  insertNoteLink(pageId: string, label: string): boolean {
    const inserted = insertInternalNoteLink(editor, pageId, label, current !== null);
    if (inserted) editor.commands.focus();
    return inserted;
  },
  /** Preserve the native save/navigation barrier and print-only fallback on unsupported renderers. */
  setReadOnly(value: boolean): void {
    setEditorReadOnly(editor, value || current === null || !nativeColumns);
    for (const checkbox of editor.view.dom.querySelectorAll<HTMLInputElement>(
      'input[type="checkbox"]',
    ))
      checkbox.disabled = !editor.isEditable;
    refreshEditorMode();
  },
};

refreshEditorMode();
new ResizeObserver(measurePages).observe(editor.view.dom);
new ResizeObserver(fitPaper).observe(required('paper-scroll'));
document.addEventListener('click', (event) => {
  if ((event.target as Element | null)?.closest('a')) event.preventDefault();
});
measurePages();
