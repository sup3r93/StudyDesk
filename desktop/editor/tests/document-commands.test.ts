import './register-typescript.ts';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { Editor } from '@tiptap/core';
import { closeHistory, undoDepth } from '@tiptap/pm/history';
import { CellSelection } from '@tiptap/pm/tables';
import { NativeImageRequests } from '../src/native-image-requests.ts';
import { NativeDocumentContent } from '../src/native-document-content.ts';
import type { JSONContent } from '@tiptap/core';
const {
  createDocumentExtensions,
  countWords,
  findTextMatches,
  getPrintLayout,
  isAllowedImage,
  insertValidatedImage,
  isSafeLink,
  maximumDocumentBytes,
  readSupportedDocument,
  replaceEditorDocument,
  resolvePaperZoom,
  setEditorReadOnly,
  validateRichDocument,
} = await import('../src/document-model.ts');
import { buildStudyTemplate, templateNames } from '../src/study-templates.ts';

/** Use the production schema, commands and plugin state without mounting a browser or opening a window. */
function createEditor(text = 'Alpha beta', rejected: () => void = () => undefined): Editor {
  const editor = new Editor({
    element: null,
    extensions: createDocumentExtensions(rejected),
    content: { type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'text', text }] }] },
  });
  replaceEditorDocument(editor, editor.getJSON());
  return editor;
}

/** Verify serialized JSON survives a real schema reload, including every saved attribute. */
function reopen(editor: Editor): JSONContent {
  const serialized = JSON.stringify(editor.getJSON());
  const node = readSupportedDocument(editor.schema, JSON.parse(serialized));
  assert.equal(node.eq(editor.state.doc), true);
  const other = createEditor();
  try {
    replaceEditorDocument(other, JSON.parse(serialized));
    assert.deepEqual(other.getJSON(), editor.getJSON());
  } finally {
    other.destroy();
  }
  return node.toJSON();
}

test('real text formatting, paragraphs, scripts and history survive JSON reopening', () => {
  const editor = createEditor();
  try {
    editor.commands.setTextSelection({ from: 1, to: 6 });
    assert.equal(editor.commands.toggleBold(), true);
    editor.commands.toggleItalic();
    editor.commands.toggleUnderline();
    editor.commands.toggleStrike();
    editor.commands.setMark('textStyle', {
      color: '#123456',
      backgroundColor: '#fff1a8',
      fontFamily: 'Georgia',
      fontSize: 18,
    });
    editor.commands.setMark('subscript');
    editor.commands.setMark('superscript');
    editor.commands.updateAttributes('paragraph', { textAlign: 'justify', lineHeight: 2 });
    let value = reopen(editor);
    const paragraph = value.content![0]!;
    assert.equal(paragraph.attrs!.textAlign, 'justify');
    assert.equal(paragraph.attrs!.lineHeight, 2);
    const marks = paragraph.content![0]!.marks!;
    assert.ok(marks.some((mark) => mark.type === 'superscript'));
    assert.ok(!marks.some((mark) => mark.type === 'subscript'));
    assert.deepEqual(
      { ...marks.find((mark) => mark.type === 'textStyle')!.attrs },
      { color: '#123456', backgroundColor: '#fff1a8', fontFamily: 'Georgia', fontSize: 18 },
    );
    editor.view.dispatch(closeHistory(editor.state.tr));
    editor.commands.setHeading({ level: 3 });
    value = reopen(editor);
    assert.equal(value.content![0]!.attrs!.level, 3);
    assert.equal(editor.commands.undo(), true);
    assert.equal(editor.state.doc.firstChild!.type.name, 'paragraph');
    assert.equal(editor.commands.redo(), true);
    assert.equal(editor.state.doc.firstChild!.type.name, 'heading');
  } finally {
    editor.destroy();
  }
});

test('actual table row, column and header commands mutate the real document and reopen', () => {
  const editor = createEditor();
  try {
    replaceEditorDocument(editor, { type: 'doc', content: [{ type: 'paragraph' }] });
    assert.equal(editor.commands.insertTable({ rows: 2, cols: 2, withHeaderRow: true }), true);
    assert.equal(editor.commands.addRowAfter(), true);
    assert.equal(editor.commands.addColumnAfter(), true);
    let table = editor.state.doc.firstChild!;
    assert.equal(table.type.name, 'table');
    assert.equal(table.childCount, 3);
    assert.equal(table.firstChild!.childCount, 3);
    assert.equal(editor.commands.toggleHeaderRow(), true);
    assert.equal(editor.state.doc.firstChild!.firstChild!.firstChild!.type.name, 'tableCell');
    assert.equal(editor.commands.toggleHeaderRow(), true);
    assert.equal(editor.state.doc.firstChild!.firstChild!.firstChild!.type.name, 'tableHeader');
    const cells: number[] = [];
    editor.state.doc.descendants((node, position) => {
      if (node.type.name === 'tableCell' || node.type.name === 'tableHeader') cells.push(position);
    });
    editor.view.dispatch(
      editor.state.tr.setSelection(
        new CellSelection(editor.state.doc.resolve(cells[0]!), editor.state.doc.resolve(cells[1]!)),
      ),
    );
    assert.equal(editor.commands.mergeCells(), true);
    assert.equal(editor.state.doc.firstChild!.firstChild!.firstChild!.attrs.colspan, 2);
    assert.equal(editor.commands.splitCell(), true);
    assert.equal(editor.state.doc.firstChild!.firstChild!.childCount, 3);
    reopen(editor);
    assert.equal(editor.commands.deleteRow(), true);
    assert.equal(editor.commands.deleteColumn(), true);
    table = editor.state.doc.firstChild!;
    assert.equal(table.childCount, 2);
    assert.equal(table.firstChild!.childCount, 2);
    reopen(editor);
    assert.equal(editor.commands.deleteTable(), true);
    assert.ok(!editor.state.doc.textContent);
    reopen(editor);
  } finally {
    editor.destroy();
  }
});

test('checklists store checkbox state and list nesting with real commands', () => {
  const editor = createEditor();
  try {
    assert.equal(editor.commands.toggleList('taskList', 'taskItem'), true);
    let itemPosition = -1;
    editor.state.doc.descendants((node, position) => {
      if (node.type.name === 'taskItem') itemPosition = position;
    });
    editor.view.dispatch(editor.state.tr.setNodeMarkup(itemPosition, undefined, { checked: true }));
    assert.equal(reopen(editor).content![0]!.content![0]!.attrs!.checked, true);
    editor.commands.setTextSelection(
      itemPosition + editor.state.doc.nodeAt(itemPosition)!.nodeSize - 2,
    );
    assert.equal(editor.commands.splitListItem('taskItem'), true);
    assert.equal(editor.state.doc.firstChild!.childCount, 2);
    assert.equal(editor.state.doc.firstChild!.lastChild!.attrs.checked, false);
    reopen(editor);
  } finally {
    editor.destroy();
  }
});

test('literal find spans adjacent marks, respects case and never crosses block boundaries', () => {
  const editor = createEditor();
  try {
    replaceEditorDocument(editor, {
      type: 'doc',
      content: [
        {
          type: 'paragraph',
          content: [
            { type: 'text', text: 'Al', marks: [{ type: 'bold' }] },
            { type: 'text', text: 'pha [x] alpha' },
          ],
        },
        { type: 'paragraph', content: [{ type: 'text', text: 'beta' }] },
      ],
    });
    assert.equal(findTextMatches(editor.state.doc, 'alpha', false).length, 2);
    assert.equal(findTextMatches(editor.state.doc, 'alpha', true).length, 1);
    assert.equal(findTextMatches(editor.state.doc, '[x]', false).length, 1);
    assert.equal(findTextMatches(editor.state.doc, 'alpha beta', false).length, 0);
    const matches = findTextMatches(editor.state.doc, 'alpha', false);
    const transaction = editor.state.tr;
    for (const match of matches.slice().reverse())
      transaction.insertText('Replaced', match.from, match.to);
    editor.view.dispatch(transaction);
    assert.equal(editor.state.doc.firstChild!.textContent, 'Replaced [x] Replaced');
    reopen(editor);
    assert.equal(editor.commands.undo(), true);
    assert.equal(editor.state.doc.firstChild!.textContent, 'Alpha [x] alpha');
  } finally {
    editor.destroy();
  }
});

test('find caps results and handles Unicode offsets without splitting text', () => {
  const editor = createEditor('😀 Città città ' + 'x '.repeat(1100));
  try {
    const matches = findTextMatches(editor.state.doc, 'città', false);
    assert.equal(matches.length, 2);
    assert.equal(editor.state.doc.textBetween(matches[0]!.from, matches[0]!.to), 'Città');
    assert.equal(findTextMatches(editor.state.doc, 'x', false).length, 1000);
    assert.equal(findTextMatches(editor.state.doc, 'x'.repeat(257), false).length, 0);
    assert.equal(countWords(editor.state.doc), 1102);
  } finally {
    editor.destroy();
  }
});

test('all localized study templates reopen with blank values and no generated clinical information', () => {
  const editor = createEditor();
  try {
    for (const locale of ['en', 'it']) {
      const dictionary = JSON.parse(
        readFileSync(new URL(`../src/resources/${locale}.json`, import.meta.url), 'utf8'),
      ) as Record<string, string>;
      for (const name of templateNames) {
        const content = buildStudyTemplate(name, (key) => dictionary[key]!);
        replaceEditorDocument(editor, { type: 'doc', content });
        reopen(editor);
        editor.state.doc.descendants((node) => {
          if (node.type.name === 'tableRow' && node.firstChild!.type.name === 'tableCell')
            assert.equal(node.lastChild!.textContent, '');
          if (node.type.name === 'taskItem') assert.equal(node.attrs.checked, false);
        });
      }
    }
  } finally {
    editor.destroy();
  }
});

test('paper settings and manual breaks persist, while zoom remains a presentation-only calculation', () => {
  const editor = createEditor();
  try {
    assert.deepEqual(getPrintLayout({}), {
      widthMm: 210,
      heightMm: 297,
      marginMm: 20,
      bodyHeightMm: 257,
    });
    const transaction = editor.state.tr
      .setDocAttribute('pageFormat', 'letter')
      .setDocAttribute('pageOrientation', 'landscape')
      .setDocAttribute('pageMarginMm', 15);
    editor.view.dispatch(transaction);
    editor.commands.insertContent({ type: 'pageBreak' });
    assert.deepEqual(getPrintLayout(editor.state.doc.attrs), {
      widthMm: 279.4,
      heightMm: 215.9,
      marginMm: 15,
      bodyHeightMm: 185.9,
    });
    const original = JSON.stringify(reopen(editor));
    for (const choice of ['50', '75', '100', '125', '150', '200'])
      assert.equal(resolvePaperZoom(279.4, 800, choice), Number(choice) / 100);
    assert.equal(resolvePaperZoom(210, 4000, 'fit'), 1);
    assert.equal(resolvePaperZoom(297, 400, 'fit'), 0.5);
    assert.equal(JSON.stringify(editor.getJSON()), original);
    assert.throws(() => resolvePaperZoom(210, 800, '300'));
  } finally {
    editor.destroy();
  }
});

test('history resets between native notes and rejected unsupported loads preserve the current document', () => {
  const editor = createEditor('Private note A');
  try {
    editor.view.dispatch(editor.state.tr.insertText(' A edit'));
    assert.equal(editor.can().undo(), true);
    replaceEditorDocument(editor, {
      type: 'doc',
      content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Note B' }] }],
    });
    assert.equal(editor.commands.undo(), false);
    assert.equal(editor.commands.redo(), false);
    assert.equal(editor.state.doc.textContent, 'Note B');
    const before = JSON.stringify(editor.getJSON());
    for (const invalid of [
      { type: 'doc', content: [{ type: 'futureBlock' }] },
      { type: 'doc', content: [{ type: 'paragraph', attrs: { futureAttribute: 1 } }] },
      { type: 'doc', attrs: { futureLayout: 1 }, content: [{ type: 'paragraph' }] },
      {
        type: 'doc',
        content: [
          {
            type: 'paragraph',
            content: [{ type: 'text', text: 'x', marks: [{ type: 'futureMark' }] }],
          },
        ],
      },
      {
        type: 'doc',
        content: [
          {
            type: 'paragraph',
            content: [
              { type: 'text', text: 'x', marks: [{ type: 'bold', attrs: { futureAttribute: 1 } }] },
            ],
          },
        ],
      },
    ]) {
      assert.throws(() => replaceEditorDocument(editor, invalid));
      assert.equal(JSON.stringify(editor.getJSON()), before);
    }
  } finally {
    editor.destroy();
  }
});

test('document guard rejects oversized UTF8 edits and unsafe formatting atomically', () => {
  let rejected = 0;
  const editor = createEditor('Preserved draft', () => rejected++);
  try {
    const original = JSON.stringify(editor.getJSON());
    editor.view.dispatch(
      editor.state.tr.insertText('界'.repeat(Math.ceil(maximumDocumentBytes / 3))),
    );
    assert.equal(rejected, 1);
    assert.equal(JSON.stringify(editor.getJSON()), original);
    editor.commands.setTextSelection({ from: 1, to: 5 });
    editor.commands.setMark('textStyle', { fontFamily: 'url(https://example.test)' });
    assert.equal(rejected, 2);
    assert.equal(JSON.stringify(editor.getJSON()), original);
    assert.throws(() =>
      validateRichDocument({
        type: 'doc',
        attrs: { pageMarginMm: -1 },
        content: [{ type: 'paragraph' }],
      }),
    );
    editor.commands.setLink({ href: 'javascript:alert(1)' });
    assert.equal(JSON.stringify(editor.getJSON()), original);
    editor.commands.setLink({ href: 'https://example.test/reference' });
    assert.equal(editor.isActive('link'), true);
    reopen(editor);
  } finally {
    editor.destroy();
  }
});

test('link and image policies remain inert, bounded and aligned with native raster restrictions', () => {
  for (const invalid of [
    'javascript:alert(1)',
    'data:text/html,x',
    'file:///C:/secret',
    'https://name:pass@example.test',
    '/relative',
    'https://example.test/with space',
  ])
    assert.equal(isSafeLink(invalid), false);
  assert.equal(isSafeLink('https://example.test/page#section'), true);
  assert.equal(isAllowedImage('https://example.test/image.png'), false);
  assert.equal(isAllowedImage('data:image/svg+xml;base64,PHN2Zz4='), false);
  const image =
    'data:image/png;base64,' + Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]).toString('base64');
  assert.equal(isAllowedImage(image), true);
  assert.equal(isAllowedImage('data:image/png;base64,AAAA'), false);
});

test('native image requests use an independent audited envelope and refuse stale or read-only sessions', () => {
  const requests = new NativeImageRequests();
  assert.equal(requests.createRequest(true), null);
  requests.connect('a'.repeat(32));
  requests.select('page-a', 'session-a');
  assert.equal(requests.createRequest(false), null);
  let value = JSON.parse(requests.createRequest(true)!);
  assert.deepEqual(value, {
    type: 'requestImage',
    channel: 'a'.repeat(32),
    pageId: 'page-a',
    sessionId: 'session-a',
    requestSequence: 1,
  });
  requests.select('page-a', 'session-a');
  value = JSON.parse(requests.createRequest(true)!);
  assert.equal(value.requestSequence, 2);
  requests.select('page-a', 'session-b');
  value = JSON.parse(requests.createRequest(true)!);
  assert.equal(value.requestSequence, 1);
  assert.equal(value.sessionId, 'session-b');
  requests.select('page-b', 'session-c');
  assert.equal(JSON.parse(requests.createRequest(true)!).requestSequence, 1);
  requests.clear();
  assert.equal(requests.createRequest(true), null);
  assert.throws(() => requests.connect('invalid'));
});

test('native loading and read-only barriers never emit synthetic document changes or clear undo', () => {
  const editor = createEditor();
  try {
    let updates = 0;
    editor.on('update', () => updates++);
    const before = JSON.stringify(editor.getJSON());
    setEditorReadOnly(editor, true);
    assert.equal(editor.isEditable, false);
    setEditorReadOnly(editor, false);
    assert.equal(editor.isEditable, true);
    assert.equal(updates, 0);
    assert.equal(JSON.stringify(editor.getJSON()), before);
    editor.view.dispatch(editor.state.tr.insertText('change'));
    assert.equal(updates, 1);
    assert.equal(editor.can().undo(), true);
    setEditorReadOnly(editor, true);
    setEditorReadOnly(editor, false);
    assert.equal(updates, 1);
    assert.equal(editor.can().undo(), true);
    replaceEditorDocument(editor, { type: 'doc', content: [{ type: 'paragraph' }] });
    assert.equal(updates, 1);
    assert.equal(editor.can().undo(), false);
  } finally {
    editor.destroy();
  }
});

test('viewing legacy JSON preserves original snapshot bytes until a real document edit persists defaults', () => {
  const editor = createEditor();
  const content = new NativeDocumentContent();
  try {
    const original =
      '{\n  "content": [{ "type": "paragraph", "content": [{"type":"text","text":"Legacy note"}] }],\n  "type": "doc"\n}';
    editor.on('update', () => content.changed(editor.getJSON()));
    replaceEditorDocument(editor, JSON.parse(original));
    content.load(original);
    setEditorReadOnly(editor, true);
    setEditorReadOnly(editor, false);
    const identity = { pageId: 'page', sessionId: 'session', sequence: 0, channel: 'a'.repeat(32) };
    const snapshot = content.snapshot(identity);
    assert.ok(snapshot.endsWith(',"content":' + original + '}'));
    assert.equal(JSON.parse(snapshot).content.attrs, undefined);
    editor.view.dispatch(editor.state.tr.insertText('A real edit '));
    assert.equal(JSON.parse(content.snapshot(identity)).content.attrs.pageFormat, 'a4');
    content.clear();
    assert.throws(() => content.snapshot(identity));
  } finally {
    editor.destroy();
  }
});

test('IT/EN resources have matching keys, placeholders and declared control labels', () => {
  const english = JSON.parse(
    readFileSync(new URL('../src/resources/en.json', import.meta.url), 'utf8'),
  ) as Record<string, string>;
  const italian = JSON.parse(
    readFileSync(new URL('../src/resources/it.json', import.meta.url), 'utf8'),
  ) as Record<string, string>;
  assert.deepEqual(Object.keys(english).sort(), Object.keys(italian).sort());
  for (const key of Object.keys(english)) {
    assert.ok(english[key]!.length);
    assert.ok(italian[key]!.length);
    assert.deepEqual(english[key]!.match(/\{\d+\}/g), italian[key]!.match(/\{\d+\}/g));
  }
  const ribbon = readFileSync(new URL('../src/ribbon.ts', import.meta.url), 'utf8');
  for (const match of ribbon.matchAll(/'((?:editor\.)[A-Za-z0-9.]+)'/g))
    assert.ok(english[match[1]!], `Missing UI resource ${match[1]}`);
  const css = readFileSync(new URL('../src/style.css', import.meta.url), 'utf8');
  assert.match(css, /data-theme='dark'/);
  assert.match(css, /\.sheet[^}]*background: #fff;/);
});

test('native image insertion acknowledges only a real guarded edit and false preserves snapshot and history', () => {
  const bytes = Buffer.alloc(262_144);
  bytes.set([137, 80, 78, 71, 13, 10, 26, 10]);
  const image = 'data:image/png;base64,' + bytes.toString('base64');
  const editor = createEditor();
  const document = new NativeDocumentContent();
  const identity = { pageId: 'page', sessionId: 'session', sequence: 0, channel: 'a'.repeat(32) };
  let updates = 0;
  editor.on('update', () => {
    updates++;
    document.changed(editor.getJSON());
  });
  try {
    document.load(JSON.stringify(editor.getJSON()));
    const original = document.snapshot(identity);
    assert.equal(insertValidatedImage(editor, image, false), false);
    assert.equal(insertValidatedImage(editor, 'https://example.test/image.png', true), false);
    assert.equal(insertValidatedImage(editor, null, true), false);
    setEditorReadOnly(editor, true);
    assert.equal(insertValidatedImage(editor, image, true), false);
    assert.equal(document.snapshot(identity), original);
    assert.equal(updates, 0);
    assert.equal(editor.can().undo(), false);
    setEditorReadOnly(editor, false);
    assert.equal(insertValidatedImage(editor, image, true), true);
    assert.equal(updates, 1);
    assert.equal(editor.state.doc.firstChild!.type.name, 'image');
    assert.equal(editor.state.doc.firstChild!.attrs.src, image);
    reopen(editor);
    editor.commands.setNodeSelection(0);
    editor.view.dispatch(closeHistory(editor.state.tr));
    const existingDepth = undoDepth(editor.state);
    const unchanged = document.snapshot(identity);
    assert.equal(insertValidatedImage(editor, image, true), false);
    assert.equal(undoDepth(editor.state), existingDepth);
    assert.equal(document.snapshot(identity), unchanged);
    assert.equal(updates, 1);
    assert.equal(editor.commands.undo(), true);
    assert.equal(editor.state.doc.textContent, 'Alpha beta');
  } finally {
    editor.destroy();
  }
  assert.equal(insertValidatedImage(editor, image, true), false);

  let rejected = 0;
  const full = createEditor('a'.repeat(maximumDocumentBytes - 500), () => rejected++);
  try {
    const content = new NativeDocumentContent();
    content.load(JSON.stringify(full.getJSON()));
    let changes = 0;
    full.on('update', () => {
      changes++;
      content.changed(full.getJSON());
    });
    const before = content.snapshot(identity);
    assert.equal(insertValidatedImage(full, image, true), false);
    assert.equal(rejected, 1);
    assert.equal(changes, 0);
    assert.equal(content.snapshot(identity), before);
    assert.equal(full.can().undo(), false);
  } finally {
    full.destroy();
  }
});
