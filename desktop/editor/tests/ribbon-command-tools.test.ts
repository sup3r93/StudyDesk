import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import { Editor } from '@tiptap/core';
import type { JSONContent } from '@tiptap/core';
import { redoDepth, undoDepth } from '@tiptap/pm/history';
import { NodeSelection } from '@tiptap/pm/state';
import { NativeDocumentContent } from '../src/native-document-content.ts';
const {
  createDocumentExtensions,
  maximumDocumentBytes,
  readSupportedDocument,
  replaceEditorDocument,
  setEditorReadOnly,
} = await import('../src/document-model.ts');
const {
  ribbonSymbols,
  insertSizedTable,
  insertRibbonSymbol,
  insertRibbonDate,
  formatRibbonDate,
  resizeRibbonFont,
} = await import('../src/ribbon-command-tools.ts');
const pageId = '12345678-1234-4321-8123-123456789abc';
const fixedDate = new Date(2026, 11, 2, 14, 5, 0);
const text = (value: string): JSONContent => ({ type: 'text', text: value });

/** Exercise production schema, guard and history only, without mounting or imitating DOM/focus. */
function createEditor(
  content: JSONContent[] = [{ type: 'paragraph', content: [text('Original note')] }],
  rejected: () => void = () => undefined,
): Editor {
  const editor = new Editor({
    element: null,
    extensions: createDocumentExtensions(rejected),
    content: { type: 'doc', content },
  });
  replaceEditorDocument(editor, editor.getJSON());
  return editor;
}
function nativeState(editor: Editor) {
  const buffer = new NativeDocumentContent();
  buffer.load(' \n' + JSON.stringify(editor.getJSON()) + '\n ');
  let sequence = 0;
  const updated = () => {
    sequence++;
    buffer.changed(editor.getJSON());
  };
  editor.on('update', updated);
  return {
    sequence: () => sequence,
    snapshot: () =>
      buffer.snapshot({ pageId, sessionId: 'a'.repeat(32), sequence, channel: 'b'.repeat(32) }),
    dispose: () => editor.off('update', updated),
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
function fullEditor(rejected: () => void): Editor {
  const editor = createEditor([{ type: 'paragraph', content: [text('x')] }], rejected);
  const value = editor.getJSON();
  const size = Buffer.byteLength(JSON.stringify(value), 'utf8');
  value.content![0]!.content![0]!.text += 'x'.repeat(maximumDocumentBytes - 1 - size);
  replaceEditorDocument(editor, value);
  assert.equal(
    Buffer.byteLength(JSON.stringify(editor.getJSON()), 'utf8'),
    maximumDocumentBytes - 1,
  );
  return editor;
}
function reopen(editor: Editor): void {
  assert.ok(readSupportedDocument(editor.schema, editor.getJSON()).eq(editor.state.doc));
}

test('chosen table dimensions include both boundaries, exact headers, one update and reversible selection', () => {
  for (const [rows, columns, header] of [
    [1, 1, false],
    [2, 4, true],
    [20, 20, true],
  ] as const) {
    const editor = createEditor([{ type: 'paragraph' }]);
    try {
      const before = JSON.stringify(editor.getJSON()),
        selection = editor.state.selection,
        native = nativeState(editor);
      assert.equal(insertSizedTable(editor, rows, columns, header), true);
      const table = editor.state.doc.firstChild!;
      assert.equal(table.type.name, 'table');
      assert.equal(table.childCount, rows);
      table.forEach((row, _offset, rowIndex) => {
        assert.equal(row.childCount, columns);
        row.forEach((cell) =>
          assert.equal(cell.type.name, header && rowIndex === 0 ? 'tableHeader' : 'tableCell'),
        );
      });
      assert.equal(native.sequence(), 1);
      assert.equal(undoDepth(editor.state), 1);
      reopen(editor);
      const after = JSON.stringify(editor.getJSON());
      assert.equal(editor.commands.undo(), true);
      assert.equal(JSON.stringify(editor.getJSON()), before);
      assert.ok(selection.eq(editor.state.selection));
      assert.equal(editor.commands.redo(), true);
      assert.equal(JSON.stringify(editor.getJSON()), after);
    } finally {
      editor.destroy();
    }
  }
});

test('table insertion over code or an internal reference is valid and undo restores every original fact', () => {
  for (const context of ['codeBlock', 'noteLink']) {
    const editor = createEditor([
      {
        type: context === 'codeBlock' ? 'codeBlock' : 'paragraph',
        content: [
          {
            ...text('Before selected after'),
            ...(context === 'noteLink' ? { marks: [{ type: 'noteLink', attrs: { pageId } }] } : {}),
          },
        ],
      },
    ]);
    try {
      editor.commands.setTextSelection({ from: 8, to: 16 });
      const before = JSON.stringify(editor.getJSON()),
        selection = editor.state.selection;
      assert.equal(insertSizedTable(editor, 2, 3, false), true);
      let tables = 0;
      editor.state.doc.descendants((node) => {
        if (node.type.name === 'table') {
          tables++;
          assert.equal(node.childCount, 2);
          assert.equal(node.firstChild!.childCount, 3);
        }
      });
      assert.equal(tables, 1);
      reopen(editor);
      assert.equal(editor.commands.undo(), true);
      assert.equal(JSON.stringify(editor.getJSON()), before);
      assert.ok(selection.eq(editor.state.selection));
    } finally {
      editor.destroy();
    }
  }
});

test('invalid table inputs and readonly commands preserve native bytes, marks, selection and history', () => {
  const editor = createEditor();
  try {
    editor.commands.setTextSelection({ from: 1, to: 5 });
    for (const invalid of [0, -1, 21, 1.5, NaN, Infinity, '2', null]) {
      unchanged(editor, () => insertSizedTable(editor, invalid as number, 2, true));
      unchanged(editor, () => insertSizedTable(editor, 2, invalid as number, false));
    }
    unchanged(editor, () => insertSizedTable(editor, 2, 2, 'false' as unknown as boolean));
    setEditorReadOnly(editor, true);
    for (const action of [
      () => insertSizedTable(editor, 2, 2, true),
      () => insertRibbonSymbol(editor, 'Ω'),
      () => insertRibbonDate(editor, 'it', true, fixedDate),
      () => resizeRibbonFont(editor, 1),
    ])
      unchanged(editor, action);
  } finally {
    editor.destroy();
  }
});

test('DocumentGuard rejects every tool atomically at the UTF8 boundary and preserves an existing redo branch', () => {
  let rejected = 0;
  const editor = fullEditor(() => rejected++);
  try {
    editor.view.dispatch(editor.state.tr.delete(2, 3));
    assert.equal(editor.commands.undo(), true);
    assert.equal(redoDepth(editor.state), 1);
    editor.commands.setTextSelection({ from: 1, to: 2 });
    for (const action of [
      () => insertSizedTable(editor, 2, 3, true),
      () => insertRibbonSymbol(editor, '∑'),
      () => insertRibbonDate(editor, 'en', true, fixedDate),
      () => resizeRibbonFont(editor, 1),
    ])
      unchanged(editor, action);
    assert.equal(rejected, 4);
    assert.equal(editor.commands.redo(), true);
    assert.equal(
      Buffer.byteLength(JSON.stringify(editor.getJSON()), 'utf8'),
      maximumDocumentBytes - 2,
    );
  } finally {
    editor.destroy();
  }
});

test('whitelisted Unicode symbols are literal text in ordinary, code and note-reference selections', () => {
  assert.ok(Object.isFrozen(ribbonSymbols));
  assert.equal(new Set(ribbonSymbols).size, ribbonSymbols.length);
  for (const context of ['paragraph', 'codeBlock', 'noteLink']) {
    const editor = createEditor([
      {
        type: context === 'codeBlock' ? 'codeBlock' : 'paragraph',
        content: [
          {
            ...text('replace'),
            ...(context === 'noteLink' ? { marks: [{ type: 'noteLink', attrs: { pageId } }] } : {}),
          },
        ],
      },
    ]);
    try {
      editor.commands.setTextSelection({ from: 1, to: 8 });
      for (const symbol of ribbonSymbols) assert.equal(insertRibbonSymbol(editor, symbol), true);
      assert.equal(editor.state.doc.textContent, ribbonSymbols.join(''));
      editor.state.doc.descendants((node) => {
        if (node.isInline) assert.equal(node.type.name, 'text');
      });
      reopen(editor);
      for (const invalid of ['', '<b>x</b>', '&alpha;', 'αβ', '\u0000', '\u200b'])
        unchanged(editor, () => insertRibbonSymbol(editor, invalid));
    } finally {
      editor.destroy();
    }
  }
});

test('replacing an identical symbol is a no-op that retains the selection and existing undo state', () => {
  const editor = createEditor([{ type: 'paragraph', content: [text('Ω')] }]);
  try {
    editor.commands.setTextSelection({ from: 1, to: 2 });
    unchanged(editor, () => insertRibbonSymbol(editor, 'Ω'));
    assert.equal(editor.commands.undo(), false);
  } finally {
    editor.destroy();
  }
});

test('Italian and English dates are local literal snapshots with optional time and real undo/redo', () => {
  for (const language of ['it', 'en'] as const) {
    for (const withTime of [false, true]) {
      const editor = createEditor([{ type: 'codeBlock', content: [text('old')] }]);
      try {
        editor.commands.setTextSelection({ from: 1, to: 4 });
        const original = JSON.stringify(editor.getJSON()),
          selection = editor.state.selection,
          instant = fixedDate.getTime(),
          native = nativeState(editor);
        assert.equal(insertRibbonDate(editor, language, withTime, fixedDate), true);
        const value = editor.state.doc.textContent;
        assert.match(value, language === 'it' ? /2 dicembre 2026/u : /December 2, 2026/u);
        assert.equal(value.includes('14:05'), withTime);
        assert.equal(fixedDate.getTime(), instant);
        assert.equal(editor.state.doc.firstChild!.type.name, 'codeBlock');
        assert.equal(editor.state.doc.firstChild!.firstChild!.type.name, 'text');
        assert.equal(native.sequence(), 1);
        const inserted = JSON.stringify(editor.getJSON());
        assert.equal(editor.commands.undo(), true);
        assert.equal(JSON.stringify(editor.getJSON()), original);
        assert.ok(selection.eq(editor.state.selection));
        assert.equal(editor.commands.redo(), true);
        assert.equal(JSON.stringify(editor.getJSON()), inserted);
      } finally {
        editor.destroy();
      }
    }
  }
});

test('invalid date inputs and identical date replacement do not manufacture edits or empty undo', () => {
  const editor = createEditor();
  try {
    editor.commands.setTextSelection({ from: 1, to: 6 });
    unchanged(editor, () => insertRibbonDate(editor, 'fr' as 'it', false, fixedDate));
    unchanged(editor, () => insertRibbonDate(editor, 'it', false, new Date(NaN)));
    unchanged(editor, () =>
      insertRibbonDate(editor, 'en', 'false' as unknown as boolean, fixedDate),
    );
    unchanged(editor, () => insertRibbonDate(editor, 'it', true, '2026-12-02' as unknown as Date));
    assert.equal(insertRibbonDate(editor, 'it', false, fixedDate), true);
    const inserted = editor.state.doc.textBetween(1, editor.state.selection.from);
    editor.commands.setTextSelection({ from: 1, to: inserted.length + 1 });
    unchanged(editor, () => insertRibbonDate(editor, 'it', false, fixedDate));
  } finally {
    editor.destroy();
  }
});

test('font steps apply independently to mixed selected runs, preserve other marks and round-trip through undo', () => {
  const editor = createEditor([
    {
      type: 'paragraph',
      content: [
        {
          ...text('a'),
          marks: [
            { type: 'bold' },
            { type: 'textStyle', attrs: { fontSize: 12, color: '#123456' } },
          ],
        },
        {
          ...text('b'),
          marks: [
            { type: 'noteLink', attrs: { pageId } },
            { type: 'textStyle', attrs: { fontSize: 20, fontFamily: 'Georgia' } },
          ],
        },
        text('c'),
        { ...text('d'), marks: [{ type: 'textStyle', attrs: { fontSize: 72 } }] },
      ],
    },
  ]);
  try {
    editor.commands.setTextSelection({ from: 1, to: 5 });
    const original = JSON.stringify(editor.getJSON()),
      selection = editor.state.selection,
      native = nativeState(editor);
    assert.equal(resizeRibbonFont(editor, 1), true);
    const runs = editor.state.doc.firstChild!.content.content;
    assert.deepEqual(
      runs.map((node) => node.marks.find((mark) => mark.type.name === 'textStyle')!.attrs.fontSize),
      [14, 24, 14, 72],
    );
    assert.equal(
      runs[0]!.marks.find((mark) => mark.type.name === 'textStyle')!.attrs.color,
      '#123456',
    );
    assert.ok(runs[0]!.marks.some((mark) => mark.type.name === 'bold'));
    assert.equal(
      runs[1]!.marks.find((mark) => mark.type.name === 'textStyle')!.attrs.fontFamily,
      'Georgia',
    );
    assert.equal(
      runs[1]!.marks.find((mark) => mark.type.name === 'noteLink')!.attrs.pageId,
      pageId,
    );
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(native.sequence(), 1);
    reopen(editor);
    const enlarged = JSON.stringify(editor.getJSON());
    assert.equal(editor.commands.undo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), original);
    assert.equal(editor.commands.redo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), enlarged);
    assert.equal(editor.commands.undo(), true);
    editor.commands.setTextSelection({ from: 1, to: 5 });
    assert.equal(resizeRibbonFont(editor, -1), true);
    assert.deepEqual(
      editor.state.doc.firstChild!.content.content.map(
        (node) => node.marks.find((mark) => mark.type.name === 'textStyle')!.attrs.fontSize,
      ),
      [11, 18, 11, 60],
    );
  } finally {
    editor.destroy();
  }
});

test('caret font resizing changes future typing marks without a save or empty undo, then actual typing uses that size', () => {
  const editor = createEditor([
    {
      type: 'paragraph',
      content: [
        {
          ...text('word'),
          marks: [
            { type: 'bold' },
            { type: 'textStyle', attrs: { fontSize: 20, color: '#123456' } },
          ],
        },
      ],
    },
  ]);
  try {
    editor.commands.setTextSelection(3);
    const native = nativeState(editor),
      before = native.snapshot(),
      selection = editor.state.selection;
    assert.equal(resizeRibbonFont(editor, 1), true);
    assert.equal(
      editor.state.storedMarks!.find((mark) => mark.type.name === 'textStyle')!.attrs.fontSize,
      24,
    );
    assert.equal(
      editor.state.storedMarks!.find((mark) => mark.type.name === 'textStyle')!.attrs.color,
      '#123456',
    );
    assert.ok(editor.state.storedMarks!.some((mark) => mark.type.name === 'bold'));
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(native.snapshot(), before);
    assert.equal(native.sequence(), 0);
    assert.equal(undoDepth(editor.state), 0);
    assert.equal(insertRibbonSymbol(editor, 'Ω'), true);
    const typed = editor.state.doc.nodeAt(3)!;
    assert.ok(typed.text!.includes('Ω'));
    assert.equal(typed.marks.find((mark) => mark.type.name === 'textStyle')!.attrs.fontSize, 24);
    assert.equal(native.sequence(), 1);
    assert.equal(undoDepth(editor.state), 1);
    assert.equal(editor.commands.undo(), true);
    assert.equal(native.sequence(), 2);
    assert.equal(editor.state.doc.textContent, 'word');
    assert.ok(selection.eq(editor.state.selection));
  } finally {
    editor.destroy();
  }
});

test('font boundaries, invalid directions and schema-forbidden selections preserve all editor state', () => {
  for (const [size, direction] of [
    [8, -1],
    [72, 1],
  ] as const) {
    const editor = createEditor([
      {
        type: 'paragraph',
        content: [{ ...text('text'), marks: [{ type: 'textStyle', attrs: { fontSize: size } }] }],
      },
    ]);
    try {
      for (const selection of [2, { from: 1, to: 5 }]) {
        editor.commands.setTextSelection(selection);
        unchanged(editor, () => resizeRibbonFont(editor, direction));
        unchanged(editor, () => resizeRibbonFont(editor, 0 as 1));
      }
    } finally {
      editor.destroy();
    }
  }
  const code = createEditor([{ type: 'codeBlock', content: [text('code')] }]);
  try {
    for (const selection of [2, { from: 1, to: 5 }]) {
      code.commands.setTextSelection(selection);
      unchanged(code, () => resizeRibbonFont(code, 1));
    }
  } finally {
    code.destroy();
  }
  const atom = createEditor([{ type: 'questionAnswer', attrs: { question: '', answer: '' } }]);
  try {
    atom.view.dispatch(atom.state.tr.setSelection(NodeSelection.create(atom.state.doc, 0)));
    unchanged(atom, () => resizeRibbonFont(atom, 1));
  } finally {
    atom.destroy();
  }
});

test('a caret typing mark at the document boundary remains stable when subsequent insertion is rejected', () => {
  let rejected = 0;
  const editor = fullEditor(() => rejected++);
  try {
    editor.commands.setTextSelection(2);
    assert.equal(resizeRibbonFont(editor, 1), true);
    assert.equal(undoDepth(editor.state), 0);
    unchanged(editor, () => insertRibbonSymbol(editor, '∑'));
    assert.equal(rejected, 1);
    assert.equal(
      editor.state.storedMarks!.find((mark) => mark.type.name === 'textStyle')!.attrs.fontSize,
      14,
    );
  } finally {
    editor.destroy();
  }
});

test('valid intermediate font sizes step to adjacent presets at the caret and in mixed selections', () => {
  for (const direction of [-1, 1] as const) {
    for (const caret of [false, true]) {
      const editor = createEditor([
        {
          type: 'paragraph',
          content: [
            {
              ...text('a'),
              marks: [{ type: 'textStyle', attrs: { fontSize: 13, color: '#123456' } }],
            },
            { ...text('b'), marks: [{ type: 'textStyle', attrs: { fontSize: 15 } }] },
          ],
        },
      ]);
      try {
        editor.commands.setTextSelection(caret ? 1 : { from: 1, to: 3 });
        const native = nativeState(editor),
          original = JSON.stringify(editor.getJSON()),
          selection = editor.state.selection;
        assert.equal(resizeRibbonFont(editor, direction), true);
        if (caret) {
          const mark = editor.state.storedMarks!.find((mark) => mark.type.name === 'textStyle')!;
          assert.equal(mark.attrs.fontSize, direction === 1 ? 14 : 12);
          assert.equal(mark.attrs.color, '#123456');
          assert.equal(native.sequence(), 0);
          assert.equal(undoDepth(editor.state), 0);
          assert.equal(JSON.stringify(editor.getJSON()), original);
          assert.equal(insertRibbonSymbol(editor, 'Ω'), true);
          assert.equal(
            editor.state.doc.firstChild!.firstChild!.marks.find(
              (mark) => mark.type.name === 'textStyle',
            )!.attrs.fontSize,
            direction === 1 ? 14 : 12,
          );
        } else {
          assert.deepEqual(
            editor.state.doc.firstChild!.content.content.map(
              (node) => node.marks.find((mark) => mark.type.name === 'textStyle')!.attrs.fontSize,
            ),
            direction === 1 ? [14, 16] : [12, 14],
          );
          assert.equal(native.sequence(), 1);
          assert.ok(selection.eq(editor.state.selection));
          assert.equal(editor.commands.undo(), true);
          assert.equal(JSON.stringify(editor.getJSON()), original);
        }
        reopen(editor);
      } finally {
        editor.destroy();
      }
    }
  }
});

test('the palette date formatter shares exactly the inserted literal and rejects malformed options without an editor', () => {
  assert.equal(formatRibbonDate('fr' as 'it', false, fixedDate), null);
  assert.equal(formatRibbonDate('it', false, new Date(NaN)), null);
  assert.equal(formatRibbonDate('en', 1 as unknown as boolean, fixedDate), null);
  for (const language of ['it', 'en'] as const) {
    for (const withTime of [false, true]) {
      const preview = formatRibbonDate(language, withTime, fixedDate);
      assert.equal(typeof preview, 'string');
      const editor = createEditor([{ type: 'paragraph' }]);
      try {
        assert.equal(insertRibbonDate(editor, language, withTime, fixedDate), true);
        assert.equal(editor.state.doc.textContent, preview);
      } finally {
        editor.destroy();
      }
    }
  }
});
