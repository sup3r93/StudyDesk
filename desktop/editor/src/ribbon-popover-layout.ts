export interface RibbonPopoverRect {
  readonly left: number;
  readonly top: number;
  readonly width: number;
  readonly height: number;
}
export interface RibbonPopoverPlacement {
  readonly left: number;
  readonly top: number;
  readonly width: number;
  readonly height: number;
  readonly maxHeight: number;
  readonly side: 'below' | 'above' | 'centered';
}

/** Resolve viewport coordinates only; form contents and document geometry are outside this policy. */
export function resolveRibbonPopoverLayout(
  anchor: RibbonPopoverRect,
  viewport: RibbonPopoverRect,
  naturalHeight: number,
  preferredWidth: number,
): RibbonPopoverPlacement | null {
  const valid = (rect: RibbonPopoverRect) =>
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
    viewport.width <= 16 ||
    viewport.height <= 16 ||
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
  const availableHeight = viewport.height - 2 * edge;
  const width = Math.min(preferredWidth, viewport.width - 2 * edge);
  const belowTop = anchor.top + anchor.height + gap,
    aboveBottom = anchor.top - gap;
  const below = Math.max(0, Math.min(availableHeight, bottom - edge - belowTop));
  const above = Math.max(0, Math.min(availableHeight, aboveBottom - viewport.top - edge));
  const best = Math.max(below, above);
  const side =
    naturalHeight > best && best < Math.min(180, availableHeight)
      ? 'centered'
      : naturalHeight <= below || below >= above
        ? 'below'
        : 'above';
  const maxHeight = side === 'centered' ? availableHeight : side === 'below' ? below : above;
  if (maxHeight <= 0) return null;
  const height = Math.min(naturalHeight, maxHeight);
  const left =
    side === 'centered'
      ? viewport.left + (viewport.width - width) / 2
      : Math.max(viewport.left + edge, Math.min(anchor.left, right - edge - width));
  const top =
    side === 'centered'
      ? viewport.top + (viewport.height - height) / 2
      : Math.max(
          viewport.top + edge,
          Math.min(side === 'below' ? belowTop : aboveBottom - height, bottom - edge - height),
        );
  return Object.freeze({ left, top, width, height, maxHeight, side });
}

export type RibbonPopoverKeyAction = 'native' | 'close-trigger' | 'next-control';

/** Preserve native input keys and interior Tab; only the dialog boundary has a logical exit. */
export function ribbonPopoverKeyAction(
  key: string,
  index: number,
  count: number,
  backwards = false,
): RibbonPopoverKeyAction {
  if (
    !Number.isSafeInteger(count) ||
    count < 0 ||
    !Number.isSafeInteger(index) ||
    index < -1 ||
    index >= count
  )
    return 'native';
  if (key === 'Escape') return 'close-trigger';
  if (key !== 'Tab') return 'native';
  if (backwards) return count === 0 || index <= 0 ? 'close-trigger' : 'native';
  return count === 0 || index === count - 1 ? 'next-control' : 'native';
}
