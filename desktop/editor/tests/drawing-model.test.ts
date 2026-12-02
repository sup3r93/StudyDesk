import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
import {
  drawingKinds,
  drawingLimits,
  drawingToText,
  planDrawingGeometry,
  planTextBoxGeometry,
  validateDrawing,
  validateTextBoxLayout,
} from '../src/drawing-model.ts';
import type {
  DrawingData,
  DrawingKind,
  DrawingPrimitive,
  TextBoxLayout,
} from '../src/drawing-model.ts';

function drawing(
  kind: DrawingKind = 'rectangle',
  overrides: Partial<DrawingData> = {},
): DrawingData {
  return {
    kind,
    alignment: 'center',
    widthUm: 120_000,
    heightUm: 80_000,
    strokeWidthUm: 2_000,
    strokeColor: '#123aBc',
    fillColor: kind === 'line' || kind === 'arrow' ? null : '#FfEeDD',
    text: 'Literal Ω🧪\nsecond line',
    ...overrides,
  };
}

function textBox(overrides: Partial<TextBoxLayout> = {}): TextBoxLayout {
  return {
    alignment: 'left',
    widthUm: 100_000,
    minHeightUm: 50_000,
    strokeWidthUm: 2_000,
    strokeColor: '#223344',
    fillColor: null,
    paddingUm: 3_000,
    ...overrides,
  };
}

/** Bound the painted extent, not only the primitive's centerline coordinates. */
function paintedBounds(primitive: DrawingPrimitive): {
  left: number;
  top: number;
  right: number;
  bottom: number;
} {
  const radius = primitive.paint.strokeWidthUm / 2;
  if (primitive.type === 'rect')
    return {
      left: primitive.xUm - radius,
      top: primitive.yUm - radius,
      right: primitive.xUm + primitive.widthUm + radius,
      bottom: primitive.yUm + primitive.heightUm + radius,
    };
  if (primitive.type === 'ellipse')
    return {
      left: primitive.cxUm - primitive.rxUm - radius,
      top: primitive.cyUm - primitive.ryUm - radius,
      right: primitive.cxUm + primitive.rxUm + radius,
      bottom: primitive.cyUm + primitive.ryUm + radius,
    };
  if (primitive.type === 'polygon')
    return {
      left: Math.min(...primitive.points.map((point) => point.xUm)) - radius,
      top: Math.min(...primitive.points.map((point) => point.yUm)) - radius,
      right: Math.max(...primitive.points.map((point) => point.xUm)) + radius,
      bottom: Math.max(...primitive.points.map((point) => point.yUm)) + radius,
    };
  const cap = primitive.paint.lineCap === 'round' ? radius : 0;
  return {
    left: primitive.x1Um - cap,
    top: primitive.y1Um - radius,
    right: primitive.x2Um + cap,
    bottom: primitive.y2Um + radius,
  };
}

test('all five drawing kinds survive JSON roundtrip without changing semantic text or color spelling', () => {
  for (const kind of drawingKinds) {
    const source = Object.freeze(
      drawing(kind, { text: '  <svg onload="literal"> Ω🧪\t\r\n & final  ' }),
    );
    const raw = JSON.stringify(source);
    const reopened: unknown = JSON.parse(raw);
    validateDrawing(reopened);
    assert.deepEqual(reopened, source);
    assert.equal(drawingToText(reopened), source.text);
    assert.equal(planDrawingGeometry(reopened).text, source.text);
    assert.equal(JSON.stringify(source), raw);
  }
});

test('rectangle, ellipse and triangle have distinct physical geometry rather than a shared placeholder frame', () => {
  const rectangle = planDrawingGeometry(drawing()).primitives[0]!;
  assert.equal(rectangle.type, 'rect');
  if (rectangle.type !== 'rect') assert.fail('Expected a rectangle.');
  assert.deepEqual(
    [rectangle.xUm, rectangle.yUm, rectangle.widthUm, rectangle.heightUm],
    [1000, 1000, 118000, 78000],
  );
  const ellipse = planDrawingGeometry(drawing('ellipse')).primitives[0]!;
  assert.equal(ellipse.type, 'ellipse');
  if (ellipse.type !== 'ellipse') assert.fail('Expected an ellipse.');
  assert.deepEqual(
    [ellipse.cxUm, ellipse.cyUm, ellipse.rxUm, ellipse.ryUm],
    [60000, 40000, 59000, 39000],
  );
  const triangle = planDrawingGeometry(drawing('triangle')).primitives[0]!;
  assert.equal(triangle.type, 'polygon');
  if (triangle.type !== 'polygon') assert.fail('Expected a triangle.');
  assert.deepEqual(triangle.points, [
    { xUm: 60000, yUm: 1000 },
    { xUm: 119000, yUm: 79000 },
    { xUm: 1000, yUm: 79000 },
  ]);
});

test('arrow head points right and attaches to its shaft without SVG marker references', () => {
  const plan = planDrawingGeometry(drawing('arrow'));
  assert.equal(plan.primitives.length, 2);
  const [shaft, head] = plan.primitives;
  if (shaft?.type !== 'line' || head?.type !== 'polygon')
    assert.fail('Expected a shaft and filled triangle.');
  assert.deepEqual([shaft.x1Um, shaft.y1Um, shaft.x2Um, shaft.y2Um], [1000, 40000, 104000, 40000]);
  assert.equal(shaft.paint.lineCap, 'butt');
  assert.deepEqual(head.points, [
    { xUm: 119000, yUm: 40000 },
    { xUm: 104000, yUm: 30000 },
    { xUm: 104000, yUm: 50000 },
  ]);
  assert.equal(head.paint.fillColor, '#123aBc');
  assert.equal(head.paint.strokeWidthUm, 0);
  const line = planDrawingGeometry(drawing('line'));
  assert.equal(line.primitives.length, 1);
  assert.equal(line.primitives[0]?.type, 'line');
});

test('paint including round joins and caps stays within minimum, maximum and odd-sized viewports', () => {
  for (const kind of drawingKinds) {
    for (const [widthUm, heightUm] of [
      [10000, 10000],
      [300000, 300000],
      [10001, 299999],
    ]) {
      for (const strokeWidthUm of [1, 2001, 5000]) {
        const plan = planDrawingGeometry(drawing(kind, { widthUm, heightUm, strokeWidthUm }));
        for (const primitive of plan.primitives) {
          const bounds = paintedBounds(primitive);
          assert.ok(bounds.left >= 0 && bounds.top >= 0);
          assert.ok(bounds.right <= widthUm && bounds.bottom <= heightUm);
          assert.ok(bounds.right > bounds.left && bounds.bottom > bounds.top);
          for (const value of Object.values(primitive).filter((entry) => typeof entry === 'number'))
            assert.ok(Number.isSafeInteger(value));
        }
      }
    }
  }
});

test('filled shapes accept a zero border and transparent fill while line and arrow require visible strokes', () => {
  for (const kind of ['rectangle', 'ellipse', 'triangle'] as const)
    validateDrawing(drawing(kind, { strokeWidthUm: 0, fillColor: null }));
  for (const kind of ['line', 'arrow'] as const) {
    assert.throws(() => validateDrawing(drawing(kind, { strokeWidthUm: 0 })));
    assert.throws(() => validateDrawing(drawing(kind, { fillColor: '#ffffff' })));
  }
});

test('physical bounds reject fractional, nonfinite, coerced and out-of-range numeric fields', () => {
  for (const key of ['widthUm', 'heightUm'] as const)
    for (const bad of [9999, 300001, 10000.5, NaN, Infinity, -Infinity, '120000', null])
      assert.throws(() => validateDrawing({ ...drawing(), [key]: bad }));
  for (const bad of [-1, 5001, 0.1, NaN, Infinity, '2000'])
    assert.throws(() => validateDrawing({ ...drawing(), strokeWidthUm: bad }));
});

test('only literal six-digit hex colors are accepted, never CSS, SVG or URL paint', () => {
  for (const bad of [
    'red',
    '#fff',
    '#11223344',
    '#123456\n',
    'url(https://example.test/x)',
    'var(--color)',
    '<svg>',
    { toString: () => '#123456' },
  ]) {
    assert.throws(() => validateDrawing({ ...drawing(), strokeColor: bad }));
    assert.throws(() => validateDrawing({ ...drawing(), fillColor: bad }));
  }
  assert.throws(() => validateDrawing({ ...drawing(), strokeColor: null }));
});

test('exact grammar rejects missing/unknown fields, extra symbol properties and non-data records', () => {
  for (const key of Object.keys(drawing())) {
    const missing: Record<string, unknown> = { ...drawing() };
    delete missing[key];
    assert.throws(() => validateDrawing(missing));
  }
  for (const extra of ['svg', 'html', 'css', 'url', 'xUm', 'wrap', 'onload', 'rotation'])
    assert.throws(() => validateDrawing({ ...drawing(), [extra]: '<literal>' }));
  assert.throws(() => validateDrawing({ ...drawing(), [Symbol('extra')]: true }));
  assert.throws(() =>
    validateDrawing(Object.assign(Object.create({ inherited: true }), drawing())),
  );
  assert.throws(() => validateDrawing({ ...drawing(), kind: 'textBox' }));
  assert.throws(() => validateDrawing({ ...drawing(), alignment: 'absolute' }));
  for (const bad of [null, [], 42, true, 'rectangle']) assert.throws(() => validateDrawing(bad));
  validateDrawing(Object.assign(Object.create(null), drawing()));
});

test('accessor and alignment objects are rejected without invoking their code or exposing content in errors', () => {
  let called = 0;
  const access = { ...drawing() };
  Object.defineProperty(access, 'text', {
    enumerable: true,
    get: () => {
      called++;
      return 'secret';
    },
  });
  assert.throws(() => validateDrawing(access), { message: 'Unsupported drawing data.' });
  assert.throws(() =>
    validateDrawing({
      ...drawing(),
      alignment: {
        toString: () => {
          called++;
          return 'left';
        },
      },
    }),
  );
  assert.equal(called, 0);
  assert.throws(
    () => drawingToText({ ...drawing(), text: 'private\0' }),
    (error: unknown) => error instanceof Error && !error.message.includes('private'),
  );
});

test('text limit counts Unicode scalars and retains literal whitespace, markup-looking text and astral symbols', () => {
  validateDrawing(drawing('rectangle', { text: '🧪'.repeat(drawingLimits.maximumTextScalars) }));
  assert.throws(() =>
    validateDrawing(
      drawing('rectangle', { text: '🧪'.repeat(drawingLimits.maximumTextScalars + 1) }),
    ),
  );
  assert.throws(() =>
    validateDrawing(
      drawing('rectangle', { text: 'a'.repeat(drawingLimits.maximumTextScalars + 1) }),
    ),
  );
  assert.equal(
    drawingToText(drawing('rectangle', { text: '\t\r\n<svg>literal & Ω🧪</svg>  ' })),
    '\t\r\n<svg>literal & Ω🧪</svg>  ',
  );
  for (let control = 0; control <= 0x1f; control++)
    if (![9, 10, 13].includes(control))
      assert.throws(() =>
        validateDrawing(drawing('rectangle', { text: String.fromCharCode(control) })),
      );
  for (const bad of ['\u007f', '\ud800', '\udfff', 'x\ud800y'])
    assert.throws(() => validateDrawing(drawing('rectangle', { text: bad })));
});

test('geometry output is deeply immutable, independent of input and preserves alignment without free positioning', () => {
  const input = { ...drawing(), alignment: 'right' as const };
  const plan = planDrawingGeometry(input);
  assert.equal(plan.alignment, 'right');
  assert.ok(Object.isFrozen(plan) && Object.isFrozen(plan.primitives));
  assert.ok(Object.isFrozen(plan.primitives[0]) && Object.isFrozen(plan.primitives[0]!.paint));
  input.text = 'changed later';
  input.widthUm = 200000;
  assert.equal(plan.text, 'Literal Ω🧪\nsecond line');
  assert.equal(plan.widthUm, 120000);
});

test('text box frame roundtrips as minimum-height attributes, never as drawing text or a cropped body', () => {
  const source = Object.freeze(textBox());
  const reopened: unknown = JSON.parse(JSON.stringify(source));
  validateTextBoxLayout(reopened);
  assert.deepEqual(reopened, source);
  const plan = planTextBoxGeometry(reopened);
  assert.equal(plan.minHeightUm, 50000);
  assert.equal(plan.minimumFrame.heightUm, 48000);
  assert.deepEqual(plan.contentInsets, {
    topUm: 5000,
    rightUm: 5000,
    bottomUm: 5000,
    leftUm: 5000,
  });
  assert.deepEqual(plan.minimumContentSize, { widthUm: 90000, minHeightUm: 40000 });
  assert.ok(Object.isFrozen(plan.contentInsets) && Object.isFrozen(plan.minimumContentSize));
  for (const extra of ['heightUm', 'text', 'content', 'html'])
    assert.throws(() => validateTextBoxLayout({ ...source, [extra]: 'not attributes' }));
  assert.throws(() => validateDrawing(source));
});

test('text box padding and border must leave a real minimum content area, including odd stroke widths', () => {
  validateTextBoxLayout(
    textBox({ widthUm: 10000, minHeightUm: 10000, strokeWidthUm: 2000, paddingUm: 2000 }),
  );
  assert.throws(() =>
    validateTextBoxLayout(textBox({ widthUm: 10000, strokeWidthUm: 2000, paddingUm: 2001 })),
  );
  assert.throws(() =>
    validateTextBoxLayout(textBox({ minHeightUm: 10000, strokeWidthUm: 2001, paddingUm: 2000 })),
  );
  for (const bad of [-1, 10001, 0.5, Infinity, '3000'])
    assert.throws(() => validateTextBoxLayout({ ...textBox(), paddingUm: bad }));
  const plan = planTextBoxGeometry(textBox({ strokeWidthUm: 2001, paddingUm: 0 }));
  assert.equal(plan.contentInsets.leftUm, 2002);
  assert.equal(plan.minimumContentSize.widthUm, 95996);
  const bounds = paintedBounds(plan.minimumFrame);
  assert.ok(
    bounds.left >= 0 &&
      bounds.top >= 0 &&
      bounds.right <= plan.widthUm &&
      bounds.bottom <= plan.minHeightUm,
  );
});
