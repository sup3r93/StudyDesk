import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import { resolveRibbonMenuLayout, ribbonMenuItemIndex } from '../src/ribbon-menu-layout.ts';

test('menu fits below its trigger without entering the toolbar layout', () => {
  const result = resolveRibbonMenuLayout(
    { left: 500, top: 60, width: 40, height: 32 },
    { left: 0, top: 0, width: 1000, height: 700 },
    220,
  );
  assert.deepEqual(result, {
    left: 500,
    top: 98,
    width: 260,
    height: 220,
    maxHeight: 594,
    side: 'below',
  });
});

test('menu flips above a bottom trigger and clamps its right edge', () => {
  const result = resolveRibbonMenuLayout(
    { left: 980, top: 650, width: 30, height: 30 },
    { left: 0, top: 0, width: 1024, height: 700 },
    220,
  );
  assert.ok(result);
  assert.equal(result.side, 'above');
  assert.equal(result.top, 424);
  assert.equal(result.left + result.width, 1016);
});

test('narrow and offset viewports retain padded finite menu bounds', () => {
  const viewport = { left: 50, top: 40, width: 200, height: 300 };
  const result = resolveRibbonMenuLayout(
    { left: 220, top: 60, width: 25, height: 30 },
    viewport,
    180,
  );
  assert.ok(result);
  assert.equal(result.width, 184);
  assert.equal(result.left, 58);
  assert.ok(result.top >= 48);
  assert.ok(result.top + result.height <= 332);
  assert.ok(
    Object.values(result)
      .filter((value) => typeof value === 'number')
      .every(Number.isFinite),
  );
});

test('tall translated content has an explicit scroll height instead of escaping the viewport', () => {
  const result = resolveRibbonMenuLayout(
    { left: 20, top: 80, width: 30, height: 32 },
    { left: 0, top: 0, width: 400, height: 200 },
    2000,
    900,
  );
  assert.ok(result);
  assert.equal(result.width, 280);
  assert.equal(result.height, 74);
  assert.equal(result.maxHeight, 74);
  assert.equal(result.top + result.height, 192);
});

test('invisible, nonfinite, overflowing and too-small geometry produces no placement', () => {
  const anchor = { left: 20, top: 30, width: 40, height: 30 };
  const viewport = { left: 0, top: 0, width: 1000, height: 700 };
  for (const invalid of [
    { ...anchor, left: NaN },
    { ...anchor, height: -1 },
    { ...anchor, width: 0 },
    { ...anchor, left: 2000 },
    { ...anchor, top: -100 },
    { ...anchor, left: Number.MAX_VALUE, width: Number.MAX_VALUE },
  ])
    assert.equal(resolveRibbonMenuLayout(invalid, viewport, 220), null);
  assert.equal(resolveRibbonMenuLayout(anchor, { ...viewport, width: 20 }, 220), null);
  assert.equal(resolveRibbonMenuLayout(anchor, { ...viewport, height: Infinity }, 220), null);
  assert.equal(resolveRibbonMenuLayout(anchor, viewport, NaN), null);
  assert.equal(resolveRibbonMenuLayout(anchor, viewport, 0), null);
});

test('menu roving keys wrap five choices and leave activation/Tab outside their policy', () => {
  assert.equal(ribbonMenuItemIndex('ArrowUp', 0, 5), 4);
  assert.equal(ribbonMenuItemIndex('ArrowDown', 4, 5), 0);
  assert.equal(ribbonMenuItemIndex('Home', 3, 5), 0);
  assert.equal(ribbonMenuItemIndex('End', 1, 5), 4);
  for (const key of ['Tab', 'Enter', 'Escape', ' '])
    assert.equal(ribbonMenuItemIndex(key, 2, 5), null);
  assert.equal(ribbonMenuItemIndex('ArrowDown', -1, 5), null);
  assert.equal(ribbonMenuItemIndex('ArrowDown', 0, 0), null);
});
