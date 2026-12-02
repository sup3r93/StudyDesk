import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import { Editor } from '@tiptap/core';
import type { JSONContent } from '@tiptap/core';
import { undoDepth, redoDepth } from '@tiptap/pm/history';
import { NativeDocumentContent } from '../src/native-document-content.ts';
const { createDocumentExtensions, replaceEditorDocument, setEditorReadOnly, maximumDocumentBytes } =
  await import('../src/document-model.ts');
const { applyRibbonLink, removeRibbonLink } = await import('../src/ribbon-link.ts');
const oldHref = 'https://example.invalid/old';
const newHref = 'https://example.invalid/new';
const noteId = '12345678-1234-4321-8123-123456789abc';

/** Use the production schema/guard and real history without mounting or imitating DOM or focus. */
function createEditor(content: JSONContent[], rejected: () => void = () => undefined): Editor {
  const editor = new Editor({
    element: null,
    extensions: createDocumentExtensions(rejected),
    content: { type: 'doc', content },
  });
  replaceEditorDocument(editor, editor.getJSON());
  return editor;
}
function ordinary(link = false): JSONContent[] {
  return [
    {
      type: 'paragraph',
      content: [
        { type: 'text', text: 'Before ' },
        {
          type: 'text',
          text: 'linked',
          ...(link ? { marks: [{ type: 'link', attrs: { href: oldHref, target: null } }] } : {}),
        },
        { type: 'text', text: ' After' },
      ],
    },
  ];
}
function track(editor: Editor) {
  const buffer = new NativeDocumentContent();
  buffer.load(' \n' + JSON.stringify(editor.getJSON()) + '\n ');
  let sequence = 0;
  editor.on('update', () => {
    sequence++;
    buffer.changed(editor.getJSON());
  });
  return {
    count: () => sequence,
    value: () =>
      buffer.snapshot({
        pageId: noteId,
        sessionId: 'a'.repeat(32),
        sequence,
        channel: 'b'.repeat(32),
      }),
  };
}
function unchanged(editor: Editor, action: () => boolean) {
  const native = track(editor),
    before = native.value(),
    selection = editor.state.selection;
  const marks = JSON.stringify(editor.state.storedMarks),
    undo = undoDepth(editor.state),
    redo = redoDepth(editor.state);
  assert.equal(action(), false);
  assert.equal(native.value(), before);
  assert.equal(native.count(), 0);
  assert.ok(selection.eq(editor.state.selection));
  assert.equal(JSON.stringify(editor.state.storedMarks), marks);
  assert.equal(undoDepth(editor.state), undo);
  assert.equal(redoDepth(editor.state), redo);
}

test('excluded internal references and code selections reject apply/remove without the old empty Undo step', () => {
  for (const context of ['noteLink', 'codeBlock']) {
    const editor = createEditor([
      {
        type: context === 'codeBlock' ? 'codeBlock' : 'paragraph',
        content: [
          {
            type: 'text',
            text: 'Selected text',
            ...(context === 'noteLink'
              ? { marks: [{ type: 'noteLink', attrs: { pageId: noteId } }] }
              : {}),
          },
        ],
      },
    ]);
    try {
      editor.commands.setTextSelection({ from: 1, to: 9 });
      unchanged(editor, () => applyRibbonLink(editor, newHref));
      unchanged(editor, () => removeRibbonLink(editor));
      assert.equal(editor.commands.undo(), false);
    } finally {
      editor.destroy();
    }
  }
});

test('simple selected text without an existing mark applies successfully and undo restores its original selection', () => {
  const editor = createEditor(ordinary());
  try {
    editor.commands.setTextSelection({ from: 8, to: 14 });
    const native = track(editor),
      before = JSON.stringify(editor.getJSON()),
      selection = editor.state.selection;
    assert.equal(applyRibbonLink(editor, newHref), true);
    assert.equal(editor.getAttributes('link').href, newHref);
    assert.equal(native.count(), 1);
    assert.equal(undoDepth(editor.state), 1);
    const after = JSON.stringify(editor.getJSON());
    assert.equal(editor.commands.undo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), before);
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(editor.commands.redo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), after);
    assert.ok(editor.state.selection.from >= 8 && editor.state.selection.to <= 14);
  } finally {
    editor.destroy();
  }
});

test('editing an existing URL from a cursor or partial selection changes the complete link and keeps undo/redo coherent', () => {
  for (const selection of [10, { from: 9, to: 12 }]) {
    const editor = createEditor(ordinary(true));
    try {
      editor.commands.setTextSelection(selection);
      const before = JSON.stringify(editor.getJSON()),
        originalSelection = editor.state.selection;
      const native = track(editor);
      assert.equal(applyRibbonLink(editor, newHref), true);
      assert.equal(editor.state.doc.textContent, 'Before linked After');
      assert.equal(editor.getAttributes('link').href, newHref);
      assert.deepEqual(
        { from: editor.state.selection.from, to: editor.state.selection.to },
        { from: 8, to: 14 },
      );
      const after = JSON.stringify(editor.getJSON());
      assert.equal(native.count(), 1);
      assert.equal(undoDepth(editor.state), 1);
      assert.equal(editor.commands.undo(), true);
      assert.equal(JSON.stringify(editor.getJSON()), before);
      assert.ok(originalSelection.eq(editor.state.selection));
      assert.equal(editor.commands.redo(), true);
      assert.equal(JSON.stringify(editor.getJSON()), after);
      assert.equal(editor.getAttributes('link').href, newHref);
    } finally {
      editor.destroy();
    }
  }
});

test('removing an existing URL is undoable, while repeated removal does not create an empty history event', () => {
  const editor = createEditor(ordinary(true));
  try {
    editor.commands.setTextSelection(10);
    const native = track(editor),
      before = JSON.stringify(editor.getJSON()),
      selection = editor.state.selection;
    assert.equal(removeRibbonLink(editor), true);
    assert.equal(editor.state.doc.textContent, 'Before linked After');
    assert.equal(editor.isActive('link'), false);
    assert.equal(native.count(), 1);
    const after = JSON.stringify(editor.getJSON());
    unchanged(editor, () => removeRibbonLink(editor));
    assert.equal(undoDepth(editor.state), 1);
    assert.equal(editor.commands.undo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), before);
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(editor.commands.redo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), after);
  } finally {
    editor.destroy();
  }
});

test('readonly and existing invalid-URI rules refuse changes without touching selection, native sequence or history', () => {
  const editor = createEditor(ordinary(true));
  try {
    editor.commands.setTextSelection(10);
    setEditorReadOnly(editor, true);
    unchanged(editor, () => applyRibbonLink(editor, newHref));
    unchanged(editor, () => removeRibbonLink(editor));
    setEditorReadOnly(editor, false);
    for (const uri of [
      'javascript:alert(1)',
      'https://user:password@example.invalid',
      '/relative',
      'https://example.invalid/has space',
    ])
      unchanged(editor, () => applyRibbonLink(editor, uri));
  } finally {
    editor.destroy();
  }
});

test('a valid long URL rejected by DocumentGuard is not acknowledged despite successful can/run semantics', () => {
  let rejected = 0;
  const editor = createEditor(
    [
      {
        type: 'paragraph',
        content: [{ type: 'text', text: 'a'.repeat(maximumDocumentBytes - 500) }],
      },
    ],
    () => rejected++,
  );
  try {
    editor.commands.setTextSelection({ from: 1, to: 2 });
    const url = 'https://example.invalid/' + 'a'.repeat(1870);
    assert.ok(url.length < 2048);
    const before = JSON.stringify(editor.getJSON()),
      selection = editor.state.selection;
    assert.equal(
      editor.can().chain().extendMarkRange('link').setLink({ href: url, target: null }).run(),
      true,
    );
    assert.equal(JSON.stringify(editor.getJSON()), before);
    assert.ok(selection.eq(editor.state.selection));
    unchanged(editor, () => applyRibbonLink(editor, url));
    assert.equal(rejected, 1);
    assert.equal(editor.commands.undo(), false);
  } finally {
    editor.destroy();
  }
});

test('an identical existing URL is a valid no-op without manufacturing a save or Undo entry', () => {
  const editor = createEditor(ordinary(true));
  try {
    editor.commands.setTextSelection({ from: 8, to: 14 });
    const native = track(editor),
      before = native.value();
    assert.equal(applyRibbonLink(editor, oldHref), true);
    assert.equal(native.value(), before);
    assert.equal(native.count(), 0);
    assert.equal(undoDepth(editor.state), 0);
  } finally {
    editor.destroy();
  }
});

test('collapsed-cursor future typing marks retain the existing apply/remove behavior without saving a synthetic edit', () => {
  const editor = createEditor(ordinary());
  try {
    editor.commands.setTextSelection(4);
    const native = track(editor),
      before = native.value();
    assert.equal(applyRibbonLink(editor, newHref), true);
    assert.equal(
      editor.state.storedMarks?.find((mark) => mark.type.name === 'link')?.attrs.href,
      newHref,
    );
    assert.equal(removeRibbonLink(editor), true);
    assert.ok(!editor.state.storedMarks?.some((mark) => mark.type.name === 'link'));
    assert.equal(native.value(), before);
    assert.equal(native.count(), 0);
    assert.equal(undoDepth(editor.state), 0);
  } finally {
    editor.destroy();
  }
});
