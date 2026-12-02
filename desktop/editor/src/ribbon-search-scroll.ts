import type { EditorView } from '@tiptap/pm/view';

export interface FindScrollRect {
  readonly left: number;
  readonly top: number;
  readonly right: number;
  readonly bottom: number;
}

/** Resolve a nearest visible caret/line without moving focus or changing a document selection. */
export function findScrollOffset(
  target: FindScrollRect,
  viewport: FindScrollRect,
): Readonly<{ left: number; top: number }> | null {
  const valid = (rect: FindScrollRect) =>
    [rect.left, rect.top, rect.right, rect.bottom].every(Number.isFinite) &&
    rect.right >= rect.left &&
    rect.bottom >= rect.top &&
    Number.isFinite(rect.right - rect.left) &&
    Number.isFinite(rect.bottom - rect.top);
  if (
    !valid(target) ||
    !valid(viewport) ||
    viewport.right <= viewport.left ||
    viewport.bottom <= viewport.top
  )
    return null;
  const offset = (start: number, end: number, low: number, high: number): number => {
    const margin = Math.min(12, (high - low) / 4);
    if (end - start > high - low - 2 * margin || start < low + margin) return start - low - margin;
    if (end > high - margin) return end - high + margin;
    return 0;
  };
  const left = offset(target.left, target.right, viewport.left, viewport.right);
  const top = offset(target.top, target.bottom, viewport.top, viewport.bottom);
  return Number.isFinite(left) && Number.isFinite(top) ? Object.freeze({ left, top }) : null;
}

/** Scroll only the paper viewport: input focus may intentionally keep the editor's DOM selection inactive. */
export function scrollFindSelection(view: EditorView, viewport: HTMLElement): boolean {
  if (
    view.isDestroyed ||
    !viewport.isConnected ||
    !viewport.contains(view.dom) ||
    viewport.clientWidth <= 0 ||
    viewport.clientHeight <= 0
  )
    return false;
  const position = view.state.selection.from;
  if (!Number.isSafeInteger(position) || position < 0 || position > view.state.doc.content.size)
    return false;
  const bounds = viewport.getBoundingClientRect();
  const left = bounds.left + viewport.clientLeft;
  const top = bounds.top + viewport.clientTop;
  const delta = findScrollOffset(view.coordsAtPos(position, 1), {
    left,
    top,
    right: left + viewport.clientWidth,
    bottom: top + viewport.clientHeight,
  });
  if (!delta) return false;
  const nextLeft = Math.max(
    0,
    Math.min(
      Math.max(0, viewport.scrollWidth - viewport.clientWidth),
      viewport.scrollLeft + delta.left,
    ),
  );
  const nextTop = Math.max(
    0,
    Math.min(
      Math.max(0, viewport.scrollHeight - viewport.clientHeight),
      viewport.scrollTop + delta.top,
    ),
  );
  if (nextLeft !== viewport.scrollLeft) viewport.scrollLeft = nextLeft;
  if (nextTop !== viewport.scrollTop) viewport.scrollTop = nextTop;
  return true;
}
