import './register-typescript.ts';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { Editor } from '@tiptap/core';
import { closeHistory, redoDepth, undoDepth } from '@tiptap/pm/history';
import { NativeDocumentContent } from '../src/native-document-content.ts';
import { buildDocumentOutline } from '../src/document-outline.ts';
const { createOutlineNavigationTransaction, outlineFocusIndex } =
  await import('../src/outline-view.ts');
const { createDocumentExtensions, replaceEditorDocument, setEditorReadOnly } =
  await import('../src/document-model.ts');

const identity = Object.freeze({
  pageId: '12345678-1234-4321-8123-123456789abc',
  sessionId: 'a'.repeat(32),
});

/** Exercise production schema, read-only guard and history without mounting view DOM or stubbing browser APIs. */
function createEditor(): Editor {
  const editor = new Editor({
    element: null,
    extensions: createDocumentExtensions(),
    content: {
      type: 'doc',
      content: [
        { type: 'paragraph', content: [{ type: 'text', text: 'Body' }] },
        {
          type: 'heading',
          attrs: { level: 2 },
          content: [{ type: 'text', text: 'Navigation target Ω' }],
        },
      ],
    },
  });
  replaceEditorDocument(editor, editor.getJSON());
  return editor;
}

test('the production navigation helper preserves read-only JSON, history, native snapshots and update counters', () => {
  const editor = createEditor();
  const content = new NativeDocumentContent();
  let sequence = 0;
  editor.on('update', () => {
    sequence++;
    content.changed(editor.getJSON());
  });
  try {
    content.load(JSON.stringify(editor.getJSON()));
    editor.view.dispatch(editor.state.tr.insertText('Real edit ', 1));
    editor.view.dispatch(closeHistory(editor.state.tr));
    setEditorReadOnly(editor, true);
    const document = editor.state.doc;
    const snapshot = buildDocumentOutline(document, identity);
    const before = content.snapshot({ ...identity, sequence, channel: 'c'.repeat(32) });
    const beforeJson = JSON.stringify(editor.getJSON());
    const beforeUndo = undoDepth(editor.state),
      beforeRedo = redoDepth(editor.state),
      beforeSequence = sequence;
    const transaction = createOutlineNavigationTransaction(
      editor.state,
      snapshot,
      snapshot.headings[0]!.position,
      { ...identity, document },
    );
    assert.ok(transaction);
    assert.equal(transaction.docChanged, false);
    assert.equal(transaction.getMeta('addToHistory'), false);
    assert.equal(transaction.scrolledIntoView, true);
    editor.view.dispatch(transaction);
    assert.equal(editor.isEditable, false);
    assert.equal(editor.state.selection.$from.parent.type.name, 'heading');
    assert.equal(editor.state.doc, document);
    assert.equal(JSON.stringify(editor.getJSON()), beforeJson);
    assert.equal(undoDepth(editor.state), beforeUndo);
    assert.equal(redoDepth(editor.state), beforeRedo);
    assert.equal(sequence, beforeSequence);
    assert.equal(content.snapshot({ ...identity, sequence, channel: 'c'.repeat(32) }), before);
  } finally {
    editor.destroy();
  }
});

test('stale document or native session never produces a navigation transaction', () => {
  const editor = createEditor();
  try {
    const snapshot = buildDocumentOutline(editor.state.doc, identity);
    const position = snapshot.headings[0]!.position;
    assert.equal(createOutlineNavigationTransaction(editor.state, snapshot, position, null), null);
    assert.equal(
      createOutlineNavigationTransaction(editor.state, snapshot, position, {
        ...identity,
        sessionId: 'b'.repeat(32),
        document: editor.state.doc,
      }),
      null,
    );
    assert.equal(
      createOutlineNavigationTransaction(editor.state, snapshot, 0, {
        ...identity,
        document: editor.state.doc,
      }),
      null,
    );
    editor.view.dispatch(editor.state.tr.insertText('Changes positions ', 1));
    assert.equal(
      createOutlineNavigationTransaction(editor.state, snapshot, position, {
        ...identity,
        document: editor.state.doc,
      }),
      null,
    );
    assert.equal(
      createOutlineNavigationTransaction(editor.state, snapshot, position, {
        ...identity,
        document: snapshot.document,
      }),
      null,
    );
  } finally {
    editor.destroy();
  }
});

test('keyboard focus traversal is bounded and leaves Enter/Space activation to native buttons', () => {
  assert.equal(outlineFocusIndex('ArrowDown', 0, 500), 1);
  assert.equal(outlineFocusIndex('ArrowDown', 499, 500), 499);
  assert.equal(outlineFocusIndex('ArrowUp', 0, 500), 0);
  assert.equal(outlineFocusIndex('ArrowUp', 10, 500), 9);
  assert.equal(outlineFocusIndex('Home', 400, 500), 0);
  assert.equal(outlineFocusIndex('End', 10, 500), 499);
  assert.equal(outlineFocusIndex('Enter', 0, 500), null);
  assert.equal(outlineFocusIndex(' ', 0, 500), null);
  for (const count of [0, -1, 501, Infinity])
    assert.equal(outlineFocusIndex('End', 0, count), null);
  assert.equal(outlineFocusIndex('ArrowDown', -1, 10), null);
});

test('outline UI resources cover both languages and print CSS removes the panel and reserved grid space', () => {
  const read = (path: string) => readFileSync(new URL(path, import.meta.url), 'utf8');
  const english = JSON.parse(read('../src/resources/en.json')) as Record<string, string>;
  const italian = JSON.parse(read('../src/resources/it.json')) as Record<string, string>;
  const view = read('../src/outline-view.ts');
  const ribbon = read('../src/ribbon.ts');
  for (const source of [view, ribbon]) {
    for (const match of source.matchAll(/'(editor\.outline\.[A-Za-z]+)'/g)) {
      const key = match[1]!;
      assert.ok(english[key], key);
      assert.ok(italian[key], key);
      assert.deepEqual(english[key]!.match(/\{\d+\}/g), italian[key]!.match(/\{\d+\}/g));
    }
  }
  assert.notEqual(english['editor.outline.untitled'], italian['editor.outline.untitled']);
  const css = read('../src/style.css');
  const print = css.slice(css.indexOf('@media print'));
  assert.match(print, /\.outline-panel,\s*\.outline-toggle,/);
  assert.match(
    print,
    /#document-workspace\s*\{[^}]*grid-template-columns: none !important;[^}]*grid-template-rows: none !important;/,
  );
  assert.match(css, /@media \(max-width: 900px\)/);
  assert.match(
    css,
    /#document-workspace\.outline-visible\s*\{[^}]*grid-template-rows: auto minmax\(0, 1fr\)/,
  );
});
