import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import { readFileSync } from 'node:fs';
import { Editor } from '@tiptap/core';
import { closeHistory, undoDepth } from '@tiptap/pm/history';
import type { JSONContent } from '@tiptap/core';
const {
  createDocumentExtensions,
  replaceEditorDocument,
  readSupportedDocument,
  setEditorReadOnly,
  countWords,
  maximumDocumentBytes,
} = await import('../src/document-model.ts');
const {
  createDiagram,
  changeDiagram,
  diagramDisplayOrder,
  diagramKinds,
  diagramOutput,
  insertGuidedDiagram,
  updateGuidedDiagram,
  validateDiagram,
} = await import('../src/guided-diagrams.ts');
const { AnswerDisclosure, updateQuestionAnswer, validateQuestionAnswer, questionAnswerOutput } =
  await import('../src/question-answer.ts');
const { NativeDocumentContent } = await import('../src/native-document-content.ts');
const { refreshStudyNodeViews, registerStudyNodeView } = await import('../src/study-node-views.ts');

/** Construct the production state/plugins without a window and reopen every persisted structure through its strict schema. */
function editorWith(content: JSONContent[] = [{ type: 'paragraph' }]): Editor {
  const editor = new Editor({
    element: null,
    extensions: createDocumentExtensions(),
    content: { type: 'doc', content },
  });
  replaceEditorDocument(editor, editor.getJSON());
  return editor;
}

/** Require byte-equivalent schema JSON after reopening, not merely the presence of a node name. */
function reopen(editor: Editor): void {
  const raw = JSON.stringify(editor.getJSON());
  const parsed = readSupportedDocument(editor.schema, JSON.parse(raw));
  assert.equal(parsed.eq(editor.state.doc), true);
  const other = editorWith();
  try {
    replaceEditorDocument(other, JSON.parse(raw));
    assert.equal(JSON.stringify(other.getJSON()), raw);
  } finally {
    other.destroy();
  }
}

test('all four diagrams support real label/add/remove/reorder edits, undo/redo and strict reopening', () => {
  for (const kind of diagramKinds) {
    const editor = editorWith();
    try {
      assert.equal(insertGuidedDiagram(editor, kind), true);
      const initial = editor.state.doc.firstChild!
        .attrs as import('../src/guided-diagrams.ts').DiagramData;
      assert.equal(initial.elements.length, 2);
      const parentId = kind === 'hierarchy' ? initial.elements[0]!.id : null;
      assert.equal(
        updateGuidedDiagram(editor, 0, {
          type: 'label',
          id: initial.elements[0]!.id,
          label: 'My own label',
        }),
        true,
      );
      assert.equal(updateGuidedDiagram(editor, 0, { type: 'add', parentId }), true);
      let data = editor.state.doc.firstChild!
        .attrs as import('../src/guided-diagrams.ts').DiagramData;
      const addedId = data.elements[2]!.id;
      assert.equal(
        updateGuidedDiagram(editor, 0, { type: 'label', id: addedId, label: 'Manually written' }),
        true,
      );
      assert.equal(
        updateGuidedDiagram(editor, 0, { type: 'move', id: addedId, direction: -1 }),
        true,
      );
      data = editor.state.doc.firstChild!.attrs as import('../src/guided-diagrams.ts').DiagramData;
      assert.equal(data.elements[1]!.id, addedId);
      reopen(editor);
      editor.view.dispatch(closeHistory(editor.state.tr));
      const beforeRemoval = JSON.stringify(editor.getJSON());
      assert.equal(updateGuidedDiagram(editor, 0, { type: 'remove', id: addedId }), true);
      assert.equal(editor.state.doc.firstChild!.attrs.elements.length, 2);
      assert.equal(editor.commands.undo(), true);
      assert.equal(JSON.stringify(editor.getJSON()), beforeRemoval);
      assert.equal(editor.commands.redo(), true);
      assert.equal(editor.state.doc.firstChild!.attrs.elements.length, 2);
      reopen(editor);
    } finally {
      editor.destroy();
    }
  }
});

test('hierarchies reject cycles and excessive depth, preserve siblings and remove only the selected branch', () => {
  let data = createDiagram('hierarchy');
  const root = data.elements[0]!.id;
  const child = data.elements[1]!.id;
  data = changeDiagram(data, { type: 'add', parentId: child })!;
  const grandchild = data.elements[2]!.id;
  assert.equal(changeDiagram(data, { type: 'parent', id: child, parentId: grandchild }), null);
  assert.equal(changeDiagram(data, { type: 'remove', id: root }), null);
  assert.equal(changeDiagram(data, { type: 'kind', kind: 'hierarchy' }), null);
  assert.deepEqual(
    diagramDisplayOrder(data).map((item) => item.depth),
    [0, 1, 2],
  );
  const reduced = changeDiagram(data, { type: 'remove', id: child })!;
  assert.equal(reduced.elements.length, 1);
  assert.equal(reduced.elements[0]!.id, root);
  let parent = grandchild;
  for (let depth = 3; depth < 6; depth++) {
    data = changeDiagram(data, { type: 'add', parentId: parent })!;
    parent = data.elements.at(-1)!.id;
  }
  assert.equal(changeDiagram(data, { type: 'add', parentId: parent }), null);
  let flat = changeDiagram(data, { type: 'kind', kind: 'cycle' })!;
  assert.ok(flat.elements.every((element) => element.parentId === null));
  while (flat.elements.length < 12) flat = changeDiagram(flat, { type: 'add', parentId: null })!;
  assert.equal(changeDiagram(flat, { type: 'add', parentId: null }), null);
});

test('diagram labels remain inert ordinary text and invalid nested fields/IDs/limits reject the whole load', () => {
  const editor = editorWith([
    { type: 'paragraph', content: [{ type: 'text', text: 'Preserved note' }] },
  ]);
  try {
    const diagram = createDiagram('process');
    diagram.elements[0]!.label = '<script>alert("x")</script> https://example.test';
    const spec = diagramOutput(diagram, (key) => key);
    assert.equal((spec as unknown[])[0], 'figure');
    assert.ok(JSON.stringify(spec).includes(diagram.elements[0]!.label.replaceAll('"', '\\"')));
    const raw = JSON.stringify(editor.getJSON());
    const invalid = [
      { ...diagram, html: '<svg/>' },
      { ...diagram, elements: [{ ...diagram.elements[0], href: 'https://example.test' }] },
      { ...diagram, elements: [{ ...diagram.elements[0], id: 'javascript:alert(1)' }] },
      { ...diagram, elements: [diagram.elements[0], diagram.elements[0]] },
      { ...diagram, elements: [{ ...diagram.elements[0], label: 'x'.repeat(121) }] },
      { ...diagram, elements: [{ ...diagram.elements[0], label: 'bad\u0000value' }] },
      {
        ...diagram,
        elements: Array.from({ length: 13 }, () => ({
          id: crypto.randomUUID().replaceAll('-', ''),
          label: '',
          parentId: null,
        })),
      },
    ];
    for (const value of invalid) {
      assert.throws(() => validateDiagram(value));
      assert.throws(() =>
        replaceEditorDocument(editor, {
          type: 'doc',
          content: [{ type: 'guidedDiagram', attrs: value }],
        }),
      );
      assert.equal(JSON.stringify(editor.getJSON()), raw);
    }
  } finally {
    editor.destroy();
  }
});

test('real question and answer edits reopen, undo cleanly and never save disclosure state', () => {
  const editor = editorWith([{ type: 'questionAnswer', attrs: { question: '', answer: '' } }]);
  try {
    assert.equal(updateQuestionAnswer(editor, 0, 'question', 'What did I learn?'), true);
    editor.view.dispatch(closeHistory(editor.state.tr));
    assert.equal(updateQuestionAnswer(editor, 0, 'answer', 'My own answer.\nA second line.'), true);
    assert.equal(countWords(editor.state.doc), 10);
    reopen(editor);
    const raw = JSON.stringify(editor.getJSON());
    assert.ok(!raw.includes('revealed'));
    assert.ok(!raw.includes('visible'));
    assert.equal(editor.commands.undo(), true);
    assert.equal(editor.state.doc.firstChild!.attrs.answer, '');
    assert.equal(editor.commands.redo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), raw);
    assert.throws(() => validateQuestionAnswer({ question: 'q', answer: 'a', revealed: true }));
    assert.throws(() => validateQuestionAnswer({ question: 'q'.repeat(1001), answer: '' }));
    assert.throws(() => validateQuestionAnswer({ question: 'q', answer: 'a'.repeat(8001) }));
    const output = questionAnswerOutput(
      { question: '<img src=x>', answer: '<script>text only</script>' },
      (key) => key,
    ) as unknown[];
    assert.equal(output[0], 'section');
    assert.equal((output[2] as unknown[])[2], '<img src=x>');
    assert.equal((output[3] as unknown[])[2], '<script>text only</script>');
  } finally {
    editor.destroy();
  }
});

test('read-view disclosure, language/mode refresh and readonly commands preserve snapshot/history/update sequence', () => {
  const editor = editorWith([
    { type: 'questionAnswer', attrs: { question: 'Question?', answer: 'Answer.' } },
    { type: 'guidedDiagram', attrs: createDiagram('process') },
  ]);
  try {
    const disclosure = new AnswerDisclosure();
    const buffer = new NativeDocumentContent();
    buffer.load(JSON.stringify(editor.getJSON()));
    let sequence = 0;
    editor.on('update', () => {
      sequence++;
      buffer.changed(editor.getJSON());
    });
    const identity = { pageId: 'p', sessionId: 's', sequence: 0, channel: 'a'.repeat(32) };
    const before = buffer.snapshot(identity);
    const depth = undoDepth(editor.state);
    const unregister = registerStudyNodeView(editor, (reset) => {
      if (reset) disclosure.reset();
    });
    setEditorReadOnly(editor, true);
    assert.equal(disclosure.isVisible(false), false);
    disclosure.toggle();
    assert.equal(disclosure.isVisible(false), true);
    disclosure.toggle();
    assert.equal(disclosure.isVisible(false), false);
    disclosure.toggle();
    refreshStudyNodeViews(editor);
    assert.equal(disclosure.isVisible(false), true);
    refreshStudyNodeViews(editor, true);
    assert.equal(disclosure.isVisible(false), false);
    assert.equal(updateQuestionAnswer(editor, 0, 'answer', 'No readonly edit'), false);
    const diagram = editor.state.doc.child(1);
    const position = editor.state.doc.firstChild!.nodeSize;
    assert.equal(
      updateGuidedDiagram(editor, position, {
        type: 'label',
        id: diagram.attrs.elements[0].id,
        label: 'No edit',
      }),
      false,
    );
    assert.equal(insertGuidedDiagram(editor, 'list'), false);
    assert.equal(sequence, 0);
    assert.equal(buffer.snapshot(identity), before);
    assert.equal(undoDepth(editor.state), depth);
    unregister();
  } finally {
    editor.destroy();
  }
});

test('structured edits obey the existing UTF8 document guard and localized resources cover every layout', () => {
  const data = createDiagram('list');
  const editor = editorWith([
    { type: 'guidedDiagram', attrs: data },
    { type: 'paragraph', content: [{ type: 'text', text: '界'.repeat(349300) }] },
  ]);
  try {
    const before = JSON.stringify(editor.getJSON());
    assert.ok(new TextEncoder().encode(before).length < maximumDocumentBytes);
    const action = { type: 'label' as const, id: data.elements[0]!.id, label: '界'.repeat(120) };
    // Fill the remaining safe space exactly, then require the real update to be rejected atomically.
    const padding = maximumDocumentBytes - new TextEncoder().encode(before).length - 1;
    const paragraphPosition = editor.state.doc.firstChild!.nodeSize + 1;
    editor.view.dispatch(editor.state.tr.insertText('x'.repeat(padding), paragraphPosition));
    const full = JSON.stringify(editor.getJSON());
    assert.equal(updateGuidedDiagram(editor, 0, action), false);
    assert.equal(JSON.stringify(editor.getJSON()), full);
  } finally {
    editor.destroy();
  }
  for (const language of ['it', 'en']) {
    const dictionary = JSON.parse(
      readFileSync(new URL(`../src/resources/${language}.json`, import.meta.url), 'utf8'),
    );
    for (const kind of diagramKinds) assert.ok(dictionary[`editor.diagram.${kind}`]);
    for (const key of [
      'qa.showAnswer',
      'qa.hideAnswer',
      'qa.emptyQuestion',
      'qa.emptyAnswer',
      'diagram.label',
      'diagram.changeRejected',
    ])
      assert.ok(dictionary['editor.' + key]);
  }
});

test('internal note links retain the canonical page identity, literal label and mark after reopening and undo', async () => {
  const { insertInternalNoteLink } = await import('../src/note-links.ts');
  const editor = editorWith();
  const pageId = '12345678-1234-5678-9abc-123456789abc';
  const label = '<script>literal label</script>';
  try {
    assert.equal(insertInternalNoteLink(editor, pageId, label, true), true);
    const text = editor.state.doc.firstChild!.firstChild!;
    assert.equal(text.text, label);
    assert.equal(text.marks[0]!.type.name, 'noteLink');
    assert.equal(text.marks[0]!.attrs.pageId, pageId);
    const spec = editor.schema.marks.noteLink!.spec.toDOM!(text.marks[0]!, true) as unknown[];
    assert.equal(spec[0], 'span');
    assert.deepEqual(spec[1], { class: 'note-link', 'data-note-link': pageId });
    assert.ok(!Object.hasOwn(spec[1] as object, 'href'));
    reopen(editor);
    const saved = JSON.stringify(editor.getJSON());
    assert.equal(editor.commands.undo(), true);
    assert.equal(editor.state.doc.textContent, '');
    assert.equal(editor.commands.redo(), true);
    assert.equal(JSON.stringify(editor.getJSON()), saved);
    editor.commands.setTextSelection({ from: 1, to: 1 + label.length });
    editor.view.dispatch(closeHistory(editor.state.tr));
    const depth = undoDepth(editor.state);
    assert.equal(insertInternalNoteLink(editor, pageId, label, true), false);
    assert.equal(undoDepth(editor.state), depth);
    assert.equal(JSON.stringify(editor.getJSON()), saved);
  } finally {
    editor.destroy();
  }
});

test('unsafe internal identities, unsupported attributes and readonly/code contexts cannot change snapshots', async () => {
  const { insertInternalNoteLink, isCanonicalPageId } = await import('../src/note-links.ts');
  const editor = editorWith([
    { type: 'paragraph', content: [{ type: 'text', text: 'Original note' }] },
  ]);
  try {
    let sequence = 0;
    editor.on('update', () => sequence++);
    const before = JSON.stringify(editor.getJSON());
    const pageId = '12345678-1234-5678-9abc-123456789abc';
    for (const invalid of [
      'javascript:alert(1)',
      'https://example.test',
      '00000000-0000-0000-0000-000000000000',
      pageId.toUpperCase(),
      '../note',
      null,
    ]) {
      assert.equal(isCanonicalPageId(invalid), false);
      assert.equal(insertInternalNoteLink(editor, invalid, 'Label', true), false);
    }
    assert.equal(insertInternalNoteLink(editor, pageId, 'x'.repeat(201), true), false);
    assert.equal(insertInternalNoteLink(editor, pageId, 'line\nbreak', true), false);
    assert.equal(insertInternalNoteLink(editor, pageId, 'Label', false), false);
    setEditorReadOnly(editor, true);
    assert.equal(insertInternalNoteLink(editor, pageId, 'Label', true), false);
    assert.equal(sequence, 0);
    assert.equal(JSON.stringify(editor.getJSON()), before);
    assert.throws(() =>
      replaceEditorDocument(editor, {
        type: 'doc',
        content: [
          {
            type: 'paragraph',
            content: [
              {
                type: 'text',
                text: 'x',
                marks: [{ type: 'noteLink', attrs: { pageId, href: 'https://example.test' } }],
              },
            ],
          },
        ],
      }),
    );
    assert.equal(JSON.stringify(editor.getJSON()), before);
    replaceEditorDocument(editor, {
      type: 'doc',
      content: [{ type: 'codeBlock', content: [{ type: 'text', text: 'code' }] }],
    });
    setEditorReadOnly(editor, false);
    assert.equal(insertInternalNoteLink(editor, pageId, 'Label', true), false);
    assert.equal(editor.state.doc.textContent, 'code');
  } finally {
    editor.destroy();
  }
});

test('internal links rejected by the UTF8 guard preserve the native snapshot and update counter', async () => {
  const { insertInternalNoteLink } = await import('../src/note-links.ts');
  const editor = editorWith([
    {
      type: 'paragraph',
      content: [{ type: 'text', text: 'x'.repeat(maximumDocumentBytes - 500) }],
    },
  ]);
  try {
    const remaining =
      maximumDocumentBytes - new TextEncoder().encode(JSON.stringify(editor.getJSON())).length - 1;
    editor.view.dispatch(editor.state.tr.insertText('x'.repeat(remaining), 1));
    const buffer = new NativeDocumentContent();
    buffer.load(JSON.stringify(editor.getJSON()));
    const identity = { pageId: 'p', sessionId: 's', sequence: 0, channel: 'a'.repeat(32) };
    let updates = 0;
    editor.on('update', () => {
      updates++;
      buffer.changed(editor.getJSON());
    });
    const before = buffer.snapshot(identity);
    const depth = undoDepth(editor.state);
    assert.equal(
      insertInternalNoteLink(editor, '12345678-1234-5678-9abc-123456789abc', 'A'.repeat(200), true),
      false,
    );
    assert.equal(updates, 0);
    assert.equal(buffer.snapshot(identity), before);
    assert.equal(undoDepth(editor.state), depth);
  } finally {
    editor.destroy();
  }
});
