import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import { Editor } from '@tiptap/core';
import type { JSONContent } from '@tiptap/core';
import { Node as ProseMirrorNode } from '@tiptap/pm/model';
import { TextSelection } from '@tiptap/pm/state';
import { closeHistory, redoDepth, undoDepth } from '@tiptap/pm/history';
import { NativeDocumentContent } from '../src/native-document-content.ts';
import {
  buildDocumentOutline,
  DocumentOutlineError,
  maximumOutlineHeadings,
  maximumOutlineLabelScalars,
  maximumOutlineVisitedNodes,
  validateOutlineTarget,
} from '../src/document-outline.ts';
const { createDocumentExtensions, readSupportedDocument, replaceEditorDocument } =
  await import('../src/document-model.ts');

const identity = Object.freeze({
  pageId: '12345678-1234-4321-8123-123456789abc',
  sessionId: 'a'.repeat(32),
});

/** Use the real production schema and plugins without mounting a DOM or starting a browser. */
function editorWith(content: JSONContent[] = [{ type: 'paragraph' }]): Editor {
  const editor = new Editor({
    element: null,
    extensions: createDocumentExtensions(),
    content: { type: 'doc', content },
  });
  replaceEditorDocument(editor, editor.getJSON());
  return editor;
}

function heading(level: number, text?: string): JSONContent {
  return {
    type: 'heading',
    attrs: { level },
    ...(text === undefined ? {} : { content: [{ type: 'text', text }] }),
  };
}

function current(document: ProseMirrorNode) {
  return { ...identity, document };
}

test('empty notes and empty headings retain real positions without manufactured labels or ancestors', () => {
  const editor = editorWith();
  try {
    const empty = buildDocumentOutline(editor.state.doc, identity);
    assert.deepEqual(empty.headings, []);
    assert.equal(empty.limited, false);
    assert.equal(validateOutlineTarget(empty, 0, current(editor.state.doc)), null);
    replaceEditorDocument(editor, { type: 'doc', content: [heading(3)] });
    const outline = buildDocumentOutline(editor.state.doc, identity);
    assert.deepEqual(outline.headings, [
      { position: 0, level: 3, label: '', labelTruncated: false, parentPosition: null, depth: 0 },
    ]);
    const target = validateOutlineTarget(outline, 0, current(editor.state.doc));
    assert.deepEqual(target, { headingPosition: 0, selectionPosition: 1, level: 3 });
    assert.equal(editor.state.doc.resolve(target!.selectionPosition).parent.type.name, 'heading');
  } finally {
    editor.destroy();
  }
});

test('actual nested heading offsets and skipped-level hierarchy match the real ProseMirror document', () => {
  const editor = editorWith([
    heading(1, 'Root'),
    { type: 'blockquote', content: [heading(3, 'Nested third level')] },
    heading(2, 'Sibling second level'),
    {
      type: 'table',
      content: [
        {
          type: 'tableRow',
          content: [{ type: 'tableCell', content: [heading(3, 'Table heading')] }],
        },
      ],
    },
    heading(1, 'Next root'),
  ]);
  try {
    const positions: number[] = [];
    editor.state.doc.descendants((node, position) => {
      if (node.type === editor.schema.nodes.heading) positions.push(position);
    });
    const outline = buildDocumentOutline(editor.state.doc, identity);
    assert.deepEqual(
      outline.headings.map((item) => item.position),
      positions,
    );
    assert.deepEqual(
      outline.headings.map((item) => item.level),
      [1, 3, 2, 3, 1],
    );
    assert.deepEqual(
      outline.headings.map((item) => item.parentPosition),
      [null, positions[0], positions[0], positions[2], null],
    );
    assert.deepEqual(
      outline.headings.map((item) => item.depth),
      [0, 1, 1, 2, 0],
    );
    for (const item of outline.headings) {
      const target = validateOutlineTarget(outline, item.position, current(editor.state.doc));
      assert.equal(target!.selectionPosition, item.position + 1);
      assert.equal(editor.state.doc.resolve(target!.selectionPosition).parent.type.name, 'heading');
    }
    assert.equal(outline.maximumHeadings, 500);
  } finally {
    editor.destroy();
  }
});

test('Unicode labels join marked text, collapse visible whitespace and truncate without splitting surrogate pairs', () => {
  const editor = editorWith([
    {
      type: 'heading',
      attrs: { level: 2 },
      content: [
        { type: 'text', text: '  Città ', marks: [{ type: 'bold' }] },
        { type: 'text', text: 'Ω🩺' },
        { type: 'hardBreak' },
        { type: 'text', text: '<literal> label  ' },
      ],
    },
    heading(3, '🩺'.repeat(maximumOutlineLabelScalars + 10)),
    heading(1, ' '.repeat(5000) + 'Bounded unread tail'),
  ]);
  try {
    const before = JSON.stringify(editor.getJSON());
    const outline = buildDocumentOutline(editor.state.doc, identity);
    assert.equal(outline.headings[0]!.label, 'Città Ω🩺 <literal> label');
    assert.equal(outline.headings[0]!.labelTruncated, false);
    assert.equal(Array.from(outline.headings[1]!.label).length, maximumOutlineLabelScalars);
    assert.equal(outline.headings[1]!.label, '🩺'.repeat(maximumOutlineLabelScalars - 1) + '…');
    assert.equal(outline.headings[1]!.labelTruncated, true);
    assert.equal(outline.headings[2]!.labelTruncated, true);
    assert.ok(Array.from(outline.headings[2]!.label).length <= maximumOutlineLabelScalars);
    assert.equal(JSON.stringify(editor.getJSON()), before);
  } finally {
    editor.destroy();
  }
});

test('paragraphs, code, semantic atom attributes and future attributes cannot impersonate heading labels', () => {
  const editor = editorWith([
    { type: 'paragraph', content: [{ type: 'text', text: '# Not a heading' }] },
    { type: 'codeBlock', content: [{ type: 'text', text: '# Code heading syntax' }] },
    {
      type: 'questionAnswer',
      attrs: { question: 'Heading-like question', answer: 'Heading-like answer' },
    },
    heading(2, 'Actual heading text'),
  ]);
  try {
    const paragraph = editor.state.doc.child(0);
    const realHeading = editor.state.doc.child(3);
    // Real PM nodes can retain future attributes; the read-only projection must never consult them as text or heading identity.
    const futureParagraph = new ProseMirrorNode(
      paragraph.type,
      { ...paragraph.attrs, level: 1, label: 'Fabricated paragraph title' },
      paragraph.content,
      paragraph.marks,
    );
    const futureHeading = new ProseMirrorNode(
      realHeading.type,
      { ...realHeading.attrs, label: 'Fabricated heading title', id: 'Never rewritten' },
      realHeading.content,
      realHeading.marks,
    );
    const document = editor.schema.topNodeType.create(editor.state.doc.attrs, [
      futureParagraph,
      editor.state.doc.child(1),
      editor.state.doc.child(2),
      futureHeading,
    ]);
    const original = JSON.stringify(document.toJSON());
    const outline = buildDocumentOutline(document, identity);
    assert.equal(outline.headings.length, 1);
    assert.equal(outline.headings[0]!.label, 'Actual heading text');
    assert.equal(JSON.stringify(document.toJSON()), original);
    assert.equal(futureHeading.attrs.id, 'Never rewritten');
  } finally {
    editor.destroy();
  }
});

test('snapshots deeply freeze only owned metadata and copy bridge identity without freezing the source document', () => {
  const editor = editorWith([heading(1, 'Immutable snapshot')]);
  try {
    const mutableIdentity = { ...identity };
    const document = editor.state.doc;
    const originalDocumentFreeze = Object.isFrozen(document),
      originalAttributesFreeze = Object.isFrozen(document.attrs);
    const outline = buildDocumentOutline(document, mutableIdentity);
    mutableIdentity.pageId = 'aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee';
    assert.equal(outline.identity.pageId, identity.pageId);
    assert.equal(Object.isFrozen(outline), true);
    assert.equal(Object.isFrozen(outline.identity), true);
    assert.equal(Object.isFrozen(outline.headings), true);
    assert.equal(Object.isFrozen(outline.headings[0]), true);
    assert.throws(() => Object.assign(outline.headings[0]!, { label: 'Mutation' }), TypeError);
    assert.equal(Object.isFrozen(document), originalDocumentFreeze);
    assert.equal(Object.isFrozen(document.attrs), originalAttributesFreeze);
    assert.equal(outline.document, document);
  } finally {
    editor.destroy();
  }
});

test('the 501st real heading reports an explicit limit while exactly 500 headings remain complete', () => {
  const editor = editorWith(
    Array.from({ length: maximumOutlineHeadings }, (_, index) => heading(1, 'Heading ' + index)),
  );
  try {
    const complete = buildDocumentOutline(editor.state.doc, identity);
    assert.equal(complete.headings.length, 500);
    assert.equal(complete.limited, false);
    const source = [
      ...editor.state.doc.content.content,
      editor.schema.nodes.heading!.create({ level: 2 }, editor.schema.text('Heading beyond bound')),
    ];
    const document = editor.schema.topNodeType.create(editor.state.doc.attrs, source);
    const before = JSON.stringify(document.toJSON());
    const limited = buildDocumentOutline(document, identity);
    assert.equal(limited.headings.length, 500);
    assert.equal(limited.limited, true);
    assert.deepEqual(limited.headings, complete.headings);
    assert.equal(JSON.stringify(document.toJSON()), before);
  } finally {
    editor.destroy();
  }
});

test('page/session changes, equivalent cloned documents and edits invalidate old navigation positions', () => {
  const editor = editorWith([heading(2, 'Target')]);
  try {
    const outline = buildDocumentOutline(editor.state.doc, identity);
    assert.ok(validateOutlineTarget(outline, 0, current(editor.state.doc)));
    assert.equal(
      validateOutlineTarget(outline, 0, {
        ...current(editor.state.doc),
        pageId: 'aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee',
      }),
      null,
    );
    assert.equal(
      validateOutlineTarget(outline, 0, {
        ...current(editor.state.doc),
        sessionId: 'b'.repeat(32),
      }),
      null,
    );
    assert.equal(
      validateOutlineTarget(outline, 0, { ...current(editor.state.doc), sessionId: '' }),
      null,
    );
    const clone = readSupportedDocument(editor.schema, editor.getJSON());
    assert.equal(clone.eq(editor.state.doc), true);
    assert.notEqual(clone, editor.state.doc);
    assert.equal(validateOutlineTarget(outline, 0, current(clone)), null);
    editor.view.dispatch(editor.state.tr.insertText('Edited ', 1));
    assert.equal(validateOutlineTarget(outline, 0, current(editor.state.doc)), null);
    for (const position of [-1, 0.5, NaN, Infinity, 999999])
      assert.equal(validateOutlineTarget(outline, position, current(outline.document)), null);
  } finally {
    editor.destroy();
  }
});

test('even a forged target entry must still point at an actual current heading', () => {
  const editor = editorWith([
    { type: 'paragraph', content: [{ type: 'text', text: 'Body' }] },
    heading(1, 'Heading'),
  ]);
  try {
    const outline = buildDocumentOutline(editor.state.doc, identity);
    assert.equal(validateOutlineTarget(outline, 0, current(editor.state.doc)), null);
    const forged = { ...outline, headings: [{ ...outline.headings[0]!, position: 0 }] };
    assert.equal(validateOutlineTarget(forged, 0, current(editor.state.doc)), null);
  } finally {
    editor.destroy();
  }
});

test('real selection-only navigation preserves source JSON, raw snapshot bytes, history and document update counters', () => {
  const editor = editorWith([
    { type: 'paragraph', content: [{ type: 'text', text: 'Body' }] },
    heading(2, 'Destination'),
  ]);
  const content = new NativeDocumentContent();
  let sequence = 0;
  editor.on('update', () => {
    sequence++;
    content.changed(editor.getJSON());
  });
  try {
    content.load(JSON.stringify(editor.getJSON()));
    editor.view.dispatch(editor.state.tr.insertText('An actual edit ', 1));
    editor.view.dispatch(closeHistory(editor.state.tr));
    const beforeJson = JSON.stringify(editor.getJSON());
    const beforeSequence = sequence;
    const beforeSnapshot = content.snapshot({ ...identity, sequence, channel: 'c'.repeat(32) });
    const beforeUndo = undoDepth(editor.state),
      beforeRedo = redoDepth(editor.state);
    const selection = editor.state.selection;
    const outline = buildDocumentOutline(editor.state.doc, identity);
    const target = validateOutlineTarget(
      outline,
      outline.headings[0]!.position,
      current(editor.state.doc),
    )!;
    assert.equal(editor.state.selection.eq(selection), true);
    const transaction = editor.state.tr
      .setSelection(TextSelection.create(editor.state.doc, target.selectionPosition))
      .setMeta('addToHistory', false)
      .scrollIntoView();
    assert.equal(transaction.docChanged, false);
    editor.view.dispatch(transaction);
    assert.equal(editor.state.selection.$from.parent.type.name, 'heading');
    assert.equal(editor.state.doc, outline.document);
    assert.equal(sequence, beforeSequence);
    assert.equal(undoDepth(editor.state), beforeUndo);
    assert.equal(redoDepth(editor.state), beforeRedo);
    assert.equal(JSON.stringify(editor.getJSON()), beforeJson);
    assert.equal(
      content.snapshot({ ...identity, sequence, channel: 'c'.repeat(32) }),
      beforeSnapshot,
    );
    assert.ok(validateOutlineTarget(outline, target.headingPosition, current(editor.state.doc)));
  } finally {
    editor.destroy();
  }
});

test('invalid bridge identities, unsupported levels and structural resource bounds reject without document mutations', () => {
  const editor = editorWith([heading(1, 'Valid')]);
  try {
    const document = editor.state.doc;
    const original = JSON.stringify(document.toJSON());
    for (const invalid of [
      { pageId: '', sessionId: '' },
      { ...identity, pageId: 'page-a' },
      { ...identity, sessionId: 'session-a' },
      { ...identity, pageId: '00000000-0000-0000-0000-000000000000' },
      { ...identity, sessionId: '0'.repeat(32) },
      { ...identity, pageId: identity.pageId.toUpperCase() },
    ])
      assert.throws(
        () => buildDocumentOutline(document, invalid),
        (error: unknown) =>
          error instanceof DocumentOutlineError && error.code === 'invalid_identity',
      );
    const invalidLevel = editor.schema.topNodeType.create(document.attrs, [
      editor.schema.nodes.heading!.create({ level: 4 }, editor.schema.text('Unsupported')),
    ]);
    assert.throws(
      () => buildDocumentOutline(invalidLevel, identity),
      (error: unknown) =>
        error instanceof DocumentOutlineError && error.code === 'invalid_document',
    );
    const paragraph = editor.schema.nodes.paragraph!.create();
    const large = editor.schema.topNodeType.create(
      document.attrs,
      Array(maximumOutlineVisitedNodes + 1).fill(paragraph),
    );
    assert.throws(
      () => buildDocumentOutline(large, identity),
      (error: unknown) => error instanceof DocumentOutlineError && error.code === 'document_limit',
    );
    assert.equal(large.childCount, maximumOutlineVisitedNodes + 1);
    let nested = paragraph;
    for (let depth = 0; depth < 49; depth++)
      nested = editor.schema.nodes.blockquote!.create(null, nested);
    const deep = editor.schema.topNodeType.create(document.attrs, nested);
    assert.throws(
      () => buildDocumentOutline(deep, identity),
      (error: unknown) => error instanceof DocumentOutlineError && error.code === 'document_limit',
    );
    assert.equal(JSON.stringify(document.toJSON()), original);
  } finally {
    editor.destroy();
  }
});

test('pre-aborted calculation and target validation leave document and snapshot untouched', () => {
  const editor = editorWith([heading(1, 'Cancel safely')]);
  try {
    const before = JSON.stringify(editor.getJSON());
    const outline = buildDocumentOutline(editor.state.doc, identity);
    const controller = new AbortController();
    controller.abort('A caller-supplied reason must not enter a technical error.');
    assert.throws(
      () => buildDocumentOutline(editor.state.doc, identity, controller.signal),
      (error: unknown) => error instanceof DOMException && error.name === 'AbortError',
    );
    assert.throws(
      () => validateOutlineTarget(outline, 0, current(editor.state.doc), controller.signal),
      (error: unknown) => error instanceof DOMException && error.name === 'AbortError',
    );
    assert.equal(JSON.stringify(editor.getJSON()), before);
    assert.equal(outline.headings[0]!.label, 'Cancel safely');
  } finally {
    editor.destroy();
  }
});
