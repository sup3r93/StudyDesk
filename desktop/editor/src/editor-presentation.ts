import type { Editor } from '@tiptap/core';
import { resolvePaperZoom } from './document-model';

/** Fit presentation below the explicit zoom presets without changing paper dimensions or stored document attributes. */
export function resolveEditorPaperZoom(
  widthMm: number,
  viewportWidth: number,
  choice: string,
): number {
  if (
    !Number.isFinite(widthMm) ||
    widthMm <= 0 ||
    !Number.isFinite(viewportWidth) ||
    viewportWidth < 0
  )
    throw new Error('Invalid editor viewport dimensions.');
  if (choice !== 'fit' || viewportWidth <= 48)
    return resolvePaperZoom(widthMm, viewportWidth, choice);
  return Math.min(1, (viewportWidth - 48) / (widthMm * (96 / 25.4)));
}

/** Resolve tab navigation only; modified keys and ordinary activation retain their native behavior. */
export function ribbonTabFocusIndex(
  key: string,
  index: number,
  count: number,
  modified = false,
): number | null {
  if (
    modified ||
    !Number.isSafeInteger(count) ||
    count < 1 ||
    !Number.isSafeInteger(index) ||
    index < 0 ||
    index >= count
  )
    return null;
  if (key === 'ArrowRight') return (index + 1) % count;
  if (key === 'ArrowLeft') return (index + count - 1) % count;
  if (key === 'Home') return 0;
  if (key === 'End') return count - 1;
  return null;
}

/** Ask real schema commands whether an indent action is available without dispatching a transaction. */
export function ribbonListAvailability(
  editor: Editor,
): Readonly<{ indent: boolean; outdent: boolean }> {
  const item = editor.isActive('taskList') ? 'taskItem' : 'listItem';
  return Object.freeze({
    indent: editor.can().sinkListItem(item),
    outdent: editor.can().liftListItem(item),
  });
}
