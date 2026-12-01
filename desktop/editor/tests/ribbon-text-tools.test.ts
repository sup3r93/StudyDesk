import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import { Editor } from '@tiptap/core';
import type { JSONContent } from '@tiptap/core';
import { undoDepth, redoDepth } from '@tiptap/pm/history';
import { AllSelection, NodeSelection } from '@tiptap/pm/state';
import { CellSelection } from '@tiptap/pm/tables';
import { NativeDocumentContent } from '../src/native-document-content.ts';
const {
  createDocumentExtensions,
  maximumDocumentBytes,
  readSupportedDocument,
  replaceEditorDocument,
  setEditorReadOnly,
} = await import('../src/document-model.ts');
const { changeTextCase, captureTextFormat, applyTextFormat } =
  await import('../src/ribbon-text-tools.ts');
import type { CaseMode, TextFormatSnapshot } from '../src/ribbon-text-tools.ts';
const pageId = '12345678-1234-4321-8123-123456789abc';
const href = 'https://example.invalid/target';
const t = (text: string, marks?: JSONContent['marks']): JSONContent => ({
  type: 'text',
  text,
  ...(marks ? { marks } : {}),
});
function createEditor(
  content: JSONContent[] = [{ type: 'paragraph', content: [t('Original note')] }],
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
    selection = editor.state.selection,
    marks = JSON.stringify(editor.state.storedMarks),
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
function reopen(editor: Editor): void {
  assert.ok(readSupportedDocument(editor.schema, editor.getJSON()).eq(editor.state.doc));
}
function selected(editor: Editor): string {
  return editor.state.doc.textBetween(editor.state.selection.from, editor.state.selection.to, '\n');
}
function snapshot(): TextFormatSnapshot {
  return {
    formatVersion: 1,
    marks: [
      { type: 'bold' },
      { type: 'superscript' },
      {
        type: 'textStyle',
        attrs: {
          color: '#123456',
          backgroundColor: '#fff1a8',
          fontFamily: 'Georgia',
          fontSize: 13,
        },
      },
    ],
    paragraph: { textAlign: 'center', lineHeight: 1.15 },
  };
}
function fullEditor(rejected: () => void): Editor {
  const editor = createEditor(
    [{ type: 'paragraph', content: [t('ΐ' + 'x'.repeat(30))] }],
    rejected,
  );
  const value = editor.getJSON();
  value.content![0]!.content![0]!.text += 'x'.repeat(
    maximumDocumentBytes - 1 - Buffer.byteLength(JSON.stringify(value), 'utf8'),
  );
  replaceEditorDocument(editor, value);
  return editor;
}

test('Unicode expansion retains each run and semantic identity while mapping a backward selection and undo exactly', () => {
  const editor = createEditor([
    {
      type: 'paragraph',
      attrs: { textAlign: 'right', lineHeight: 2 },
      content: [
        t('a', [{ type: 'bold' }]),
        t('ß', [{ type: 'italic' }, { type: 'noteLink', attrs: { pageId } }]),
        t('b', [
          { type: 'link', attrs: { href, target: null } },
          { type: 'textStyle', attrs: { fontSize: 13 } },
        ]),
      ],
    },
  ]);
  try {
    editor.commands.setTextSelection({ from: 4, to: 1 });
    const before = JSON.stringify(editor.getJSON()),
      selection = editor.state.selection,
      native = nativeState(editor);
    assert.equal(changeTextCase(editor, 'upper', 'it'), true);
    assert.equal(editor.state.doc.textContent, 'ASSB');
    assert.equal(editor.state.selection.anchor, 5);
    assert.equal(editor.state.selection.head, 1);
    assert.equal(selected(editor), 'ASSB');
    const runs = editor.state.doc.firstChild!.content.content;
    assert.ok(runs[0]!.marks.some((mark) => mark.type.name === 'bold'));
    assert.equal(runs[1]!.text, 'SS');
    assert.equal(
      runs[1]!.marks.find((mark) => mark.type.name === 'noteLink')!.attrs.pageId,
      pageId,
    );
    assert.equal(runs[2]!.marks.find((mark) => mark.type.name === 'link')!.attrs.href, href);
    assert.equal(runs[2]!.marks.find((mark) => mark.type.name === 'textStyle')!.attrs.fontSize, 13);
    assert.equal(editor.state.doc.firstChild!.attrs.textAlign, 'right');
    assert.equal(editor.state.doc.firstChild!.attrs.lineHeight, 2);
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
});

test('contextual Greek lowercasing and word initials span visual mark boundaries', () => {
  for (const mode of ['lower', 'title'] as const) {
    const editor = createEditor([
      { type: 'paragraph', content: [t('Ο', [{ type: 'bold' }]), t('Σ', [{ type: 'italic' }])] },
    ]);
    try {
      editor.commands.setTextSelection({ from: 1, to: 3 });
      assert.equal(changeTextCase(editor, mode, 'en'), true);
      assert.equal(editor.state.doc.textContent, mode === 'lower' ? 'ος' : 'Ος');
      assert.ok(
        editor.state.doc.firstChild!.firstChild!.marks.some((mark) => mark.type.name === 'bold'),
      );
      assert.ok(
        editor.state.doc.firstChild!.lastChild!.marks.some((mark) => mark.type.name === 'italic'),
      );
    } finally {
      editor.destroy();
    }
  }
});

test('all five explicit case modes work in Italian and English without turning each mark boundary into a new word', () => {
  const expected: Record<CaseMode, string> = {
    upper: 'CIAO MONDO. SECONDA FRASE!',
    lower: 'ciao mondo. seconda frase!',
    sentence: 'Ciao mondo. Seconda frase!',
    title: 'Ciao Mondo. Seconda Frase!',
    toggle: 'Ciao mondo. seconda FRASE!',
  };
  for (const language of ['it', 'en'] as const)
    for (const mode of Object.keys(expected) as CaseMode[]) {
      const editor = createEditor([
        {
          type: 'paragraph',
          content: [
            t('cI', [{ type: 'bold' }]),
            t('AO MONDO. SECONDA frase!', [{ type: 'italic' }]),
          ],
        },
      ]);
      try {
        editor.commands.setTextSelection({ from: 1, to: editor.state.doc.content.size - 1 });
        assert.equal(changeTextCase(editor, mode, language), true);
        assert.equal(editor.state.doc.textContent, expected[mode]);
        assert.equal(selected(editor), expected[mode]);
        reopen(editor);
      } finally {
        editor.destroy();
      }
    }
});

test('case changes only ordinary selected text, including code, and leaves atom attributes and unselected text intact', () => {
  const editor = createEditor([
    { type: 'paragraph', content: [t('outside')] },
    { type: 'codeBlock', attrs: { language: 'text' }, content: [t('aBc')] },
    {
      type: 'questionAnswer',
      attrs: { question: 'Do not change', answer: 'Not selected as ordinary text' },
    },
    { type: 'paragraph', content: [t('tail')] },
  ]);
  try {
    const codePosition = editor.state.doc.firstChild!.nodeSize;
    editor.commands.setTextSelection({ from: codePosition + 1, to: codePosition + 4 });
    assert.equal(changeTextCase(editor, 'upper', 'en'), true);
    assert.equal(editor.state.doc.child(1).textContent, 'ABC');
    assert.equal(editor.state.doc.child(1).attrs.language, 'text');
    assert.equal(editor.state.doc.firstChild!.textContent, 'outside');
    const qaPosition = codePosition + editor.state.doc.child(1).nodeSize;
    const qa = editor.state.doc.child(2).toJSON();
    editor.view.dispatch(
      editor.state.tr.setSelection(NodeSelection.create(editor.state.doc, qaPosition)),
    );
    unchanged(editor, () => changeTextCase(editor, 'upper', 'it'));
    assert.deepEqual(editor.state.doc.child(2).toJSON(), qa);
  } finally {
    editor.destroy();
  }
});

test('hard breaks and noncased Unicode stay structural while selected text expands without splitting scalars', () => {
  const editor = createEditor([
    {
      type: 'paragraph',
      content: [
        t('a🧪'),
        { type: 'hardBreak' },
        t('ßeta', [{ type: 'noteLink', attrs: { pageId } }]),
      ],
    },
  ]);
  try {
    editor.commands.setTextSelection({ from: 1, to: editor.state.doc.content.size - 1 });
    assert.equal(changeTextCase(editor, 'upper', 'en'), true);
    assert.equal(editor.state.doc.firstChild!.child(1).type.name, 'hardBreak');
    assert.equal(editor.state.doc.firstChild!.firstChild!.text, 'A🧪');
    assert.equal(editor.state.doc.firstChild!.lastChild!.text, 'SSETA');
    reopen(editor);
    editor.commands.undo();
    editor.commands.setTextSelection({ from: 3, to: 4 });
    unchanged(editor, () => changeTextCase(editor, 'upper', 'en'));
  } finally {
    editor.destroy();
  }
});

test('no selection, true no-op, invalid options and readonly preserve native bytes, marks and a redo branch', () => {
  const editor = createEditor([{ type: 'paragraph', content: [t('UPPER')] }]);
  try {
    editor.view.dispatch(editor.state.tr.insertText('a'));
    editor.commands.undo();
    assert.equal(redoDepth(editor.state), 1);
    unchanged(editor, () => changeTextCase(editor, 'upper', 'en'));
    editor.commands.setTextSelection({ from: 1, to: 6 });
    unchanged(editor, () => changeTextCase(editor, 'upper', 'en'));
    unchanged(editor, () => changeTextCase(editor, 'bad' as CaseMode, 'en'));
    unchanged(editor, () => changeTextCase(editor, 'lower', 'fr' as 'it'));
    setEditorReadOnly(editor, true);
    unchanged(editor, () => changeTextCase(editor, 'lower', 'it'));
  } finally {
    editor.destroy();
  }
});

test('case and format growth rejected by DocumentGuard never alter selection, identities, native bytes or redo history', () => {
  let rejected = 0;
  const editor = fullEditor(() => rejected++);
  try {
    editor.view.dispatch(editor.state.tr.delete(4, 5));
    editor.commands.undo();
    assert.equal(redoDepth(editor.state), 1);
    editor.commands.setTextSelection({ from: 1, to: 2 });
    unchanged(editor, () => changeTextCase(editor, 'upper', 'it'));
    unchanged(editor, () => applyTextFormat(editor, snapshot()));
    assert.equal(rejected, 2);
    assert.equal(editor.state.doc.firstChild!.textContent.startsWith('ΐ'), true);
    assert.equal(editor.commands.redo(), true);
  } finally {
    editor.destroy();
  }
});

test('capture is readonly, immutable, leading-run based and carries no text, link or note identity', () => {
  const editor = createEditor([
    {
      type: 'paragraph',
      attrs: { textAlign: 'right', lineHeight: 2 },
      content: [
        t('SecretContent', [
          { type: 'bold' },
          { type: 'link', attrs: { href: 'https://example.invalid/source', target: null } },
          { type: 'textStyle', attrs: { color: '#123456', fontSize: 13 } },
        ]),
        t('Other', [{ type: 'italic' }, { type: 'noteLink', attrs: { pageId } }]),
      ],
    },
  ]);
  try {
    editor.commands.setTextSelection({ from: 1, to: editor.state.doc.content.size - 1 });
    setEditorReadOnly(editor, true);
    const native = nativeState(editor),
      before = native.snapshot(),
      selection = editor.state.selection;
    const copied = captureTextFormat(editor)!;
    assert.ok(copied);
    assert.ok(Object.isFrozen(copied));
    assert.ok(Object.isFrozen(copied.marks));
    assert.ok(Object.isFrozen(copied.paragraph));
    assert.deepEqual(
      copied.marks.map((mark) => mark.type),
      ['bold', 'textStyle'],
    );
    assert.deepEqual(copied.paragraph, { textAlign: 'right', lineHeight: 2 });
    const encoded = JSON.stringify(copied);
    for (const secret of ['SecretContent', 'example.invalid', pageId, 'href', 'pageId', 'noteLink'])
      assert.equal(encoded.includes(secret), false);
    assert.equal(native.snapshot(), before);
    assert.equal(native.sequence(), 0);
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(undoDepth(editor.state), 0);
  } finally {
    editor.destroy();
  }
});

test('capture refuses a leading code context or atom instead of pretending their unsupported appearance was copied', () => {
  for (const content of [
    [{ type: 'codeBlock', content: [t('code')] }],
    [{ type: 'paragraph', content: [t('code', [{ type: 'code' }])] }],
  ] as JSONContent[][]) {
    const editor = createEditor(content);
    try {
      editor.commands.setTextSelection(2);
      assert.equal(captureTextFormat(editor), null);
      editor.commands.setTextSelection({ from: 1, to: 5 });
      assert.equal(captureTextFormat(editor), null);
    } finally {
      editor.destroy();
    }
  }
  const editor = createEditor([{ type: 'questionAnswer', attrs: { question: '', answer: '' } }]);
  try {
    editor.view.dispatch(editor.state.tr.setSelection(NodeSelection.create(editor.state.doc, 0)));
    assert.equal(captureTextFormat(editor), null);
  } finally {
    editor.destroy();
  }
});

test('apply replaces approved visuals and paragraph values while target link identities, text and heading level survive undo/redo', () => {
  const editor = createEditor([
    {
      type: 'heading',
      attrs: { level: 3, textAlign: 'right', lineHeight: 2 },
      content: [
        t('web', [{ type: 'link', attrs: { href, target: null } }, { type: 'italic' }]),
        t('note', [{ type: 'noteLink', attrs: { pageId } }, { type: 'subscript' }]),
      ],
    },
    { type: 'paragraph', content: [t('unselected', [{ type: 'underline' }])] },
  ]);
  try {
    editor.commands.setTextSelection({ from: 1, to: 8 });
    const before = JSON.stringify(editor.getJSON()),
      original = editor.state.selection,
      tail = editor.state.doc.lastChild,
      native = nativeState(editor);
    assert.equal(applyTextFormat(editor, snapshot()), true);
    assert.equal(editor.state.doc.textContent, 'webnoteunselected');
    const heading = editor.state.doc.firstChild!;
    assert.equal(heading.attrs.level, 3);
    assert.equal(heading.attrs.textAlign, 'center');
    assert.equal(heading.attrs.lineHeight, 1.15);
    for (const run of heading.content.content) {
      assert.ok(run.marks.some((mark) => mark.type.name === 'bold'));
      assert.ok(run.marks.some((mark) => mark.type.name === 'superscript'));
      assert.equal(
        run.marks.some((mark) => ['italic', 'subscript'].includes(mark.type.name)),
        false,
      );
      assert.equal(run.marks.find((mark) => mark.type.name === 'textStyle')!.attrs.fontSize, 13);
    }
    assert.equal(
      heading.firstChild!.marks.find((mark) => mark.type.name === 'link')!.attrs.href,
      href,
    );
    assert.equal(
      heading.lastChild!.marks.find((mark) => mark.type.name === 'noteLink')!.attrs.pageId,
      pageId,
    );
    assert.equal(editor.state.doc.lastChild, tail);
    assert.ok(original.eq(editor.state.selection));
    assert.equal(native.sequence(), 1);
    assert.equal(undoDepth(editor.state), 1);
    reopen(editor);
    const after = JSON.stringify(editor.getJSON());
    editor.commands.undo();
    assert.equal(JSON.stringify(editor.getJSON()), before);
    assert.ok(original.eq(editor.state.selection));
    editor.commands.redo();
    assert.equal(JSON.stringify(editor.getJSON()), after);
  } finally {
    editor.destroy();
  }
});

test('applying an identical captured format is a no-op and retains the native raw snapshot and redo branch', () => {
  const editor = createEditor();
  try {
    editor.view.dispatch(editor.state.tr.insertText('x'));
    editor.commands.undo();
    editor.commands.setTextSelection({ from: 1, to: 5 });
    const format = captureTextFormat(editor)!;
    unchanged(editor, () => applyTextFormat(editor, format));
    assert.equal(redoDepth(editor.state), 1);
  } finally {
    editor.destroy();
  }
});

test('caret format changes future typing without a document update or empty undo while keeping the target semantic mark', () => {
  const editor = createEditor([
    { type: 'paragraph', content: [t('word', [{ type: 'link', attrs: { href, target: null } }])] },
  ]);
  try {
    editor.commands.setTextSelection(3);
    const native = nativeState(editor),
      before = native.snapshot(),
      selection = editor.state.selection;
    const format: TextFormatSnapshot = {
      ...snapshot(),
      paragraph: { textAlign: null, lineHeight: null },
    };
    assert.equal(applyTextFormat(editor, format), true);
    assert.equal(native.snapshot(), before);
    assert.equal(native.sequence(), 0);
    assert.equal(undoDepth(editor.state), 0);
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(
      editor.state.storedMarks!.find((mark) => mark.type.name === 'link')!.attrs.href,
      href,
    );
    assert.ok(editor.state.storedMarks!.some((mark) => mark.type.name === 'bold'));
    unchanged(editor, () => applyTextFormat(editor, format));
    editor.view.dispatch(editor.state.tr.insertText('X'));
    const inserted = editor.state.doc.nodeAt(3)!;
    assert.ok(inserted.marks.some((mark) => mark.type.name === 'bold'));
    assert.equal(inserted.marks.find((mark) => mark.type.name === 'textStyle')!.attrs.fontSize, 13);
    assert.equal(inserted.marks.find((mark) => mark.type.name === 'link')!.attrs.href, href);
    assert.equal(native.sequence(), 1);
    assert.equal(undoDepth(editor.state), 1);
    editor.commands.undo();
    assert.equal(editor.state.doc.textContent, 'word');
  } finally {
    editor.destroy();
  }
});

test('caret application intentionally applies the captured paragraph values in the same actual transaction', () => {
  const editor = createEditor();
  try {
    editor.commands.setTextSelection(4);
    const native = nativeState(editor),
      original = JSON.stringify(editor.getJSON());
    assert.equal(applyTextFormat(editor, snapshot()), true);
    assert.equal(editor.state.doc.firstChild!.attrs.textAlign, 'center');
    assert.equal(editor.state.doc.firstChild!.attrs.lineHeight, 1.15);
    assert.equal(native.sequence(), 1);
    assert.equal(undoDepth(editor.state), 1);
    editor.commands.undo();
    assert.equal(JSON.stringify(editor.getJSON()), original);
  } finally {
    editor.destroy();
  }
});

test('mixed incompatible destinations reject the entire format without changing the compatible half or dropping code semantics', () => {
  for (const content of [
    [
      { type: 'paragraph', content: [t('normal')] },
      { type: 'codeBlock', content: [t('code')] },
    ],
    [{ type: 'paragraph', content: [t('normal'), t('code', [{ type: 'code' }])] }],
    [
      { type: 'paragraph', content: [t('normal')] },
      { type: 'questionAnswer', attrs: { question: 'Q', answer: 'A' } },
    ],
  ] as JSONContent[][]) {
    const editor = createEditor(content);
    try {
      editor.view.dispatch(editor.state.tr.setSelection(new AllSelection(editor.state.doc)));
      unchanged(editor, () => applyTextFormat(editor, snapshot()));
    } finally {
      editor.destroy();
    }
  }
});

test('forged snapshots reject unknown fields, semantic marks, duplicates, conflicting scripts and invalid style bounds', () => {
  const editor = createEditor();
  try {
    editor.commands.setTextSelection({ from: 1, to: 5 });
    const valid = snapshot();
    const forged: unknown[] = [
      null,
      [],
      { ...valid, formatVersion: 2 },
      { ...valid, href },
      { ...valid, paragraph: { ...valid.paragraph, level: 2 } },
      { ...valid, paragraph: { textAlign: 'float', lineHeight: 2 } },
      { ...valid, paragraph: { textAlign: null, lineHeight: 1.7 } },
      { ...valid, marks: [{ type: 'link', attrs: { href } }] },
      { ...valid, marks: [{ type: 'noteLink', attrs: { pageId } }] },
      { ...valid, marks: [{ type: 'bold', data: 'text' }] },
      { ...valid, marks: [{ type: 'bold' }, { type: 'bold' }] },
      { ...valid, marks: [{ type: 'subscript' }, { type: 'superscript' }] },
    ];
    for (const attrs of [
      { color: 'url(secret)' },
      { color: '#abcdef\n' },
      { backgroundColor: '#fff' },
      { fontFamily: 'Unknown' },
      { fontSize: 7 },
      { fontSize: 73 },
      { fontSize: 13.5 },
      { fontSize: '13' },
      { href },
    ])
      forged.push({
        ...valid,
        marks: [
          {
            type: 'textStyle',
            attrs: {
              color: null,
              backgroundColor: null,
              fontFamily: null,
              fontSize: null,
              ...attrs,
            },
          },
        ],
      });
    for (const value of forged)
      unchanged(editor, () => applyTextFormat(editor, value as TextFormatSnapshot));
    setEditorReadOnly(editor, true);
    unchanged(editor, () => applyTextFormat(editor, valid));
  } finally {
    editor.destroy();
  }
});

test('table cell selections transform only their selected cells, preserve table structure and undo their mapped selection', () => {
  const cell = (value: string): JSONContent => ({
    type: 'tableCell',
    content: [{ type: 'paragraph', content: [t(value)] }],
  });
  const editor = createEditor([
    {
      type: 'table',
      content: [
        { type: 'tableRow', content: [cell('ßa'), cell('b')] },
        { type: 'tableRow', content: [cell('leave'), cell('alone')] },
      ],
    },
  ]);
  try {
    const cells: number[] = [];
    editor.state.doc.descendants((node, pos) => {
      if (node.type.name === 'tableCell') cells.push(pos);
    });
    editor.view.dispatch(
      editor.state.tr.setSelection(
        new CellSelection(editor.state.doc.resolve(cells[0]!), editor.state.doc.resolve(cells[1]!)),
      ),
    );
    const before = JSON.stringify(editor.getJSON()),
      selection = editor.state.selection;
    assert.equal(changeTextCase(editor, 'upper', 'en'), true);
    assert.equal(editor.state.doc.firstChild!.child(0).textContent, 'SSAB');
    assert.equal(editor.state.doc.firstChild!.child(1).textContent, 'leavealone');
    assert.ok(editor.state.selection instanceof CellSelection);
    reopen(editor);
    editor.commands.undo();
    assert.equal(JSON.stringify(editor.getJSON()), before);
    assert.ok(selection.eq(editor.state.selection));
  } finally {
    editor.destroy();
  }
});

test('word initials and sentence boundaries preserve literal punctuation and apostrophes', () => {
  for (const [source, mode, language, expected] of [
    ['dON\'T STOP. "hELLO", WORLD!', 'sentence', 'en', 'Don\'t stop. "Hello", world!'],
    ["l'ACQUA E L'ARIA", 'title', 'it', "L'acqua E L'aria"],
  ] as const) {
    const editor = createEditor([{ type: 'paragraph', content: [t(source)] }]);
    try {
      editor.commands.setTextSelection({ from: 1, to: source.length + 1 });
      assert.equal(changeTextCase(editor, mode, language), true);
      assert.equal(editor.state.doc.textContent, expected);
    } finally {
      editor.destroy();
    }
  }
});

test('sentence boundaries are independent of existing case and leave decimal points and unspaced name dots intact', () => {
  const source = 'vALORE 3.14 QUI. nUOVA FRASE… aNCORA! fINE? sì\nnOME.x';
  const editor = createEditor([{ type: 'paragraph', content: [t(source)] }]);
  try {
    editor.commands.setTextSelection({ from: 1, to: source.length + 1 });
    assert.equal(changeTextCase(editor, 'sentence', 'it'), true);
    assert.equal(
      editor.state.doc.textContent,
      'Valore 3.14 qui. Nuova frase… Ancora! Fine? Sì\nNome.x',
    );
    reopen(editor);
  } finally {
    editor.destroy();
  }
});

test('caret format and captured future typing remain bounded and rollback together with a rejected paragraph change', () => {
  let rejected = 0;
  const editor = fullEditor(() => rejected++);
  try {
    editor.commands.setTextSelection(3);
    editor.commands.setMark('textStyle', { fontSize: 72, color: '#123456' });
    const captured = captureTextFormat(editor)!;
    assert.equal(captured.marks.find((mark) => mark.type === 'textStyle')!.type, 'textStyle');
    const style = captured.marks.find((mark) => mark.type === 'textStyle')!;
    if (style.type === 'textStyle') assert.equal(style.attrs.fontSize, 72);
    assert.equal(undoDepth(editor.state), 0);
    unchanged(editor, () => applyTextFormat(editor, snapshot()));
    assert.equal(rejected, 1);
    assert.equal(
      editor.state.storedMarks!.find((mark) => mark.type.name === 'textStyle')!.attrs.fontSize,
      72,
    );
  } finally {
    editor.destroy();
  }
});
