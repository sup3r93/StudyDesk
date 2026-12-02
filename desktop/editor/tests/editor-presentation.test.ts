import './register-typescript.ts';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { Editor } from '@tiptap/core';
import { redoDepth, undoDepth } from '@tiptap/pm/history';
const { createDocumentExtensions, replaceEditorDocument, resolvePaperZoom } =
  await import('../src/document-model.ts');
const { resolveEditorPaperZoom, ribbonListAvailability, ribbonTabFocusIndex } =
  await import('../src/editor-presentation.ts');

/** Read packaged sources only; these checks do not claim browser layout, accessibility-tree or print-rendering verification. */
const read = (file: string) => readFileSync(new URL(file, import.meta.url), 'utf8');

test('fit width fits portrait and landscape papers below 50 percent while every explicit preset remains unchanged', () => {
  for (const width of [210, 297, 215.9, 279.4]) {
    for (const viewport of [180, 260, 360, 600, 900]) {
      const zoom = resolveEditorPaperZoom(width, viewport, 'fit');
      assert.ok(zoom > 0 && zoom <= 1);
      assert.ok(width * (96 / 25.4) * zoom + 48 <= viewport + 0.000001);
    }
    for (const value of ['50', '75', '100', '125', '150', '200'])
      assert.equal(resolveEditorPaperZoom(width, 260, value), resolvePaperZoom(width, 260, value));
  }
  assert.ok(resolveEditorPaperZoom(297, 300, 'fit') < 0.5);
  assert.equal(resolveEditorPaperZoom(210, 0, 'fit'), 0.5);
  assert.throws(() => resolveEditorPaperZoom(210, NaN, 'fit'));
  assert.throws(() => resolveEditorPaperZoom(0, 400, 'fit'));
  assert.throws(() => resolveEditorPaperZoom(210, 400, '90'));
});

test('ribbon tabs support wrap, Home and End without intercepting modifiers, activation or invalid positions', () => {
  assert.equal(ribbonTabFocusIndex('ArrowLeft', 0, 4), 3);
  assert.equal(ribbonTabFocusIndex('ArrowRight', 3, 4), 0);
  assert.equal(ribbonTabFocusIndex('Home', 3, 4), 0);
  assert.equal(ribbonTabFocusIndex('End', 0, 4), 3);
  for (const key of ['Home', 'End', 'ArrowLeft', 'ArrowRight'])
    assert.equal(ribbonTabFocusIndex(key, 1, 4, true), null);
  for (const key of ['Enter', ' ', 'Tab', 'Escape', 'ArrowDown'])
    assert.equal(ribbonTabFocusIndex(key, 1, 4), null);
  assert.equal(ribbonTabFocusIndex('End', -1, 4), null);
  assert.equal(ribbonTabFocusIndex('End', 4, 4), null);
  assert.equal(ribbonTabFocusIndex('End', 0, Infinity), null);
});

for (const list of ['bulletList', 'orderedList', 'taskList']) {
  test(`ribbon availability follows real ${list} schema commands without changing the note, selection or history`, () => {
    const item = list === 'taskList' ? 'taskItem' : 'listItem';
    const paragraph = (text: string) => ({ type: 'paragraph', content: [{ type: 'text', text }] });
    const editor = new Editor({
      element: null,
      extensions: createDocumentExtensions(),
      content: {
        type: 'doc',
        content: [
          paragraph('Outside'),
          {
            type: list,
            content: [
              { type: item, content: [paragraph('First')] },
              { type: item, content: [paragraph('Second')] },
            ],
          },
        ],
      },
    });
    let updates = 0;
    editor.on('update', () => updates++);
    try {
      replaceEditorDocument(editor, editor.getJSON());
      editor.commands.setTextSelection(1);
      assert.deepEqual(ribbonListAvailability(editor), { indent: false, outdent: false });
      let first = 0,
        second = 0;
      editor.state.doc.descendants((node, position) => {
        if (node.isText && node.text === 'First') first = position;
        if (node.isText && node.text === 'Second') second = position;
      });
      editor.commands.setTextSelection(first);
      assert.deepEqual(ribbonListAvailability(editor), { indent: false, outdent: true });
      editor.commands.setTextSelection(second);
      const before = JSON.stringify(editor.getJSON()),
        selection = editor.state.selection;
      const undo = undoDepth(editor.state),
        redo = redoDepth(editor.state),
        count = updates;
      assert.deepEqual(ribbonListAvailability(editor), { indent: true, outdent: true });
      assert.equal(JSON.stringify(editor.getJSON()), before);
      assert.ok(selection.eq(editor.state.selection));
      assert.equal(undoDepth(editor.state), undo);
      assert.equal(redoDepth(editor.state), redo);
      assert.equal(updates, count);
    } finally {
      editor.destroy();
    }
  });
}

test('resources stay bilingual with equal placeholders and current mode labels in both catalogs', () => {
  const english = JSON.parse(read('../src/resources/en.json')) as Record<string, string>;
  const italian = JSON.parse(read('../src/resources/it.json')) as Record<string, string>;
  assert.deepEqual(Object.keys(english).sort(), Object.keys(italian).sort());
  for (const [key, value] of Object.entries(english)) {
    assert.ok(value.trim() && italian[key]!.trim(), key);
    assert.deepEqual(value.match(/\{\d+\}/g), italian[key]!.match(/\{\d+\}/g), key);
  }
  assert.equal(italian['editor.mode.readOnly'], 'Sola lettura');
  assert.equal(english['editor.mode.readOnly'], 'Read-only');
});

test('compact outline can scroll its complete contents and print keeps all chrome outside the page', () => {
  const css = read('../src/style.css');
  const compact = css.slice(css.indexOf('@media (max-width: 900px)'), css.indexOf('@page'));
  assert.match(compact, /\.outline-panel\s*\{[^}]*overflow: auto;/);
  assert.match(compact, /\.outline-list\s*\{[^}]*flex: 0 0 auto;[^}]*overflow: visible;/);
  const print = css.slice(css.indexOf('@media print'));
  assert.match(print, /#toolbar,\s*\.outline-panel,\s*\.outline-toggle,/);
  assert.match(print, /grid-template-columns: none !important;/);
  assert.match(print, /grid-template-rows: none !important;/);
  assert.match(css, /textarea:focus-visible/);
});

test('packaged light and dark chrome text palettes retain measured luminance contrast', () => {
  const css = read('../src/style.css');
  const light = css.match(/:root\s*\{([^}]+)\}/)![1]!;
  const dark = css.match(/:root\[data-theme='dark'\]\s*\{([^}]+)\}/)![1]!;
  const luminance = (hex: string) => {
    const values = [1, 3, 5]
      .map((offset) => parseInt(hex.slice(offset, offset + 2), 16) / 255)
      .map((value) => (value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4));
    return values[0]! * 0.2126 + values[1]! * 0.7152 + values[2]! * 0.0722;
  };
  for (const theme of [light, dark]) {
    const colors = Object.fromEntries(
      [...theme.matchAll(/--([\w-]+):\s*(#[\da-f]{6});/g)].map((match) => [match[1]!, match[2]!]),
    );
    for (const [foreground, background] of [
      ['chrome-text', 'chrome-surface'],
      ['chrome-muted', 'chrome-surface'],
      ['chrome-text', 'chrome-background'],
      ['chrome-accent', 'chrome-active'],
    ]) {
      const a = luminance(colors[foreground!]!),
        b = luminance(colors[background!]!);
      assert.ok(
        (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05) >= 4.5,
        `${foreground}/${background}`,
      );
    }
  }
});
