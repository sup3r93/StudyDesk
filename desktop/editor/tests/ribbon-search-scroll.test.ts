import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import { findScrollOffset } from '../src/ribbon-search-scroll.ts';

const viewport = { left: 100, top: 200, right: 700, bottom: 600 };

test('a search caret above the paper scrolls back to its line while an already visible one stays put', () => {
  assert.deepEqual(findScrollOffset({ left: 200, right: 200, top: -50, bottom: -30 }, viewport), {
    left: 0,
    top: -262,
  });
  assert.deepEqual(findScrollOffset({ left: 200, right: 200, top: 250, bottom: 270 }, viewport), {
    left: 0,
    top: 0,
  });
});

test('a line below the viewport moves only enough to reveal its bottom and margin', () => {
  assert.deepEqual(findScrollOffset({ left: 200, right: 200, top: 900, bottom: 920 }, viewport), {
    left: 0,
    top: 332,
  });
});

test('horizontal zoom overflow is handled independently from vertical paper navigation', () => {
  assert.deepEqual(findScrollOffset({ left: 950, right: 950, top: 250, bottom: 270 }, viewport), {
    left: 262,
    top: 0,
  });
  assert.deepEqual(findScrollOffset({ left: -100, right: -100, top: 900, bottom: 920 }, viewport), {
    left: -212,
    top: 332,
  });
});

test('offset and tiny viewports keep a useful finite margin instead of demanding twelve pixels per side', () => {
  const result = findScrollOffset(
    { left: 10, right: 10, top: 10, bottom: 11 },
    { left: 20, right: 24, top: 30, bottom: 34 },
  );
  assert.deepEqual(result, { left: -11, top: -21 });
  assert.ok(Object.isFrozen(result));
});

test('an oversized selected line prefers its start rather than oscillating between its two edges', () => {
  assert.deepEqual(findScrollOffset({ left: 200, right: 900, top: 250, bottom: 900 }, viewport), {
    left: 88,
    top: 38,
  });
});

test('invalid coordinates refuse scrolling rather than writing nonfinite offsets', () => {
  for (const target of [
    { left: NaN, right: 300, top: 250, bottom: 270 },
    { left: 300, right: 200, top: 250, bottom: 270 },
    { left: 200, right: Infinity, top: 250, bottom: 270 },
    { left: -Number.MAX_VALUE, right: Number.MAX_VALUE, top: 250, bottom: 270 },
  ])
    assert.equal(findScrollOffset(target, viewport), null);
  assert.equal(
    findScrollOffset(
      { left: 200, right: 200, top: 250, bottom: 270 },
      { ...viewport, bottom: 200 },
    ),
    null,
  );
});
