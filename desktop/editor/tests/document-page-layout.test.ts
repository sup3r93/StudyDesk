import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import { Editor } from '@tiptap/core';
import type { JSONContent } from '@tiptap/core';
import { undoDepth, redoDepth } from '@tiptap/pm/history';
import { NativeDocumentContent } from '../src/native-document-content.ts';
import {
  applyPageLayout,
  getDocumentPageLayout,
  pageLayoutPresets,
} from '../src/document-page-layout.ts';
import type { DocumentPageLayout } from '../src/document-page-layout.ts';
const {
  createDocumentExtensions,
  getPrintLayout,
  maximumDocumentBytes,
  readSupportedDocument,
  replaceEditorDocument,
  resolvePaperZoom,
  setEditorReadOnly,
  validateRichDocument,
} = await import('../src/document-model.ts');
const pageId = '12345678-1234-4321-8123-123456789abc';
const custom: DocumentPageLayout = {
  widthUm: 230_125,
  heightUm: 310_875,
  marginTopUm: 1000,
  marginRightUm: 2000,
  marginBottomUm: 3000,
  marginLeftUm: 4000,
};
const body: JSONContent[] = [
  {
    type: 'paragraph',
    content: [
      {
        type: 'text',
        text: 'Kept Ω🧪',
        marks: [{ type: 'bold' }, { type: 'noteLink', attrs: { pageId } }],
      },
    ],
  },
  { type: 'codeBlock', content: [{ type: 'text', text: '<literal>' }] },
];
function createEditor(
  attrs?: Record<string, unknown>,
  rejected: () => void = () => undefined,
): Editor {
  const editor = new Editor({
    element: null,
    extensions: createDocumentExtensions(rejected),
    content: { type: 'doc', ...(attrs === undefined ? {} : { attrs }), content: body },
  });
  replaceEditorDocument(editor, editor.getJSON());
  return editor;
}
function nativeState(editor: Editor, raw = ' \n' + JSON.stringify(editor.getJSON()) + '\n ') {
  const buffer = new NativeDocumentContent();
  buffer.load(raw);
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
function unchanged(editor: Editor, action: () => unknown): void {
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
function attributes(layout: unknown = custom): Record<string, unknown> {
  return { documentFormatVersion: 2, layout };
}
function invalidLayouts(): unknown[] {
  const values: unknown[] = [
    null,
    [],
    {},
    { ...custom, widthMm: 230.125 },
    { ...custom, other: 1 },
  ];
  for (const key of Object.keys(custom) as (keyof DocumentPageLayout)[]) {
    const missing: Partial<DocumentPageLayout> = { ...custom };
    delete missing[key];
    values.push(missing);
    for (const value of [
      null,
      undefined,
      '50000',
      NaN,
      Infinity,
      -Infinity,
      0.5,
      Number.MAX_SAFE_INTEGER + 1,
    ])
      values.push({ ...custom, [key]: value });
  }
  values.push(
    { ...custom, widthUm: 49_999 },
    { ...custom, widthUm: 600_001 },
    { ...custom, heightUm: 49_999 },
    { ...custom, heightUm: 600_001 },
    { ...custom, marginLeftUm: -1 },
    { ...custom, marginTopUm: 100_001 },
    { ...custom, widthUm: 50_000, marginLeftUm: 15_000, marginRightUm: 15_001 },
    { ...custom, heightUm: 50_000, marginTopUm: 15_000, marginBottomUm: 15_001 },
  );
  return values;
}

test('legacy defaults and Letter landscape retain their exact print result shape and values without mutation', () => {
  assert.deepEqual(getPrintLayout({}), {
    widthMm: 210,
    heightMm: 297,
    marginMm: 20,
    bodyHeightMm: 257,
  });
  const attrs = { pageFormat: 'letter', pageOrientation: 'landscape', pageMarginMm: 15 };
  const before = JSON.stringify(attrs);
  assert.deepEqual(getDocumentPageLayout(attrs), {
    widthUm: 279400,
    heightUm: 215900,
    marginTopUm: 15000,
    marginRightUm: 15000,
    marginBottomUm: 15000,
    marginLeftUm: 15000,
  });
  assert.deepEqual(getPrintLayout(attrs), {
    widthMm: 279.4,
    heightMm: 215.9,
    marginMm: 15,
    bodyHeightMm: 185.9,
  });
  assert.equal(JSON.stringify(attrs), before);
});

test('opening, querying and zooming legacy notes preserve raw snapshot bytes and omit both new defaults from serialized JSON', () => {
  const raw =
    '{\n "type":"doc", "content":[{"type":"paragraph","content":[{"type":"text","text":"Old Ω🧪"}]}]\n}';
  const editor = createEditor();
  try {
    replaceEditorDocument(editor, JSON.parse(raw));
    const native = nativeState(editor, raw),
      original = native.snapshot();
    getDocumentPageLayout(editor.state.doc.attrs);
    getPrintLayout(editor.state.doc.attrs);
    for (const choice of ['fit', '50', '100', '200']) resolvePaperZoom(210, 900, choice);
    editor.commands.setTextSelection(3);
    assert.equal(native.snapshot(), original);
    assert.equal(native.sequence(), 0);
    assert.equal(undoDepth(editor.state), 0);
    assert.equal(editor.state.doc.attrs.documentFormatVersion, undefined);
    assert.equal(editor.state.doc.attrs.layout, undefined);
    const serialized = JSON.parse(JSON.stringify(editor.getJSON()));
    assert.equal(Object.hasOwn(serialized.attrs, 'documentFormatVersion'), false);
    assert.equal(Object.hasOwn(serialized.attrs, 'layout'), false);
  } finally {
    editor.destroy();
  }
});

test('custom physical geometry uses four independent margins and a closed nonauthoritative legacy projection', () => {
  const attrs = {
    ...attributes(),
    pageFormat: 'letter',
    pageOrientation: 'landscape',
    pageMarginMm: 25,
  };
  const before = JSON.stringify(attrs);
  assert.deepEqual(getDocumentPageLayout(attrs), custom);
  assert.deepEqual(getPrintLayout(attrs), {
    widthMm: 230.125,
    heightMm: 310.875,
    marginMm: 1,
    bodyHeightMm: 306.875,
    marginTopMm: 1,
    marginRightMm: 2,
    marginBottomMm: 3,
    marginLeftMm: 4,
    bodyWidthMm: 224.125,
  });
  assert.equal(JSON.stringify(attrs), before);
});

test('physical and printable-body boundaries are inclusive and parsed integral decimal/exponent values stay valid', () => {
  for (const layout of [
    {
      widthUm: 50_000,
      heightUm: 50_000,
      marginTopUm: 15_000,
      marginRightUm: 15_000,
      marginBottomUm: 15_000,
      marginLeftUm: 15_000,
    },
    {
      widthUm: 600_000,
      heightUm: 600_000,
      marginTopUm: 100_000,
      marginRightUm: 100_000,
      marginBottomUm: 100_000,
      marginLeftUm: 100_000,
    },
    { ...custom, marginTopUm: 0, marginRightUm: 0, marginBottomUm: 0, marginLeftUm: 0 },
  ])
    assert.deepEqual(getDocumentPageLayout(attributes(layout)), layout);
  const parsed = JSON.parse(
    '{"documentFormatVersion":2.0,"layout":{"widthUm":5e4,"heightUm":50000.0,"marginTopUm":1.5e4,"marginRightUm":15000.0,"marginBottomUm":15000,"marginLeftUm":15000}}',
  );
  assert.equal(getDocumentPageLayout(parsed).widthUm, 50000);
  assert.equal(getPrintLayout(parsed).bodyHeightMm, 20);
});

test('all requested preset records are frozen physical options and satisfy the same layout validator', () => {
  assert.equal(pageLayoutPresets.length, 18);
  assert.equal(new Set(pageLayoutPresets.map((preset) => preset.key)).size, 18);
  assert.ok(Object.isFrozen(pageLayoutPresets));
  for (const preset of pageLayoutPresets) {
    assert.ok(Object.isFrozen(preset));
    assert.deepEqual(
      getDocumentPageLayout(
        attributes({ ...custom, widthUm: preset.widthUm, heightUm: preset.heightUm }),
      ),
      { ...custom, widthUm: preset.widthUm, heightUm: preset.heightUm },
    );
  }
  assert.deepEqual(
    pageLayoutPresets.find((preset) => preset.key === 'envelope10'),
    { key: 'envelope10', widthUm: 104800, heightUm: 241300 },
  );
  assert.deepEqual(
    pageLayoutPresets.find((preset) => preset.key === 'sheetC'),
    { key: 'sheetC', widthUm: 431800, heightUm: 558800 },
  );
});

test('missing, aliased, null, fractional, out-of-range and future layout metadata are rejected rather than repaired', () => {
  for (const layout of invalidLayouts())
    assert.throws(() => getDocumentPageLayout(attributes(layout)));
  for (const version of [null, 0, 1, 3, '2', 2.5, NaN, Infinity])
    assert.throws(() => getDocumentPageLayout({ documentFormatVersion: version, layout: custom }));
  for (const attrs of [
    null,
    [],
    { layout: custom },
    { layout: null },
    { pageWidth: 210 },
    { pageFormat: null },
    { pageOrientation: null },
    { pageMarginMm: null },
    { pageFormat: 'a3' },
    { pageOrientation: 'other' },
    { pageMarginMm: '20' },
    { ...attributes(), pageFormat: 'unknown' },
  ])
    assert.throws(() => getDocumentPageLayout(attrs as Record<string, unknown>));
});

test('one explicit geometry change upgrades after acceptance, preserves body/selection/marks and has coherent undo/redo', () => {
  const editor = createEditor();
  try {
    editor.commands.setTextSelection(4);
    editor.commands.setMark('textStyle', { fontSize: 14 });
    const original = JSON.stringify(editor.getJSON()),
      nodes = editor.state.doc.content.content.slice(),
      selection = editor.state.selection,
      marks = JSON.stringify(editor.state.storedMarks),
      native = nativeState(editor);
    const request = { ...custom };
    assert.equal(applyPageLayout(editor, request), true);
    assert.equal(editor.state.doc.attrs.documentFormatVersion, 2);
    assert.deepEqual(editor.state.doc.attrs.layout, custom);
    assert.ok(Object.isFrozen(editor.state.doc.attrs.layout));
    request.widthUm = 250000;
    assert.equal(editor.state.doc.attrs.layout.widthUm, custom.widthUm);
    nodes.forEach((node, index) => assert.equal(editor.state.doc.child(index), node));
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(JSON.stringify(editor.state.storedMarks), marks);
    assert.equal(native.sequence(), 1);
    assert.equal(undoDepth(editor.state), 1);
    assert.ok(readSupportedDocument(editor.schema, editor.getJSON()).eq(editor.state.doc));
    const after = JSON.stringify(editor.getJSON());
    assert.equal(editor.commands.undo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), original);
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(editor.commands.redo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), after);
  } finally {
    editor.destroy();
  }
});

test('identical geometry is a no-op in both formats and does not upgrade schema1 or clear an existing redo branch', () => {
  for (const attrs of [undefined, attributes()]) {
    const editor = createEditor(attrs);
    try {
      editor.view.dispatch(editor.state.tr.insertText('Changed '));
      editor.commands.undo();
      assert.equal(redoDepth(editor.state), 1);
      editor.commands.setTextSelection({ from: 2, to: 5 });
      const layout = getDocumentPageLayout(editor.state.doc.attrs);
      unchanged(editor, () =>
        applyPageLayout(editor, {
          marginLeftUm: layout.marginLeftUm,
          marginBottomUm: layout.marginBottomUm,
          marginRightUm: layout.marginRightUm,
          marginTopUm: layout.marginTopUm,
          heightUm: layout.heightUm,
          widthUm: layout.widthUm,
        }),
      );
      assert.equal(
        editor.state.doc.attrs.documentFormatVersion,
        attrs === undefined ? undefined : 2,
      );
    } finally {
      editor.destroy();
    }
  }
});

test('readonly and invalid explicit requests preserve snapshot bytes, selection, marks and history', () => {
  const editor = createEditor();
  try {
    editor.commands.setTextSelection({ from: 2, to: 6 });
    for (const value of invalidLayouts())
      unchanged(editor, () => applyPageLayout(editor, value as DocumentPageLayout));
    setEditorReadOnly(editor, true);
    unchanged(editor, () => applyPageLayout(editor, custom));
  } finally {
    editor.destroy();
  }
});

test('an upgrade exceeding the UTF8 bound is rejected without persisting format2 or changing a redo branch', () => {
  let rejected = 0;
  const editor = createEditor(undefined, () => rejected++);
  try {
    const content: JSONContent = {
      type: 'doc',
      content: [{ type: 'paragraph', content: [{ type: 'text', text: 'x' }] }],
    };
    replaceEditorDocument(editor, content);
    const value = editor.getJSON();
    value.content![0]!.content![0]!.text += 'x'.repeat(
      maximumDocumentBytes - 1 - Buffer.byteLength(JSON.stringify(value), 'utf8'),
    );
    replaceEditorDocument(editor, value);
    editor.view.dispatch(editor.state.tr.delete(2, 3));
    editor.commands.undo();
    editor.commands.setTextSelection({ from: 2, to: 6 });
    unchanged(editor, () => applyPageLayout(editor, custom));
    assert.equal(rejected, 1);
    assert.equal(editor.state.doc.attrs.documentFormatVersion, undefined);
    assert.equal(editor.state.doc.attrs.layout, undefined);
    assert.equal(editor.commands.redo(), true);
  } finally {
    editor.destroy();
  }
});

test('future or malformed loads leave the selected old document untouched and cannot be silently downgraded by applying geometry', () => {
  const editor = createEditor();
  try {
    const before = JSON.stringify(editor.getJSON()),
      selection = editor.state.selection,
      native = nativeState(editor),
      snapshot = native.snapshot();
    for (const attrs of [
      { documentFormatVersion: 3, layout: custom },
      { documentFormatVersion: 1 },
      { ...attributes(), future: true },
      attributes({ ...custom, css: 'width:1px' }),
    ]) {
      assert.throws(() => replaceEditorDocument(editor, { type: 'doc', attrs, content: body }));
      assert.equal(JSON.stringify(editor.getJSON()), before);
      assert.ok(selection.eq(editor.state.selection));
      assert.equal(native.snapshot(), snapshot);
      assert.equal(native.sequence(), 0);
    }
  } finally {
    editor.destroy();
  }
  const future = new Editor({
    element: null,
    extensions: createDocumentExtensions(),
    content: { type: 'doc', attrs: { documentFormatVersion: 3, layout: custom }, content: body },
  });
  try {
    unchanged(future, () => applyPageLayout(future, custom));
  } finally {
    future.destroy();
  }
});

test('the transaction guard also rejects incomplete or unknown format2 attributes from direct document-attribute commands', () => {
  let rejected = 0;
  const editor = createEditor(undefined, () => rejected++);
  try {
    const native = nativeState(editor),
      before = native.snapshot(),
      selection = editor.state.selection;
    editor.view.dispatch(editor.state.tr.setDocAttribute('documentFormatVersion', 2));
    editor.view.dispatch(
      editor.state.tr
        .setDocAttribute('documentFormatVersion', 2)
        .setDocAttribute('layout', { ...custom, unknown: 1 }),
    );
    assert.equal(rejected, 2);
    assert.equal(native.snapshot(), before);
    assert.equal(native.sequence(), 0);
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(undoDepth(editor.state), 0);
    assert.throws(() =>
      validateRichDocument({ type: 'doc', attrs: attributes(null), content: body }),
    );
  } finally {
    editor.destroy();
  }
});

test('geometry changes start their own history group after a previous content edit', () => {
  const editor = createEditor();
  try {
    editor.view.dispatch(editor.state.tr.insertText('Before '));
    const beforeLayout = JSON.stringify(editor.getJSON());
    assert.equal(applyPageLayout(editor, custom), true);
    assert.equal(undoDepth(editor.state), 2);
    assert.equal(editor.commands.undo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), beforeLayout);
    assert.equal(editor.commands.undo(), true);
    assert.equal(editor.state.doc.textContent.startsWith('Before '), false);
  } finally {
    editor.destroy();
  }
});
