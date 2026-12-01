import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import { Editor } from '@tiptap/core';
import type { JSONContent } from '@tiptap/core';
import { closeHistory, redoDepth, undoDepth } from '@tiptap/pm/history';
import { NativeDocumentContent } from '../src/native-document-content.ts';
import type { Translate } from '../src/study-templates.ts';
const {
  createDocumentExtensions,
  maximumDocumentBytes,
  readSupportedDocument,
  replaceEditorDocument,
  setEditorReadOnly,
} = await import('../src/document-model.ts');
const { createDiagram } = await import('../src/guided-diagrams.ts');
const { insertCoverPage } = await import('../src/ribbon-cover.ts');
const pageId = '12345678-1234-4321-8123-123456789abc';
const dictionaries = {
  it: {
    title: 'Titolo 🧪 <A&B>',
    subtitle: 'Sottotitolo',
    author: 'Autore',
    course: 'Corso',
    subject: 'Insegnamento',
    academicYear: 'Anno accademico',
  },
  en: {
    title: 'Title 🧪 <A&B>',
    subtitle: 'Subtitle',
    author: 'Author',
    course: 'Course',
    subject: 'Subject',
    academicYear: 'Academic year',
  },
};
const translateFor =
  (language: 'it' | 'en'): Translate =>
  (key) =>
    dictionaries[language][key.slice('editor.cover.'.length) as keyof typeof dictionaries.it];

/** Run the production document guard and history without a browser, a window or simulated DOM. */
function createEditor(content: JSONContent, rejected: () => void = () => undefined): Editor {
  const editor = new Editor({
    element: null,
    extensions: createDocumentExtensions(rejected),
    content,
  });
  replaceEditorDocument(editor, editor.getJSON());
  return editor;
}
function richBody(): JSONContent {
  return {
    type: 'doc',
    attrs: { pageFormat: 'letter', pageOrientation: 'landscape', pageMarginMm: 25 },
    content: [
      {
        type: 'paragraph',
        attrs: { textAlign: 'right', lineHeight: 2 },
        content: [
          {
            type: 'text',
            text: 'Body Ω🧪',
            marks: [
              { type: 'noteLink', attrs: { pageId } },
              { type: 'textStyle', attrs: { fontSize: 13, color: '#123456' } },
            ],
          },
        ],
      },
      {
        type: 'codeBlock',
        attrs: { language: 'text' },
        content: [{ type: 'text', text: '<literal> & preserved' }],
      },
      {
        type: 'questionAnswer',
        attrs: { question: 'Original question', answer: 'Original answer' },
      },
      { type: 'guidedDiagram', attrs: createDiagram('cycle') },
      {
        type: 'taskList',
        content: [
          {
            type: 'taskItem',
            attrs: { checked: true },
            content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Original task' }] }],
          },
        ],
      },
      {
        type: 'table',
        content: [
          {
            type: 'tableRow',
            content: [
              {
                type: 'tableCell',
                content: [
                  { type: 'paragraph', content: [{ type: 'text', text: 'Original cell' }] },
                ],
              },
            ],
          },
        ],
      },
    ],
  };
}
function nativeState(editor: Editor) {
  const buffer = new NativeDocumentContent();
  buffer.load(' \n' + JSON.stringify(editor.getJSON()) + '\n ');
  let sequence = 0;
  const update = () => {
    sequence++;
    buffer.changed(editor.getJSON());
  };
  editor.on('update', update);
  return {
    sequence: () => sequence,
    snapshot: () =>
      buffer.snapshot({ pageId, sessionId: 'a'.repeat(32), sequence, channel: 'b'.repeat(32) }),
    dispose: () => editor.off('update', update),
  };
}
function unchanged(editor: Editor, action: () => boolean): void {
  const native = nativeState(editor),
    before = native.snapshot(),
    selection = editor.state.selection;
  const marks = JSON.stringify(editor.state.storedMarks),
    undo = undoDepth(editor.state),
    redo = redoDepth(editor.state);
  try {
    assert.equal(action(), false);
    assert.equal(native.snapshot(), before);
    assert.equal(native.sequence(), 0);
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(JSON.stringify(editor.state.storedMarks), marks);
    assert.equal(undoDepth(editor.state), undo);
    assert.equal(redoDepth(editor.state), redo);
  } finally {
    native.dispose();
  }
}

test('both localized original covers prepend editable literals and preserve the complete rich body and document attributes', () => {
  for (const language of ['it', 'en'] as const) {
    for (const style of ['simple', 'academic'] as const) {
      const editor = createEditor(richBody());
      try {
        editor.commands.setTextSelection({ from: 2, to: 5 });
        const original = editor.getJSON(),
          originalNodes = editor.state.doc.content.content.slice(),
          selection = editor.state.selection,
          native = nativeState(editor);
        assert.equal(insertCoverPage(editor, style, translateFor(language)), true);
        const after = editor.getJSON(),
          pageBreak = after.content!.findIndex((node) => node.type === 'pageBreak');
        assert.ok(pageBreak > 0);
        assert.deepEqual(after.attrs, original.attrs);
        assert.deepEqual(after.content!.slice(pageBreak + 1), original.content);
        originalNodes.forEach((node, index) =>
          assert.equal(editor.state.doc.child(pageBreak + 1 + index), node),
        );
        const cover = after.content!.slice(0, pageBreak);
        assert.equal(cover[0]!.type, 'heading');
        assert.equal(cover[0]!.attrs!.level, 1);
        assert.equal(
          editor.state.doc.textBetween(editor.state.selection.from, editor.state.selection.to),
          dictionaries[language].title,
        );
        assert.equal(cover[0]!.content![0]!.text, dictionaries[language].title);
        assert.equal(cover[0]!.content![0]!.type, 'text');
        const labels = cover.flatMap((node) => (node.content ?? []).map((child) => child.text));
        assert.ok(labels.includes(dictionaries[language].subtitle));
        assert.ok(labels.includes(dictionaries[language].author));
        for (const field of ['course', 'subject', 'academicYear'] as const)
          assert.equal(labels.includes(dictionaries[language][field]), style === 'academic');
        assert.equal(native.sequence(), 1);
        assert.equal(undoDepth(editor.state), 1);
        assert.ok(readSupportedDocument(editor.schema, after).eq(editor.state.doc));
        assert.equal(editor.commands.undo(), true);
        assert.deepEqual(editor.getJSON(), original);
        assert.ok(selection.eq(editor.state.selection));
        assert.equal(editor.commands.redo(), true);
        assert.deepEqual(editor.getJSON(), after);
      } finally {
        editor.destroy();
      }
    }
  }
});

test('cover insertion starts one separate undo group without absorbing a prior body edit', () => {
  const editor = createEditor({
    type: 'doc',
    content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Body' }] }],
  });
  try {
    const original = JSON.stringify(editor.getJSON());
    editor.view.dispatch(editor.state.tr.insertText('First '));
    const edited = JSON.stringify(editor.getJSON()),
      selection = editor.state.selection;
    assert.equal(undoDepth(editor.state), 1);
    assert.equal(insertCoverPage(editor, 'simple', translateFor('en')), true);
    assert.equal(undoDepth(editor.state), 2);
    const covered = JSON.stringify(editor.getJSON());
    assert.equal(editor.commands.undo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), edited);
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(editor.commands.undo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), original);
    assert.equal(editor.commands.redo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), edited);
    assert.equal(editor.commands.redo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), covered);
  } finally {
    editor.destroy();
  }
});

test('an oversized cover is rejected atomically without changing native bytes, selection or an existing redo branch', () => {
  let rejected = 0;
  const editor = createEditor(
    { type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'x' }] }] },
    () => rejected++,
  );
  try {
    const value = editor.getJSON(),
      size = Buffer.byteLength(JSON.stringify(editor.getJSON()), 'utf8');
    value.content![0]!.content![0]!.text += 'x'.repeat(maximumDocumentBytes - 1 - size);
    replaceEditorDocument(editor, value);
    editor.view.dispatch(editor.state.tr.delete(2, 3));
    assert.equal(editor.commands.undo(), true);
    assert.equal(redoDepth(editor.state), 1);
    editor.commands.setTextSelection({ from: 2, to: 7 });
    unchanged(editor, () => insertCoverPage(editor, 'simple', translateFor('it')));
    unchanged(editor, () => insertCoverPage(editor, 'academic', translateFor('en')));
    assert.equal(rejected, 2);
    assert.equal(editor.commands.redo(), true);
  } finally {
    editor.destroy();
  }
});

test('readonly, invalid styles and malformed placeholder resources refuse insertion without touching marks or history', () => {
  const editor = createEditor(richBody());
  try {
    editor.commands.setTextSelection(3);
    editor.commands.setMark('textStyle', { fontSize: 14 });
    let translated = 0;
    const counted: Translate = (key) => {
      translated++;
      return translateFor('it')(key);
    };
    setEditorReadOnly(editor, true);
    unchanged(editor, () => insertCoverPage(editor, 'simple', counted));
    assert.equal(translated, 0);
    setEditorReadOnly(editor, false);
    unchanged(editor, () => insertCoverPage(editor, 'unknown' as 'simple', counted));
    assert.equal(translated, 0);
    for (const value of ['', ' \t', 'a'.repeat(201), 'line\nbreak', null])
      unchanged(editor, () => insertCoverPage(editor, 'academic', () => value as string));
    unchanged(editor, () =>
      insertCoverPage(editor, 'simple', () => {
        throw new Error('Unavailable resource.');
      }),
    );
  } finally {
    editor.destroy();
  }
});

test('the selected title placeholder is ordinary editable text and editing it never replaces the preserved body', () => {
  const editor = createEditor(richBody());
  try {
    const original = editor.getJSON();
    assert.equal(insertCoverPage(editor, 'academic', translateFor('it')), true);
    const covered = editor.getJSON();
    editor.view.dispatch(closeHistory(editor.state.tr.insertText('My own Ω title')));
    assert.equal(editor.state.doc.firstChild!.textContent, 'My own Ω title');
    const value = editor.getJSON(),
      split = value.content!.findIndex((node) => node.type === 'pageBreak');
    assert.deepEqual(value.content!.slice(split + 1), original.content);
    assert.equal(editor.commands.undo(), true);
    assert.deepEqual(editor.getJSON(), covered);
    assert.equal(editor.commands.undo(), true);
    assert.deepEqual(editor.getJSON(), original);
  } finally {
    editor.destroy();
  }
});
