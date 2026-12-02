/** Inert future-document data only: this module registers no editor node, renderer or command. */
export const drawingKinds = Object.freeze([
  'rectangle',
  'ellipse',
  'triangle',
  'line',
  'arrow',
] as const);
export type DrawingKind = (typeof drawingKinds)[number];
export type DrawingAlignment = 'left' | 'center' | 'right';

export const drawingLimits = Object.freeze({
  minimumDimensionUm: 10_000,
  maximumDimensionUm: 300_000,
  maximumStrokeUm: 5_000,
  maximumTextScalars: 2_000,
  maximumPaddingUm: 10_000,
  minimumTextBoxContentUm: 2_000,
});

interface DrawingAppearance {
  readonly strokeWidthUm: number;
  readonly strokeColor: string;
  readonly fillColor: string | null;
}

export interface DrawingData extends DrawingAppearance {
  readonly kind: DrawingKind;
  readonly alignment: DrawingAlignment;
  readonly widthUm: number;
  readonly heightUm: number;
  /** Semantic literal text: future renderers must preserve all of it, never clip or rasterize it. */
  readonly text: string;
}

/** Future textBox node attributes; ordinary rich-text blocks belong in node.content, never here. */
export interface TextBoxLayout extends DrawingAppearance {
  readonly alignment: DrawingAlignment;
  readonly widthUm: number;
  /** A lower bound in the document flow, not a crop height or maximum content height. */
  readonly minHeightUm: number;
  readonly paddingUm: number;
}

export interface GeometryPoint {
  readonly xUm: number;
  readonly yUm: number;
}

export interface GeometryPaint extends DrawingAppearance {
  readonly lineCap: 'butt' | 'round';
  readonly lineJoin: 'round';
}

export interface RectanglePrimitive {
  readonly type: 'rect';
  readonly xUm: number;
  readonly yUm: number;
  readonly widthUm: number;
  readonly heightUm: number;
  readonly paint: GeometryPaint;
}

export type DrawingPrimitive =
  | RectanglePrimitive
  | {
      readonly type: 'ellipse';
      readonly cxUm: number;
      readonly cyUm: number;
      readonly rxUm: number;
      readonly ryUm: number;
      readonly paint: GeometryPaint;
    }
  | {
      readonly type: 'polygon';
      readonly points: readonly [GeometryPoint, GeometryPoint, GeometryPoint];
      readonly paint: GeometryPaint;
    }
  | {
      readonly type: 'line';
      readonly x1Um: number;
      readonly y1Um: number;
      readonly x2Um: number;
      readonly y2Um: number;
      readonly paint: GeometryPaint;
    };

export interface DrawingGeometryPlan {
  readonly widthUm: number;
  readonly heightUm: number;
  readonly alignment: DrawingAlignment;
  readonly primitives: readonly DrawingPrimitive[];
  /** Full literal text, separate from geometry: no font metrics, fitting or clipping are implied. */
  readonly text: string;
}

export interface TextBoxGeometryPlan {
  readonly widthUm: number;
  readonly minHeightUm: number;
  readonly alignment: DrawingAlignment;
  /** Only the minimum frame; a future ordinary-content layout must expand it as content grows. */
  readonly minimumFrame: RectanglePrimitive;
  readonly contentInsets: Readonly<{
    topUm: number;
    rightUm: number;
    bottomUm: number;
    leftUm: number;
  }>;
  readonly minimumContentSize: Readonly<{ widthUm: number; minHeightUm: number }>;
}

const appearanceFields = ['strokeWidthUm', 'strokeColor', 'fillColor'] as const;
const drawingFields = ['kind', 'alignment', 'widthUm', 'heightUm', ...appearanceFields, 'text'];
const textBoxFields = ['alignment', 'widthUm', 'minHeightUm', ...appearanceFields, 'paddingUm'];

/** Accept exactly the inert drawing grammar, without coercion, defaults or input mutation. */
export function validateDrawing(value: unknown): asserts value is DrawingData {
  exactRecord(value, drawingFields);
  if (!drawingKinds.some((kind) => kind === value.kind)) invalid();
  dimensions(value, 'heightUm');
  appearance(value);
  if (
    (value.kind === 'line' || value.kind === 'arrow') &&
    (value.strokeWidthUm === 0 || value.fillColor !== null)
  )
    invalid();
  literalText(value.text);
}

/** Validate only a future container's frame; its ordinary content requires the future document schema. */
export function validateTextBoxLayout(value: unknown): asserts value is TextBoxLayout {
  exactRecord(value, textBoxFields);
  dimensions(value, 'minHeightUm');
  appearance(value);
  integer(value.paddingUm, 0, drawingLimits.maximumPaddingUm);
  const inset = 2 * Math.ceil(Number(value.strokeWidthUm) / 2) + Number(value.paddingUm);
  if (
    Number(value.widthUm) - 2 * inset < drawingLimits.minimumTextBoxContentUm ||
    Number(value.minHeightUm) - 2 * inset < drawingLimits.minimumTextBoxContentUm
  )
    invalid();
}

/** Project only semantic user text; no generated markup, translated label or fake image replaces it. */
export function drawingToText(value: unknown): string {
  validateDrawing(value);
  return value.text;
}

/** Generate controlled primitive coordinates in micrometers; never accept SVG paths or attribute bags. */
export function planDrawingGeometry(value: unknown): DrawingGeometryPlan {
  validateDrawing(value);
  const { widthUm, heightUm } = value;
  const inset = Math.ceil(value.strokeWidthUm / 2);
  const innerWidth = widthUm - 2 * inset;
  const innerHeight = heightUm - 2 * inset;
  const centerX = Math.floor(widthUm / 2);
  const centerY = Math.floor(heightUm / 2);
  const endX = widthUm - inset;
  const endY = heightUm - inset;
  const primitives: DrawingPrimitive[] = [];
  const paint = geometryPaint(value);
  if (value.kind === 'rectangle') primitives.push(rectangle(widthUm, heightUm, value));
  else if (value.kind === 'ellipse') {
    const rx = Math.floor(innerWidth / 2);
    const ry = Math.floor(innerHeight / 2);
    primitives.push(
      Object.freeze({
        type: 'ellipse',
        cxUm: inset + rx,
        cyUm: inset + ry,
        rxUm: rx,
        ryUm: ry,
        paint,
      }),
    );
  } else if (value.kind === 'triangle') {
    primitives.push(polygon([point(centerX, inset), point(endX, endY), point(inset, endY)], paint));
  } else {
    const headLength = Math.min(15_000, Math.floor(innerWidth / 3));
    const halfHeadHeight = Math.min(10_000, Math.floor(innerHeight / 3));
    const shaftEnd = value.kind === 'arrow' ? endX - headLength : endX;
    primitives.push(
      Object.freeze({
        type: 'line',
        x1Um: inset,
        y1Um: centerY,
        x2Um: shaftEnd,
        y2Um: centerY,
        paint: geometryPaint(value, value.kind === 'arrow' ? 'butt' : 'round'),
      }),
    );
    if (value.kind === 'arrow')
      primitives.push(
        polygon(
          [
            point(endX, centerY),
            point(shaftEnd, centerY - halfHeadHeight),
            point(shaftEnd, centerY + halfHeadHeight),
          ],
          geometryPaint({
            strokeWidthUm: 0,
            strokeColor: value.strokeColor,
            fillColor: value.strokeColor,
          }),
        ),
      );
  }
  return Object.freeze({
    widthUm,
    heightUm,
    alignment: value.alignment,
    primitives: Object.freeze(primitives),
    text: value.text,
  });
}

/** Plan the minimum frame and safe content insets, not the height of unmeasured ordinary content. */
export function planTextBoxGeometry(value: unknown): TextBoxGeometryPlan {
  validateTextBoxLayout(value);
  const inset = 2 * Math.ceil(value.strokeWidthUm / 2) + value.paddingUm;
  return Object.freeze({
    widthUm: value.widthUm,
    minHeightUm: value.minHeightUm,
    alignment: value.alignment,
    minimumFrame: rectangle(value.widthUm, value.minHeightUm, value),
    contentInsets: Object.freeze({ topUm: inset, rightUm: inset, bottomUm: inset, leftUm: inset }),
    minimumContentSize: Object.freeze({
      widthUm: value.widthUm - 2 * inset,
      minHeightUm: value.minHeightUm - 2 * inset,
    }),
  });
}

function exactRecord(
  value: unknown,
  fields: readonly string[],
): asserts value is Record<string, unknown> {
  if (!value || typeof value !== 'object' || Array.isArray(value)) invalid();
  const prototype = Object.getPrototypeOf(value);
  if (prototype !== Object.prototype && prototype !== null) invalid();
  if (Reflect.ownKeys(value).length !== fields.length) invalid();
  for (const field of fields) {
    const descriptor = Object.getOwnPropertyDescriptor(value, field);
    if (!descriptor || !Object.hasOwn(descriptor, 'value') || !descriptor.enumerable) invalid();
  }
}

function dimensions(value: Record<string, unknown>, height: 'heightUm' | 'minHeightUm'): void {
  if (typeof value.alignment !== 'string' || !['left', 'center', 'right'].includes(value.alignment))
    invalid();
  integer(value.widthUm, drawingLimits.minimumDimensionUm, drawingLimits.maximumDimensionUm);
  integer(value[height], drawingLimits.minimumDimensionUm, drawingLimits.maximumDimensionUm);
}

function appearance(value: Record<string, unknown>): void {
  integer(value.strokeWidthUm, 0, drawingLimits.maximumStrokeUm);
  if (
    typeof value.strokeColor !== 'string' ||
    value.strokeColor.length !== 7 ||
    !/^#[0-9a-f]{6}$/i.test(value.strokeColor)
  )
    invalid();
  if (
    value.fillColor !== null &&
    (typeof value.fillColor !== 'string' ||
      value.fillColor.length !== 7 ||
      !/^#[0-9a-f]{6}$/i.test(value.fillColor))
  )
    invalid();
}

function integer(value: unknown, minimum: number, maximum: number): void {
  if (
    typeof value !== 'number' ||
    !Number.isSafeInteger(value) ||
    value < minimum ||
    value > maximum
  )
    invalid();
}

function literalText(value: unknown): void {
  if (typeof value !== 'string' || value.length > drawingLimits.maximumTextScalars * 2) invalid();
  let count = 0;
  for (const character of value) {
    const scalar = character.codePointAt(0)!;
    if (
      ++count > drawingLimits.maximumTextScalars ||
      (scalar >= 0xd800 && scalar <= 0xdfff) ||
      (scalar < 0x20 && scalar !== 0x09 && scalar !== 0x0a && scalar !== 0x0d) ||
      scalar === 0x7f
    )
      invalid();
  }
}

function geometryPaint(
  value: DrawingAppearance,
  lineCap: 'butt' | 'round' = 'round',
): GeometryPaint {
  return Object.freeze({
    strokeWidthUm: value.strokeWidthUm,
    strokeColor: value.strokeColor,
    fillColor: value.fillColor,
    lineCap,
    lineJoin: 'round',
  });
}

function rectangle(
  widthUm: number,
  heightUm: number,
  appearance: DrawingAppearance,
): RectanglePrimitive {
  const inset = Math.ceil(appearance.strokeWidthUm / 2);
  return Object.freeze({
    type: 'rect',
    xUm: inset,
    yUm: inset,
    widthUm: widthUm - 2 * inset,
    heightUm: heightUm - 2 * inset,
    paint: geometryPaint(appearance),
  });
}

function point(xUm: number, yUm: number): GeometryPoint {
  return Object.freeze({ xUm, yUm });
}

function polygon(
  points: [GeometryPoint, GeometryPoint, GeometryPoint],
  paint: GeometryPaint,
): DrawingPrimitive {
  return Object.freeze({ type: 'polygon', points: Object.freeze(points), paint });
}

function invalid(): never {
  throw new Error('Unsupported drawing data.');
}
