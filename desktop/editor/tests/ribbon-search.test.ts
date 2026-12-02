import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import { Editor } from '@tiptap/core';
import type { JSONContent } from '@tiptap/core';
import { redoDepth, undoDepth } from '@tiptap/pm/history';
import { NativeDocumentContent } from '../src/native-document-content.ts';
const { createDocumentExtensions, replaceEditorDocument, setEditorReadOnly } =
  await import('../src/document-model.ts');
const { createFindNavigationTransaction, createFindReplacementTransaction } =
  await import('../src/ribbon-search.ts');

/** Exercise production schema, dispatch, history and readonly guards without mounting or imitating browser DOM. */
function createEditor(content: JSONContent, rejected: () => void = () => undefined): Editor {
  const editor = new Editor({
    element: null,
    extensions: createDocumentExtensions(rejected),
    content,
  });
  replaceEditorDocument(editor, editor.getJSON());
  return editor;
}
const paragraph = (text: string): JSONContent => ({
  type: 'doc',
  content: [{ type: 'paragraph', content: [{ type: 'text', text }] }],
});

function snapshotState(editor: Editor) {
  const buffer = new NativeDocumentContent();
  buffer.load(' \n' + JSON.stringify(editor.getJSON()) + '\n ');
  let sequence = 0;
  editor.on('update', () => {
    sequence++;
    buffer.changed(editor.getJSON());
  });
  return {
    sequence: () => sequence,
    snapshot: () =>
      buffer.snapshot({
        pageId: '12345678-1234-4321-8123-123456789abc',
        sessionId: 'a'.repeat(32),
        sequence,
        channel: 'b'.repeat(32),
      }),
  };
}

test('repeated forward and backward literal searches across Unicode marks preserve readonly JSON, native bytes and history', () => {
  const editor = createEditor({
    type: 'doc',
    content: [
      {
        type: 'paragraph',
        content: [
          { type: 'text', text: 'One ' },
          { type: 'text', text: 'α', marks: [{ type: 'bold' }] },
          { type: 'text', text: '🧪', marks: [{ type: 'italic' }] },
          { type: 'text', text: ' and α🧪' },
        ],
      },
    ],
  });
  try {
    const native = snapshotState(editor);
    setEditorReadOnly(editor, true);
    const before = native.snapshot(),
      doc = editor.state.doc;
    const undo = undoDepth(editor.state),
      redo = redoDepth(editor.state);
    for (const [direction, from] of [
      [1, 5],
      [1, 13],
      [1, 5],
      [-1, 13],
    ] as const) {
      const transaction = createFindNavigationTransaction(editor.state, 'α🧪', true, direction);
      assert.ok(transaction);
      assert.equal(transaction.docChanged, false);
      assert.equal(transaction.getMeta('addToHistory'), false);
      assert.equal(transaction.scrolledIntoView, true);
      editor.view.dispatch(transaction);
      assert.equal(editor.state.selection.from, from);
      assert.equal(
        editor.state.doc.textBetween(editor.state.selection.from, editor.state.selection.to),
        'α🧪',
      );
    }
    assert.equal(editor.state.doc, doc);
    assert.equal(native.snapshot(), before);
    assert.equal(native.sequence(), 0);
    assert.equal(undoDepth(editor.state), undo);
    assert.equal(redoDepth(editor.state), redo);
  } finally {
    editor.destroy();
  }
});

test('replace-selection first selects a literal match, then replaces exactly that range in one undoable edit', () => {
  const editor = createEditor(paragraph('First red.* and red.*.'));
  try {
    const native = snapshotState(editor),
      original = native.snapshot();
    const select = createFindReplacementTransaction(editor.state, 'red.*', true, '$& λ🧪', false);
    assert.ok(select);
    assert.equal(select.docChanged, false);
    editor.view.dispatch(select);
    assert.equal(native.snapshot(), original);
    assert.equal(native.sequence(), 0);
    assert.equal(undoDepth(editor.state), 0);
    const replace = createFindReplacementTransaction(editor.state, 'red.*', true, '$& λ🧪', false);
    assert.ok(replace);
    assert.equal(replace.docChanged, true);
    editor.view.dispatch(replace);
    assert.equal(editor.state.doc.textContent, 'First $& λ🧪 and red.*.');
    assert.equal(native.sequence(), 1);
    assert.equal(undoDepth(editor.state), 1);
    assert.equal(editor.commands.undo(), true);
    assert.equal(editor.state.doc.textContent, 'First red.* and red.*.');
    assert.equal(editor.commands.redo(), true);
    assert.equal(editor.state.doc.textContent, 'First $& λ🧪 and red.*.');
  } finally {
    editor.destroy();
  }
});

test('replace-all retains the existing 1000-match boundary and is one actual document update', () => {
  const editor = createEditor(paragraph('aa '.repeat(1002)));
  try {
    const native = snapshotState(editor);
    const transaction = createFindReplacementTransaction(editor.state, 'aa', true, 'bb', true);
    assert.ok(transaction);
    editor.view.dispatch(transaction);
    assert.equal(editor.state.doc.textContent, 'bb '.repeat(1000) + 'aa '.repeat(2));
    assert.equal(native.sequence(), 1);
    assert.equal(undoDepth(editor.state), 1);
    assert.equal(editor.commands.undo(), true);
    assert.equal(editor.state.doc.textContent, 'aa '.repeat(1002));
  } finally {
    editor.destroy();
  }
});

test('empty or absent searches do not create navigation or replacement transactions', () => {
  const editor = createEditor(paragraph('Visible note'));
  try {
    const native = snapshotState(editor),
      before = native.snapshot();
    for (const query of ['', 'missing', 'x'.repeat(257)]) {
      assert.equal(createFindNavigationTransaction(editor.state, query, false, 1), null);
      assert.equal(
        createFindReplacementTransaction(editor.state, query, false, 'replacement', true),
        null,
      );
    }
    assert.equal(native.snapshot(), before);
    assert.equal(native.sequence(), 0);
    assert.equal(undoDepth(editor.state), 0);
  } finally {
    editor.destroy();
  }
});

test('a replacement exceeding the real UTF8 guard is rejected atomically without changing selection, snapshot or history', () => {
  let rejected = 0;
  const editor = createEditor(paragraph('x '.repeat(100)), () => rejected++);
  try {
    const navigation = createFindNavigationTransaction(editor.state, 'x', true, 1)!;
    editor.view.dispatch(navigation);
    const native = snapshotState(editor),
      before = native.snapshot(),
      selection = editor.state.selection;
    const transaction = createFindReplacementTransaction(
      editor.state,
      'x',
      true,
      '界'.repeat(4096),
      true,
    );
    assert.ok(transaction);
    assert.equal(transaction.docChanged, true);
    editor.view.dispatch(transaction);
    assert.equal(rejected, 1);
    assert.equal(native.snapshot(), before);
    assert.equal(native.sequence(), 0);
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(undoDepth(editor.state), 0);
    assert.equal(editor.state.doc.textContent, 'x '.repeat(100));
  } finally {
    editor.destroy();
  }
});
