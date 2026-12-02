import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import {
  resolveRibbonPopoverLayout,
  ribbonPopoverKeyAction,
} from '../src/ribbon-popover-layout.ts';
const viewport = { left: 0, top: 0, width: 1320, height: 860 };
const anchor = { left: 400, top: 90, width: 80, height: 32 };
const inside = (placement, bounds) => {
  assert.ok(placement);
  assert.ok(placement.left >= bounds.left + 8);
  assert.ok(placement.top >= bounds.top + 8);
  assert.ok(placement.left + placement.width <= bounds.left + bounds.width - 8);
  assert.ok(placement.top + placement.height <= bounds.top + bounds.height - 8);
  assert.ok(placement.height <= placement.maxHeight);
  assert.ok(Object.isFrozen(placement));
};

test('forms remain below a visible trigger and preserve requested gallery/layout widths when there is room', () => {
  for (const width of [360, 430, 600]) {
    const result = resolveRibbonPopoverLayout(anchor, viewport, 320, width);
    inside(result, viewport);
    assert.equal(result.side, 'below');
    assert.equal(result.width, width);
    assert.ok(result.top >= anchor.top + anchor.height);
    assert.equal(result.height, 320);
  }
});
test('a form flips above a bottom trigger and clamps its right edge without losing its content height', () => {
  const bounds = { ...viewport, width: 900, height: 700 },
    trigger = { left: 850, top: 630, width: 40, height: 30 };
  const result = resolveRibbonPopoverLayout(trigger, bounds, 300, 430);
  inside(result, bounds);
  assert.equal(result.side, 'above');
  assert.ok(result.top + result.height <= trigger.top);
  assert.equal(result.height, 300);
});
test('short visible viewports center a tall form and retain scroll capacity instead of an unusably small anchored strip', () => {
  const bounds = { left: 40, top: 300, width: 320, height: 240 };
  const result = resolveRibbonPopoverLayout(
    { left: 140, top: 400, width: 70, height: 30 },
    bounds,
    900,
    600,
  );
  inside(result, bounds);
  assert.equal(result.side, 'centered');
  assert.ok(result.maxHeight >= 180);
  assert.ok(result.height < 900);
  assert.ok(result.width <= bounds.width - 16);
});
test('a large form stays anchored when a useful side exists, with bounded internal scrolling', () => {
  const result = resolveRibbonPopoverLayout(anchor, viewport, 2000, 600);
  inside(result, viewport);
  assert.equal(result.side, 'below');
  assert.ok(result.maxHeight >= 180);
  assert.ok(result.height < 2000);
});
test('offset, narrow and partially visible triggers still produce finite in-viewport controls', () => {
  for (const bounds of [
    { left: 50, top: 40, width: 200, height: 300 },
    { left: 100, top: 200, width: 360, height: 180 },
  ]) {
    for (const trigger of [
      { left: bounds.left - 10, top: bounds.top + 20, width: 30, height: 30 },
      {
        left: bounds.left + bounds.width - 10,
        top: bounds.top + bounds.height - 20,
        width: 30,
        height: 30,
      },
    ]) {
      const result = resolveRibbonPopoverLayout(trigger, bounds, 500, 600);
      inside(result, bounds);
      assert.ok(
        Object.values(result)
          .filter((value) => typeof value === 'number')
          .every(Number.isFinite),
      );
    }
  }
});
test('unavailable/nonfinite/overflowing geometry refuses placement rather than emitting CSS with invalid coordinates', () => {
  for (const invalid of [
    { ...anchor, left: NaN },
    { ...anchor, width: 0 },
    { ...anchor, top: 1000 },
    { ...anchor, left: Number.MAX_VALUE, width: Number.MAX_VALUE },
  ])
    assert.equal(resolveRibbonPopoverLayout(invalid, viewport, 200, 360), null);
  for (const invalid of [
    { ...viewport, width: 16 },
    { ...viewport, height: 0 },
    { ...viewport, height: Infinity },
  ])
    assert.equal(resolveRibbonPopoverLayout(anchor, invalid, 200, 360), null);
  for (const invalid of [NaN, Infinity, 0, -1]) {
    assert.equal(resolveRibbonPopoverLayout(anchor, viewport, invalid, 360), null);
    assert.equal(resolveRibbonPopoverLayout(anchor, viewport, 200, invalid), null);
  }
});
test('form Tab traverses interior fields natively and exits only at the two logical boundaries', () => {
  assert.equal(ribbonPopoverKeyAction('Tab', 1, 3), 'native');
  assert.equal(ribbonPopoverKeyAction('Tab', 1, 3, true), 'native');
  assert.equal(ribbonPopoverKeyAction('Tab', 2, 3), 'next-control');
  assert.equal(ribbonPopoverKeyAction('Tab', 0, 3, true), 'close-trigger');
  assert.equal(ribbonPopoverKeyAction('Tab', -1, 3), 'native');
  assert.equal(ribbonPopoverKeyAction('Tab', -1, 0), 'next-control');
  assert.equal(ribbonPopoverKeyAction('Tab', -1, 0, true), 'close-trigger');
});
test('Escape returns to the trigger while caret/selection and activation keys retain native field behavior', () => {
  assert.equal(ribbonPopoverKeyAction('Escape', 1, 3), 'close-trigger');
  for (const key of [
    'ArrowLeft',
    'ArrowRight',
    'ArrowUp',
    'ArrowDown',
    'Home',
    'End',
    'Enter',
    ' ',
  ])
    assert.equal(ribbonPopoverKeyAction(key, 1, 3), 'native');
  assert.equal(ribbonPopoverKeyAction('Tab', 3, 3), 'native');
  assert.equal(ribbonPopoverKeyAction('Tab', 0, -1), 'native');
});
