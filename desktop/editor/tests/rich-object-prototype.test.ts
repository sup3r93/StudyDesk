import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import { readFileSync } from 'node:fs';
const { Editor } = await import('@tiptap/core');
const { NodeSelection, TextSelection } = await import('@tiptap/pm/state');
const { Slice, Fragment } = await import('@tiptap/pm/model');
const { undoDepth, redoDepth } = await import('@tiptap/pm/history');
const model = await import('../src/document-model.ts');
const { getDocumentPageLayout, applyPageLayout } = await import('../src/document-page-layout.ts');
const { parseEquation, serializeEquation } = await import('../src/equation-model.ts');
const { NativeDocumentContent } = await import('../src/native-document-content.ts');
const { insertRichEquation, insertRichDrawing, insertRichTextBox, selectedRichObject } =
  await import('../src/rich-object-commands.ts');
const {
  canonicalRichPayload,
  richAggregateCost,
  richNodeText,
  readRichClipboardPayload,
  richClipboardLimits,
  richClipboardInputWithinLimit,
  hasRichClipboardMarker,
  richClipboardSliceAllowed,
  applyRichPaste,
} = await import('../src/rich-object-extensions.ts');
const layout = getDocumentPageLayout({});
const attrs = { documentFormatVersion: 3, layout };
const equation = parseEquation('x^2+sin(α)');
const drawing = {
  kind: 'rectangle',
  alignment: 'center',
  widthUm: 50000,
  heightUm: 30000,
  strokeWidthUm: 500,
  strokeColor: '#123456',
  fillColor: null,
  text: 'Literal Ω <>&',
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
const text = (value) => ({ type: 'text', text: value });
const paragraph = (value) => ({ type: 'paragraph', ...(value ? { content: [text(value)] } : {}) });
const eqNode = (value) => ({ type: 'equation', attrs: { equation: value } });
const drawingNode = (value) => ({ type: 'drawing', attrs: { drawing: value } });
const boxNode = (value, content = [paragraph()]) => ({
  type: 'textBox',
  attrs: { layout: value },
  content,
});
const document = (content, attributes = attrs) => ({
  type: 'doc',
  ...(attributes === undefined ? {} : { attrs: attributes }),
  content,
});
function editorFor(
  content = [paragraph('Before selected after')],
  attributes = undefined,
  rejected = () => {},
) {
  const editor = new Editor({
    element: null,
    extensions: model.createDocumentExtensions(rejected),
    content: { type: 'doc', ...(attributes === undefined ? {} : { attrs: attributes }), content },
  });
  try {
    model.replaceEditorDocument(editor, editor.getJSON());
    return editor;
  } catch (error) {
    editor.destroy();
    throw error;
  }
}
function nativeState(editor) {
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
      buffer.snapshot({
        pageId: '12345678-1234-4321-8123-123456789abc',
        sessionId: 'a'.repeat(32),
        sequence,
        channel: 'b'.repeat(32),
      }),
    dispose: () => editor.off('update', update),
  };
}
function unchanged(editor, action) {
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
function positions(editor, type) {
  const result = [];
  editor.state.doc.descendants((node, pos) => {
    if (node.type.name === type) result.push(pos);
  });
  return result;
}
function selectedNode(editor, type) {
  const position = positions(editor, type)[0];
  assert.notEqual(position, undefined);
  editor.view.dispatch(
    editor.state.tr.setSelection(NodeSelection.create(editor.state.doc, position)),
  );
  return position;
}
function reopen(editor) {
  const value = editor.getJSON(),
    before = JSON.stringify(value);
  assert.ok(model.readSupportedDocument(editor.schema, value));
  assert.equal(JSON.stringify(value), before);
}

test('legacy geometry and raw content remain unchanged while formats1/2 reject every new rich node', () => {
  for (const attributes of [undefined, { documentFormatVersion: 2, layout }]) {
    const editor = editorFor([paragraph('Legacy Ω')], attributes);
    try {
      const before = JSON.stringify(editor.getJSON());
      reopen(editor);
      assert.equal(JSON.stringify(editor.getJSON()), before);
      assert.equal(editor.state.doc.attrs.documentFormatVersion, attributes?.documentFormatVersion);
      for (const node of [eqNode(equation), drawingNode(drawing), boxNode(box)]) {
        const bad = { type: 'doc', ...(attributes ? { attrs: attributes } : {}), content: [node] };
        assert.throws(() => model.replaceEditorDocument(editor, bad));
        assert.equal(JSON.stringify(editor.getJSON()), before);
      }
    } finally {
      editor.destroy();
    }
  }
});

test('format3 requires exact geometry and wrappers, validates each payload and reopens without normalization', () => {
  const editor = editorFor(
    [eqNode(equation), drawingNode(drawing), boxNode(box, [paragraph('Body')])],
    attrs,
  );
  try {
    reopen(editor);
    for (const bad of [
      document([paragraph()], { documentFormatVersion: 3 }),
      document([paragraph()], { ...attrs, layout: { ...layout, future: 1 } }),
      document([{ ...eqNode(equation), attrs: { equation, future: 1 } }]),
      document([eqNode({ ...equation, expression: { kind: 'future' } })]),
      document([drawingNode({ ...drawing, widthUm: 0 })]),
    ])
      assert.throws(() => model.readSupportedDocument(editor.schema, bad));
  } finally {
    editor.destroy();
  }
});

test('all three insertions atomically promote legacy geometry, retain one accepted edit and undo back to the exact old JSON', () => {
  for (const [command, payload, type] of [
    [insertRichEquation, equation, 'equation'],
    [insertRichDrawing, drawing, 'drawing'],
    [insertRichTextBox, box, 'textBox'],
  ]) {
    const editor = editorFor([paragraph('Keep')], {
      pageFormat: 'letter',
      pageOrientation: 'landscape',
      pageMarginMm: 25,
    });
    try {
      editor.commands.setTextSelection(3);
      const before = JSON.stringify(editor.getJSON()),
        selection = editor.state.selection,
        geometry = getDocumentPageLayout(editor.state.doc.attrs),
        native = nativeState(editor);
      assert.equal(command(editor, payload), true);
      assert.equal(positions(editor, type).length, 1);
      assert.equal(editor.state.doc.attrs.documentFormatVersion, 3);
      assert.deepEqual(editor.state.doc.attrs.layout, geometry);
      assert.equal(native.sequence(), 1);
      assert.equal(undoDepth(editor.state), 1);
      reopen(editor);
      const after = JSON.stringify(editor.getJSON());
      assert.equal(editor.commands.undo(), true);
      assert.equal(JSON.stringify(editor.getJSON()), before);
      assert.ok(selection.eq(editor.state.selection));
      assert.equal(editor.commands.redo(), true);
      assert.equal(JSON.stringify(editor.getJSON()), after);
      native.dispose();
    } finally {
      editor.destroy();
    }
  }
});

test('new insertion after a selected rich node preserves the original and never silently replaces it', () => {
  const editor = editorFor([eqNode(equation), paragraph('Keep body')], attrs);
  try {
    selectedNode(editor, 'equation');
    const old = editor.state.doc.firstChild;
    assert.equal(insertRichDrawing(editor, drawing), true);
    assert.equal(editor.state.doc.firstChild, old);
    assert.equal(editor.state.doc.child(1).type.name, 'drawing');
    assert.equal(editor.state.doc.lastChild.textContent, 'Keep body');
    reopen(editor);
  } finally {
    editor.destroy();
  }
});

test('replacement requires the actual compatible node or ancestor; wrong type, readonly and unchanged payload preserve all state', () => {
  const editor = editorFor([eqNode(equation), paragraph('Keep')], attrs);
  try {
    selectedNode(editor, 'equation');
    unchanged(editor, () =>
      insertRichEquation(editor, JSON.parse(serializeEquation(equation)), true),
    );
    unchanged(editor, () => insertRichDrawing(editor, drawing, true));
    assert.equal(insertRichEquation(editor, parseEquation('y+1'), true), true);
    assert.equal(selectedRichObject(editor).payload.source, 'y+1');
    model.setEditorReadOnly(editor, true);
    unchanged(editor, () => insertRichEquation(editor, equation, true));
    assert.equal(selectedRichObject(editor).type, 'equation');
  } finally {
    editor.destroy();
  }
});

test('textBox updates preserve the complete ordinary/rich body and reject insertion over selected text or nested boxes', () => {
  const body = [
    { type: 'heading', attrs: { level: 2 }, content: [text('Keep Ω')] },
    { type: 'codeBlock', content: [text('<literal>')] },
    eqNode(equation),
    drawingNode(drawing),
    {
      type: 'table',
      content: [
        { type: 'tableRow', content: [{ type: 'tableCell', content: [paragraph('Cell')] }] },
      ],
    },
  ];
  const editor = editorFor([boxNode(box, body), paragraph('After')], attrs);
  try {
    editor.commands.setTextSelection(3);
    editor.commands.setMark('textStyle', { fontSize: 14 });
    const oldBody = editor.state.doc.firstChild.content,
      oldJSON = oldBody.toJSON(),
      selection = editor.state.selection;
    assert.equal(selectedRichObject(editor).type, 'textBox');
    assert.ok(Object.isFrozen(selectedRichObject(editor).payload));
    assert.equal(insertRichTextBox(editor, { ...box, alignment: 'right' }, true), true);
    assert.equal(editor.state.doc.firstChild.content, oldBody);
    assert.deepEqual(editor.state.doc.firstChild.content.toJSON(), oldJSON);
    assert.ok(selection.eq(editor.state.selection));
    editor.commands.setTextSelection({ from: 2, to: 5 });
    unchanged(editor, () => insertRichTextBox(editor, box));
    editor.commands.setTextSelection(3);
    unchanged(editor, () => insertRichTextBox(editor, box));
    reopen(editor);
  } finally {
    editor.destroy();
  }
});

test('text boxes recursively reject nested textBox, guided diagrams, question answers and page breaks without stripping their body', () => {
  const editor = editorFor();
  try {
    const before = JSON.stringify(editor.getJSON());
    for (const node of [
      boxNode(box),
      {
        type: 'guidedDiagram',
        attrs: {
          kind: 'process',
          elements: [{ id: 'a'.repeat(32), label: 'Keep', parentId: null }],
        },
      },
      { type: 'questionAnswer', attrs: { question: 'Keep Q', answer: 'Keep A' } },
      { type: 'pageBreak' },
    ]) {
      const nested = boxNode(box, [
        {
          type: 'studyCallout',
          attrs: { tone: 'definition' },
          content: [paragraph('Keep ordinary'), node],
        },
      ]);
      assert.throws(() => model.replaceEditorDocument(editor, document([nested])));
      assert.equal(JSON.stringify(editor.getJSON()), before);
    }
  } finally {
    editor.destroy();
  }
});

test('ordinary box content passes existing image/link/mark/style validation and unsafe values reject the whole load', () => {
  const png =
    'data:image/png;base64,' + Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]).toString('base64');
  const body = [
    {
      type: 'bulletList',
      content: [
        {
          type: 'listItem',
          content: [
            {
              type: 'paragraph',
              content: [
                {
                  ...text('Literal'),
                  marks: [
                    { type: 'noteLink', attrs: { pageId: '12345678-1234-4321-8123-123456789abc' } },
                  ],
                },
              ],
            },
          ],
        },
      ],
    },
    { type: 'image', attrs: { src: png } },
  ];
  const editor = editorFor([boxNode(box, body)], attrs);
  try {
    reopen(editor);
    assert.throws(() =>
      model.readSupportedDocument(
        editor.schema,
        document([
          boxNode(box, [{ type: 'image', attrs: { src: 'https://example.invalid/image.png' } }]),
        ]),
      ),
    );
  } finally {
    editor.destroy();
  }
});

test('aggregate10000 includes document nodes and equation AST occurrences, with exact and plus-one boundaries', () => {
  const tree = (depth) => (depth ? `\\frac{${tree(depth - 1)}}{${tree(depth - 1)}}` : '1');
  const large = parseEquation(`\\sqrt{${tree(7)}}`);
  assert.equal(richAggregateCost(eqNode(large)), 256);
  const content = [eqNode(large), ...Array.from({ length: 9742 }, () => paragraph())],
    editor = editorFor(content, attrs);
  try {
    reopen(editor);
    assert.throws(() =>
      model.readSupportedDocument(editor.schema, document([...content, paragraph()])),
    );
  } finally {
    editor.destroy();
  }
});

test('legacy notes retain their old node-count availability, while promotion and format3 reject an over-budget tree', () => {
  const content = Array.from({ length: 10000 }, () => paragraph()),
    editor = editorFor(content);
  try {
    assert.equal(editor.state.doc.childCount, 10000);
    assert.throws(() => model.readSupportedDocument(editor.schema, document(content)));
    editor.commands.setTextSelection(1);
    unchanged(editor, () => insertRichEquation(editor, equation));
    assert.equal(editor.state.doc.attrs.documentFormatVersion, undefined);
  } finally {
    editor.destroy();
  }
});

test('the existing document depth48 boundary remains independent from the separate equation depth12 limit', () => {
  const nested = (count) => {
    let node = paragraph('x');
    for (let i = 0; i < count; i++) node = { type: 'blockquote', content: [node] };
    return node;
  };
  const editor = editorFor([nested(46)], attrs);
  try {
    reopen(editor);
    assert.throws(() => model.readSupportedDocument(editor.schema, document([nested(47)])));
    assert.throws(() =>
      model.readSupportedDocument(
        editor.schema,
        document([eqNode({ ...equation, expression: { kind: 'future' } })]),
      ),
    );
  } finally {
    editor.destroy();
  }
});

test('UTF8 rejection cannot leave format3, layout, selection or history behind and keeps the existing redo branch', () => {
  let rejected = 0;
  const editor = editorFor([paragraph('x')], undefined, () => rejected++);
  try {
    const value = editor.getJSON();
    value.content[0].content[0].text += 'x'.repeat(
      model.maximumDocumentBytes - 1 - Buffer.byteLength(JSON.stringify(value), 'utf8'),
    );
    model.replaceEditorDocument(editor, value);
    editor.view.dispatch(editor.state.tr.delete(2, 3));
    editor.commands.undo();
    editor.commands.setTextSelection(2);
    unchanged(editor, () => insertRichDrawing(editor, drawing));
    assert.equal(rejected, 1);
    assert.equal(editor.state.doc.attrs.documentFormatVersion, undefined);
    assert.equal(editor.state.doc.attrs.layout, undefined);
    assert.equal(editor.commands.redo(), true);
  } finally {
    editor.destroy();
  }
});

test('clipboard payload is bounded before parsing and only accepts the exact controlled canonical representation', () => {
  for (const [type, value] of [
    ['equation', equation],
    ['drawing', drawing],
    ['textBox', box],
  ]) {
    const canonical = canonicalRichPayload(type, value),
      raw = type === 'equation' ? serializeEquation(canonical) : JSON.stringify(canonical);
    assert.deepEqual(readRichClipboardPayload(type, raw), canonical);
    assert.equal(readRichClipboardPayload(type, ' ' + raw), null);
    assert.equal(readRichClipboardPayload(type, '{'), null);
    assert.equal(readRichClipboardPayload(type, raw.replace('{', '{"future":1,')), null);
  }
  const original = JSON.parse;
  let calls = 0;
  JSON.parse = (...args) => {
    calls++;
    return original(...args);
  };
  try {
    assert.equal(
      readRichClipboardPayload('equation', 'x'.repeat(richClipboardLimits.equationBytes + 1)),
      null,
    );
    assert.equal(readRichClipboardPayload('future', '{}'), null);
    assert.equal(calls, 0);
  } finally {
    JSON.parse = original;
  }
  assert.equal(
    readRichClipboardPayload(
      'equation',
      serializeEquation(equation).replace(
        '"formatVersion":1',
        '"formatVersion":1,"formatVersion":1',
      ),
    ),
    null,
  );
});

test('invalid/future clipboard sentinels reject the whole real paste transaction instead of stripping box content', () => {
  let rejected = 0;
  const editor = editorFor([paragraph('Preserved old body')], attrs, () => rejected++);
  try {
    editor.commands.setTextSelection({ from: 1, to: 5 });
    const native = nativeState(editor),
      before = native.snapshot(),
      selection = editor.state.selection;
    for (const node of [
      editor.schema.nodes.equation.create({ equation: null }),
      editor.schema.nodes.textBox.create(
        { layout: null },
        editor.schema.nodes.paragraph.create(null, editor.schema.text('Do not strip this body')),
      ),
    ])
      editor.view.dispatch(editor.state.tr.replaceSelectionWith(node));
    assert.equal(rejected, 2);
    assert.equal(native.snapshot(), before);
    assert.equal(native.sequence(), 0);
    assert.ok(selection.eq(editor.state.selection));
    assert.equal(undoDepth(editor.state), 0);
    native.dispose();
  } finally {
    editor.destroy();
  }
});

test('generic clipboard oversize refuses HTML even if its plain-text fallback is small, before parsing or deleting old content', () => {
  assert.equal(
    richClipboardInputWithinLimit('x'.repeat(richClipboardLimits.maximumHtmlBytes), 'small'),
    true,
  );
  assert.equal(
    richClipboardInputWithinLimit('x'.repeat(richClipboardLimits.maximumHtmlBytes + 1), 'small'),
    false,
  );
  assert.equal(
    richClipboardInputWithinLimit('', 'x'.repeat(richClipboardLimits.maximumTextBytes + 1)),
    false,
  );
  assert.equal(
    richClipboardInputWithinLimit(
      '界'.repeat(Math.ceil(richClipboardLimits.maximumHtmlBytes / 3)),
      '',
    ),
    false,
  );
});

test('geometry edits retain format3 and semantic fallback text includes every equation/drawing without mutating payload', () => {
  const editor = editorFor(
    [boxNode(box, [paragraph('Body words'), eqNode(equation), drawingNode(drawing)])],
    attrs,
  );
  try {
    const before = JSON.stringify(editor.state.doc.firstChild.toJSON());
    assert.equal(applyPageLayout(editor, { ...layout, marginTopUm: 21000 }), true);
    assert.equal(editor.state.doc.attrs.documentFormatVersion, 3);
    assert.equal(JSON.stringify(editor.state.doc.firstChild.toJSON()), before);
    assert.equal(richNodeText(eqNode(equation)), '((x)^{2} + sin(α))');
    assert.equal(richNodeText(drawingNode(drawing)), drawing.text);
    assert.ok(model.countWords(editor.state.doc) > 2);
    reopen(editor);
  } finally {
    editor.destroy();
  }
});

test('owned payload copies and stale-target rejection prevent caller mutation and implicit replace on an ordinary selection', () => {
  const editor = editorFor();
  try {
    const input = { ...drawing };
    assert.equal(insertRichDrawing(editor, input), true);
    input.text = 'Mutated external';
    input.widthUm = 100000;
    const position = selectedNode(editor, 'drawing'),
      read = selectedRichObject(editor);
    assert.ok(Object.isFrozen(read.payload));
    assert.equal(read.payload.text, drawing.text);
    assert.equal(read.payload.widthUm, drawing.widthUm);
    editor.view.dispatch(
      editor.state.tr.setSelection(
        TextSelection.near(
          editor.state.doc.resolve(position + editor.state.doc.nodeAt(position).nodeSize),
        ),
      ),
    );
    unchanged(editor, () => insertRichDrawing(editor, { ...drawing, text: 'Replacement' }, true));
  } finally {
    editor.destroy();
  }
});

test('unknown wrappers/nodes, future document formats and invalid payloads preserve the selected current document', () => {
  const editor = editorFor();
  try {
    const native = nativeState(editor),
      before = native.snapshot();
    for (const bad of [
      document([paragraph('future')], { ...attrs, documentFormatVersion: 4 }),
      document([{ type: 'futureRich', attrs: {} }]),
      document([eqNode({ ...equation, source: 'mismatch' })]),
    ]) {
      assert.throws(() => model.replaceEditorDocument(editor, bad));
      assert.equal(native.snapshot(), before);
    }
    unchanged(editor, () => insertRichDrawing(editor, { ...drawing, text: '\ud800' }));
    unchanged(editor, () => insertRichTextBox(editor, { ...box, paddingUm: 50000 }));
    assert.equal(native.sequence(), 0);
    native.dispose();
  } finally {
    editor.destroy();
  }
});

test('the exact shared C# aggregate fixtures receive the same TS decisions without mutating their parsed raw facts', () => {
  const directory = new URL('./fixtures/', import.meta.url),
    editor = editorFor();
  try {
    for (const [name, accepted] of [
      ['aggregate-exact.json', true],
      ['aggregate-over.json', false],
      ['legacy-many.json', true],
    ]) {
      const parsed = JSON.parse(readFileSync(new URL(name, directory), 'utf8')),
        before = JSON.stringify(parsed);
      if (accepted) assert.ok(model.readSupportedDocument(editor.schema, parsed));
      else assert.throws(() => model.readSupportedDocument(editor.schema, parsed));
      assert.equal(JSON.stringify(parsed), before);
    }
  } finally {
    editor.destroy();
  }
});

test('reserved rich metadata cannot silently fall back to a plain Slice in code/plain-text contexts', () => {
  const editor = editorFor([paragraph('Keep')], attrs),
    richEditor = editorFor([eqNode(equation)], attrs);
  try {
    const plain = editor.state.doc.slice(1, 3).content,
      html =
        '<figure title="quoted > value" data-studydesk-rich-object="future"><pre>Keep</pre></figure>';
    assert.equal(hasRichClipboardMarker(html), true);
    assert.equal(richClipboardSliceAllowed(html, plain), false);
    assert.equal(hasRichClipboardMarker('<pre>data-studydesk-rich-object="literal"</pre>'), false);
    assert.equal(richClipboardSliceAllowed('<p>ordinary</p>', plain), true);
    assert.equal(richClipboardSliceAllowed(html, richEditor.state.doc.content), true);
    assert.equal(richClipboardSliceAllowed(html + html, richEditor.state.doc.content), false);
  } finally {
    editor.destroy();
    richEditor.destroy();
  }
});

test('valid rich paste is one explicit format3 upgrade for legacy1 and2, retaining geometry and coherent undo/redo', () => {
  for (const attributes of [
    undefined,
    {
      pageFormat: 'letter',
      pageOrientation: 'landscape',
      pageMarginMm: 25,
      documentFormatVersion: 2,
      layout: { ...layout, widthUm: 279400, heightUm: 215900 },
    },
  ]) {
    const editor = editorFor([paragraph('Before selected after')], attributes);
    try {
      editor.commands.setTextSelection({ from: 8, to: 16 });
      const before = JSON.stringify(editor.getJSON()),
        selection = editor.state.selection,
        geometry = getDocumentPageLayout(editor.state.doc.attrs),
        native = nativeState(editor),
        payload = JSON.parse(serializeEquation(equation));
      assert.equal(
        applyRichPaste(
          editor,
          new Slice(
            Fragment.from(editor.schema.nodes.equation.create({ equation: payload })),
            0,
            0,
          ),
        ),
        true,
      );
      assert.equal(editor.state.doc.attrs.documentFormatVersion, 3);
      assert.deepEqual(editor.state.doc.attrs.layout, geometry);
      assert.equal(native.sequence(), 1);
      assert.equal(undoDepth(editor.state), 1);
      payload.source = 'external mutation';
      assert.equal(
        editor.state.doc.nodeAt(positions(editor, 'equation')[0]).attrs.equation.source,
        equation.source,
      );
      reopen(editor);
      const after = JSON.stringify(editor.getJSON());
      editor.commands.undo();
      assert.equal(JSON.stringify(editor.getJSON()), before);
      assert.ok(selection.eq(editor.state.selection));
      editor.commands.redo();
      assert.equal(JSON.stringify(editor.getJSON()), after);
      native.dispose();
    } finally {
      editor.destroy();
    }
  }
});

test('rich paste refusal preserves readonly, UTF8 and disallowed textBox content without fallback writes', () => {
  let rejected = 0;
  const editor = editorFor([paragraph('x')], undefined, () => rejected++);
  try {
    const slice = new Slice(Fragment.from(editor.schema.nodes.drawing.create({ drawing })), 0, 0);
    model.setEditorReadOnly(editor, true);
    unchanged(editor, () => applyRichPaste(editor, slice));
    model.setEditorReadOnly(editor, false);
    const value = editor.getJSON();
    value.content[0].content[0].text += 'x'.repeat(
      model.maximumDocumentBytes - 1 - Buffer.byteLength(JSON.stringify(value), 'utf8'),
    );
    model.replaceEditorDocument(editor, value);
    unchanged(editor, () => applyRichPaste(editor, slice));
    assert.equal(rejected, 1);
    assert.equal(editor.state.doc.attrs.documentFormatVersion, undefined);
  } finally {
    editor.destroy();
  }
  const target = editorFor([paragraph('Preserve')]);
  try {
    const bad = target.schema.nodes.textBox.create(
      { layout: box },
      target.schema.nodes.textBox.create({ layout: box }, target.schema.nodes.paragraph.create()),
    );
    unchanged(target, () => applyRichPaste(target, new Slice(Fragment.from(bad), 0, 0)));
  } finally {
    target.destroy();
  }
});

test('open clipboard fitting cannot strip a textBox wrapper/layout while claiming success; closed boxes and inner atoms remain intact', () => {
  for (const type of ['paragraph', 'codeBlock']) {
    const editor = editorFor([{ type, content: [text('Keep')] }]);
    try {
      editor.commands.setTextSelection(2);
      const container = editor.schema.nodes.textBox.create({ layout: box }, [
        editor.schema.nodes.paragraph.create(null, editor.schema.text('New body')),
        editor.schema.nodes.equation.create({ equation }),
      ]);
      unchanged(editor, () => applyRichPaste(editor, new Slice(Fragment.from(container), 1, 1)));
      const before = JSON.stringify(editor.getJSON());
      assert.equal(applyRichPaste(editor, new Slice(Fragment.from(container), 0, 0)), true);
      assert.equal(positions(editor, 'textBox').length, 1);
      assert.equal(positions(editor, 'equation').length, 1);
      assert.equal(
        editor.state.doc.nodeAt(positions(editor, 'textBox')[0]).textContent,
        'New body',
      );
      editor.commands.undo();
      assert.equal(JSON.stringify(editor.getJSON()), before);
    } finally {
      editor.destroy();
    }
  }
  const editor = editorFor([boxNode(box, [paragraph('Keep')])], attrs);
  try {
    editor.commands.setTextSelection(3);
    assert.equal(
      applyRichPaste(
        editor,
        new Slice(Fragment.from(editor.schema.nodes.equation.create({ equation })), 0, 0),
      ),
      true,
    );
    assert.equal(positions(editor, 'textBox').length, 1);
    assert.equal(positions(editor, 'equation').length, 1);
    selectedNode(editor, 'textBox');
    const replacement = editor.schema.nodes.textBox.create(
      { layout: { ...box, alignment: 'right' } },
      editor.schema.nodes.paragraph.create(null, editor.schema.text('Explicit replacement')),
    );
    assert.equal(applyRichPaste(editor, new Slice(Fragment.from(replacement), 0, 0)), true);
    assert.equal(positions(editor, 'textBox').length, 1);
    assert.equal(positions(editor, 'equation').length, 0);
    assert.equal(
      editor.state.doc.nodeAt(positions(editor, 'textBox')[0]).attrs.layout.alignment,
      'right',
    );
  } finally {
    editor.destroy();
  }
});

test('closed textBox paste retains complete schema-equivalent ordinary body, marks and identities through real paragraph/code fitting', () => {
  const png =
    'data:image/png;base64,' + Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]).toString('base64');
  const body = [
    {
      type: 'heading',
      attrs: { level: 2, textAlign: 'center', lineHeight: 1.5 },
      content: [
        {
          type: 'text',
          text: 'Title Ω',
          marks: [
            { type: 'bold' },
            { type: 'textStyle', attrs: { fontSize: 13, color: '#123456' } },
          ],
        },
      ],
    },
    {
      type: 'paragraph',
      attrs: { textAlign: 'right', lineHeight: 2 },
      content: [
        {
          type: 'text',
          text: 'Note',
          marks: [
            { type: 'noteLink', attrs: { pageId: '12345678-1234-4321-8123-123456789abc' } },
            { type: 'italic' },
          ],
        },
        {
          type: 'text',
          text: ' External',
          marks: [
            {
              type: 'link',
              attrs: {
                href: 'https://example.invalid/path?query=literal',
                target: '_blank',
                rel: 'noopener noreferrer nofollow',
                class: null,
              },
            },
            { type: 'underline' },
          ],
        },
      ],
    },
    {
      type: 'bulletList',
      content: [
        {
          type: 'listItem',
          content: [
            paragraph('List body'),
            {
              type: 'orderedList',
              attrs: { start: 3 },
              content: [{ type: 'listItem', content: [paragraph('Nested')] }],
            },
          ],
        },
      ],
    },
    {
      type: 'table',
      content: [
        {
          type: 'tableRow',
          content: [
            { type: 'tableHeader', content: [paragraph('Header')] },
            {
              type: 'tableCell',
              attrs: { colspan: 1, rowspan: 1, colwidth: [100] },
              content: [paragraph('Cell')],
            },
          ],
        },
      ],
    },
    { type: 'codeBlock', attrs: { language: 'text' }, content: [text('<literal> & raw')] },
    { type: 'image', attrs: { src: png, alt: 'Image text', title: 'Literal title' } },
    { type: 'studyCallout', attrs: { tone: 'definition' }, content: [paragraph('Callout body')] },
    eqNode(equation),
    drawingNode(drawing),
  ];
  for (const target of ['paragraph', 'codeBlock']) {
    const editor = editorFor([{ type: target, content: [text('Keep outside')] }]);
    try {
      editor.commands.setTextSelection(3);
      const container = editor.schema.nodeFromJSON(boxNode(box, body));
      container.check();
      const expected = JSON.stringify(container.toJSON()),
        before = JSON.stringify(editor.getJSON());
      assert.equal(applyRichPaste(editor, new Slice(Fragment.from(container), 0, 0)), true);
      const pasted = editor.state.doc.nodeAt(positions(editor, 'textBox')[0]);
      assert.equal(JSON.stringify(pasted.toJSON()), expected);
      assert.ok(pasted.textContent.includes('Header'));
      assert.ok(pasted.textContent.includes('<literal> & raw'));
      reopen(editor);
      const after = JSON.stringify(editor.getJSON());
      editor.commands.undo();
      assert.equal(JSON.stringify(editor.getJSON()), before);
      editor.commands.redo();
      assert.equal(JSON.stringify(editor.getJSON()), after);
    } finally {
      editor.destroy();
    }
  }
});
