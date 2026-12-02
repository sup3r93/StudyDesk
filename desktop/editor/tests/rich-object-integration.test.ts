import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
const { Editor } = await import('@tiptap/core');
const { NodeSelection, TextSelection } = await import('@tiptap/pm/state');
const { undoDepth, redoDepth } = await import('@tiptap/pm/history');
const model = await import('../src/document-model.ts');
const { getDocumentPageLayout, applyPageLayout } = await import('../src/document-page-layout.ts');
const { parseEquation } = await import('../src/equation-model.ts');
const { NativeDocumentContent } = await import('../src/native-document-content.ts');
const { refreshStudyNodeViews, registerStudyNodeView } = await import('../src/study-node-views.ts');
const { richObjectBaselineMatches } = await import('../src/ribbon-rich-objects.ts');
const { insertRichEquation, insertRichDrawing, insertRichTextBox, selectedRichObject } =
  await import('../src/rich-object-commands.ts');
const layout = getDocumentPageLayout({});
const equation = parseEquation('sin(α)^2+cos(α)^2=1');
const drawing = {
  kind: 'arrow',
  alignment: 'center',
  widthUm: 50000,
  heightUm: 30000,
  strokeWidthUm: 500,
  strokeColor: '#123456',
  fillColor: null,
  text: 'All semantic text Ω',
};
const box = {
  alignment: 'left',
  widthUm: 80000,
  minHeightUm: 20000,
  strokeWidthUm: 500,
  strokeColor: '#123456',
  fillColor: null,
  paddingUm: 1000,
};
const paragraph = (value) => ({ type: 'paragraph', content: [{ type: 'text', text: value }] });
const content3 = {
  type: 'doc',
  attrs: { documentFormatVersion: 3, layout },
  content: [
    {
      type: 'textBox',
      attrs: { layout: box },
      content: [
        paragraph('Original body'),
        { type: 'equation', attrs: { equation } },
        { type: 'drawing', attrs: { drawing } },
      ],
    },
    paragraph('After'),
  ],
};
const identity = {
  pageId: '12345678-1234-4321-8123-123456789abc',
  sessionId: 'a'.repeat(32),
  channel: 'b'.repeat(32),
};
function session(raw) {
  const editor = new Editor({
    element: null,
    extensions: model.createDocumentExtensions(),
    content: { type: 'doc', content: [{ type: 'paragraph' }] },
  });
  const buffer = new NativeDocumentContent();
  let sequence = 0;
  model.replaceEditorDocument(editor, JSON.parse(raw));
  buffer.load(raw);
  editor.on('update', () => {
    sequence++;
    buffer.changed(editor.getJSON());
  });
  return {
    editor,
    buffer,
    sequence: () => sequence,
    snapshot: () => buffer.snapshot({ ...identity, sequence }),
    load: (next) => {
      model.replaceEditorDocument(editor, JSON.parse(next));
      buffer.load(next);
    },
  };
}
function commands(editor) {
  return {
    equation: (value, replace) => insertRichEquation(editor, value, replace),
    drawing: (value, replace) => insertRichDrawing(editor, value, replace),
    textBox: (value, replace) => insertRichTextBox(editor, value, replace),
  };
}

test('native raw snapshot stays verbatim for formats1/2/3 through readonly and registered locale/view refresh without dirty updates', () => {
  for (const value of [
    { type: 'doc', content: [paragraph('Legacy Ω')] },
    { type: 'doc', attrs: { documentFormatVersion: 2, layout }, content: [paragraph('Geometry')] },
    content3,
  ]) {
    const raw = ' \n' + JSON.stringify(value, null, 2) + '\n ',
      s = session(raw);
    let refreshes = 0;
    try {
      const before = JSON.stringify(s.editor.getJSON()),
        selection = s.editor.state.selection;
      const unregister = registerStudyNodeView(s.editor, () => refreshes++);
      model.setEditorReadOnly(s.editor, true);
      refreshStudyNodeViews(s.editor);
      model.setEditorReadOnly(s.editor, false);
      assert.equal(refreshes, 3);
      assert.equal(s.sequence(), 0);
      assert.equal(undoDepth(s.editor.state), 0);
      assert.ok(selection.eq(s.editor.state.selection));
      assert.equal(JSON.stringify(s.editor.getJSON()), before);
      assert.ok(s.snapshot().endsWith(',"content":' + raw + '}'));
      unregister();
    } finally {
      s.editor.destroy();
    }
  }
});

test('ribbon command helpers publish one snapshot/update per accepted rich edit and no success for readonly or invalid input', () => {
  const s = session(JSON.stringify({ type: 'doc', content: [paragraph('Keep')] }));
  try {
    const callbacks = commands(s.editor);
    for (const [command, payload] of [
      [callbacks.equation, equation],
      [callbacks.drawing, drawing],
      [callbacks.textBox, box],
    ]) {
      s.editor.view.dispatch(
        s.editor.state.tr.setSelection(TextSelection.atEnd(s.editor.state.doc)),
      );
      const before = s.sequence();
      assert.equal(command(payload, false), true);
      assert.equal(s.sequence(), before + 1);
      const snapshot = JSON.parse(s.snapshot());
      assert.equal(snapshot.sequence, s.sequence());
      assert.equal(snapshot.content.attrs.documentFormatVersion, 3);
      assert.deepEqual(snapshot.content.attrs.layout, layout);
    }
    assert.equal(undoDepth(s.editor.state), 3);
    const before = s.snapshot(),
      selection = s.editor.state.selection,
      depth = undoDepth(s.editor.state);
    model.setEditorReadOnly(s.editor, true);
    assert.equal(callbacks.equation(equation, false), false);
    assert.equal(callbacks.drawing({ ...drawing, text: '\ud800' }, false), false);
    assert.equal(s.snapshot(), before);
    assert.ok(selection.eq(s.editor.state.selection));
    assert.equal(undoDepth(s.editor.state), depth);
  } finally {
    s.editor.destroy();
  }
});

test('review stamp rejects selection changes, intervening edits and structurally-equal undo ABA while accepting view-only refresh', () => {
  const s = session(JSON.stringify(content3));
  try {
    const editor = s.editor;
    editor.view.dispatch(editor.state.tr.setSelection(NodeSelection.create(editor.state.doc, 1)));
    const baseline = editor.state;
    assert.equal(selectedRichObject(editor).type, 'textBox');
    model.setEditorReadOnly(editor, true);
    model.setEditorReadOnly(editor, false);
    refreshStudyNodeViews(editor);
    assert.equal(richObjectBaselineMatches(editor.state, baseline), true);
    editor.commands.setTextSelection(3);
    assert.equal(richObjectBaselineMatches(editor.state, baseline), false);
    editor.view.dispatch(editor.state.tr.setSelection(baseline.selection));
    assert.equal(richObjectBaselineMatches(editor.state, baseline), true);
    editor.view.dispatch(
      editor.state.tr.setSelection(TextSelection.atEnd(editor.state.doc)).insertText('Changed'),
    );
    assert.equal(richObjectBaselineMatches(editor.state, baseline), false);
    editor.commands.undo();
    assert.ok(editor.state.doc.eq(baseline.doc));
    assert.equal(richObjectBaselineMatches(editor.state, baseline), false);
    assert.equal(richObjectBaselineMatches(editor.state, null), false);
  } finally {
    s.editor.destroy();
  }
});

test('unsupported future or malformed rich load preserves the previous raw snapshot, history and selected object', () => {
  const raw = '\n' + JSON.stringify(content3, null, 1) + '\n',
    s = session(raw);
  try {
    const editor = s.editor;
    editor.view.dispatch(editor.state.tr.setSelection(NodeSelection.create(editor.state.doc, 0)));
    const before = s.snapshot(),
      selection = editor.state.selection;
    for (const invalid of [
      { ...content3, attrs: { ...content3.attrs, documentFormatVersion: 4 } },
      {
        ...content3,
        content: [{ type: 'equation', attrs: { equation: { ...equation, source: 'unmatched' } } }],
      },
    ]) {
      assert.throws(() => s.load(JSON.stringify(invalid)));
      assert.equal(s.snapshot(), before);
      assert.ok(selection.eq(editor.state.selection));
      assert.equal(s.sequence(), 0);
      assert.equal(undoDepth(editor.state), 0);
      assert.equal(redoDepth(editor.state), 0);
    }
  } finally {
    s.editor.destroy();
  }
});

test('format3 geometry produces exact four-margin print data and changing it retains objects/version3 with one undoable edit', () => {
  const physical = {
    ...layout,
    widthUm: 250000,
    heightUm: 350000,
    marginTopUm: 11000,
    marginRightUm: 22000,
    marginBottomUm: 33000,
    marginLeftUm: 44000,
  };
  const value = { ...content3, attrs: { documentFormatVersion: 3, layout: physical } },
    s = session(JSON.stringify(value));
  try {
    const editor = s.editor,
      before = JSON.stringify(editor.getJSON()),
      body = editor.state.doc.content;
    assert.deepEqual(model.getPrintLayout(editor.state.doc.attrs), {
      widthMm: 250,
      heightMm: 350,
      marginMm: 11,
      bodyHeightMm: 306,
      marginTopMm: 11,
      marginRightMm: 22,
      marginBottomMm: 33,
      marginLeftMm: 44,
      bodyWidthMm: 184,
    });
    assert.equal(applyPageLayout(editor, { ...physical, marginLeftUm: 45000 }), true);
    assert.equal(editor.state.doc.attrs.documentFormatVersion, 3);
    assert.equal(editor.state.doc.content, body);
    assert.equal(model.getPrintLayout(editor.state.doc.attrs).bodyWidthMm, 183);
    assert.equal(s.sequence(), 1);
    editor.commands.undo();
    assert.equal(JSON.stringify(editor.getJSON()), before);
  } finally {
    s.editor.destroy();
  }
});
