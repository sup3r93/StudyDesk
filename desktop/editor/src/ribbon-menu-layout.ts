export interface RibbonMenuRect {
  readonly left: number;
  readonly top: number;
  readonly width: number;
  readonly height: number;
}
export interface RibbonMenuPlacement {
  readonly left: number;
  readonly top: number;
  readonly width: number;
  readonly height: number;
  readonly maxHeight: number;
  readonly side: 'above' | 'below';
}

/** Clamp a fixed portal to the visible viewport; shrink height with scrolling instead of overflowing. */
export function resolveRibbonMenuLayout(
  anchor: RibbonMenuRect,
  viewport: RibbonMenuRect,
  naturalHeight: number,
  preferredWidth = 260,
): RibbonMenuPlacement | null {
  const valid = (rect: RibbonMenuRect) =>
    [
      rect.left,
      rect.top,
      rect.width,
      rect.height,
      rect.left + rect.width,
      rect.top + rect.height,
    ].every(Number.isFinite) &&
    rect.width > 0 &&
    rect.height > 0;
  if (
    !valid(anchor) ||
    !valid(viewport) ||
    viewport.width < 32 ||
    viewport.height < 32 ||
    !Number.isFinite(naturalHeight) ||
    naturalHeight <= 0 ||
    !Number.isFinite(preferredWidth) ||
    preferredWidth <= 0
  )
    return null;
  const right = viewport.left + viewport.width,
    bottom = viewport.top + viewport.height;
  if (
    anchor.left >= right ||
    anchor.left + anchor.width <= viewport.left ||
    anchor.top >= bottom ||
    anchor.top + anchor.height <= viewport.top
  )
    return null;
  const edge = 8,
    gap = 6;
  const width = Math.min(Math.max(240, preferredWidth), 280, viewport.width - 2 * edge);
  const belowTop = anchor.top + anchor.height + gap;
  const aboveBottom = anchor.top - gap;
  const below = Math.max(0, Math.min(viewport.height - 2 * edge, bottom - edge - belowTop));
  const above = Math.max(
    0,
    Math.min(viewport.height - 2 * edge, aboveBottom - viewport.top - edge),
  );
  const side = naturalHeight <= below || below >= above ? 'below' : 'above';
  const maxHeight = side === 'below' ? below : above;
  if (maxHeight < 1) return null;
  const height = Math.min(naturalHeight, maxHeight);
  const left = Math.max(viewport.left + edge, Math.min(anchor.left, right - edge - width));
  const top = Math.max(
    viewport.top + edge,
    Math.min(side === 'below' ? belowTop : aboveBottom - height, bottom - edge - height),
  );
  return Object.freeze({ left, top, width, height, maxHeight, side });
}

/** Menu keys only: ordinary activation and Tab retain their dedicated native/exit behavior. */
export function ribbonMenuItemIndex(key: string, index: number, count: number): number | null {
  if (
    !Number.isSafeInteger(count) ||
    count < 1 ||
    !Number.isSafeInteger(index) ||
    index < 0 ||
    index >= count
  )
    return null;
  if (key === 'ArrowDown') return (index + 1) % count;
  if (key === 'ArrowUp') return (index + count - 1) % count;
  if (key === 'Home') return 0;
  if (key === 'End') return count - 1;
  return null;
}
