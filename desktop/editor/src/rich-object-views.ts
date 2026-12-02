import { planDrawingGeometry, planTextBoxGeometry, validateDrawing } from './drawing-model';
import type { DrawingAlignment, DrawingPrimitive, GeometryPaint } from './drawing-model';
import {
  equationFunctions,
  equationSymbols,
  equationToText,
  serializeEquation,
} from './equation-model';
import type { Equation, EquationExpression, EquationOperator } from './equation-model';
import type { Translate } from './study-templates';

export interface RichObjectBounds {
  readonly widthUm: number;
  readonly heightUm: number;
}

export interface TextBoxView {
  readonly dom: HTMLElement;
  readonly contentDOM: HTMLElement;
}

const svgNamespace = 'http://www.w3.org/2000/svg';
const mathNamespace = 'http://www.w3.org/1998/Math/MathML';
type MathTag =
  'math' | 'mrow' | 'mfrac' | 'msqrt' | 'msub' | 'msup' | 'msubsup' | 'mi' | 'mn' | 'mo';
type SvgNumericAttribute =
  | 'x'
  | 'y'
  | 'width'
  | 'height'
  | 'cx'
  | 'cy'
  | 'rx'
  | 'ry'
  | 'x1'
  | 'y1'
  | 'x2'
  | 'y2'
  | 'stroke-width';
const operatorGlyphs: Readonly<Record<EquationOperator, string>> = Object.freeze({
  '+': '+',
  '-': '−',
  '*': '×',
  '/': '/',
  '=': '=',
  '!=': '≠',
  '<': '<',
  '<=': '≤',
  '>': '>',
  '>=': '≥',
});

/** Prepare a detached semantic figure only; no editor node, listener or document update is registered. */
export function createDrawingView(
  data: unknown,
  translate: Translate,
  bounds?: RichObjectBounds,
): HTMLElement {
  validateDrawing(data);
  const plan = planDrawingGeometry(data);
  const size = displaySize(plan.widthUm, plan.heightUm, readBounds(bounds));
  const label = translate(`editor.drawing.kind.${data.kind}`);
  const figure = document.createElement('figure');
  figure.className = 'rich-object-view rich-drawing';
  figure.contentEditable = 'false';
  figure.setAttribute('aria-label', label);
  flowFrame(figure, size.widthUm, plan.alignment);

  const svg = document.createElementNS(svgNamespace, 'svg');
  svg.setAttribute('viewBox', `0 0 ${plan.widthUm} ${plan.heightUm}`);
  svg.setAttribute('width', millimeters(size.widthUm));
  svg.setAttribute('height', millimeters(size.heightUm));
  svg.setAttribute('preserveAspectRatio', 'xMidYMid meet');
  svg.setAttribute('aria-hidden', 'true');
  svg.setAttribute('focusable', 'false');
  svg.style.display = 'block';
  svg.style.maxWidth = '100%';
  for (const primitive of plan.primitives) svg.append(svgPrimitive(primitive));
  const caption = document.createElement('figcaption');
  caption.className = 'rich-object-caption';
  const name = document.createElement('span');
  name.className = 'rich-object-label';
  name.textContent = label;
  const text = document.createElement('p');
  text.className = 'rich-drawing-text';
  // Semantic text is always present outside SVG, independently of any inside-shape fitting policy.
  text.textContent = plan.text;
  preserveLiteralFlow(text);
  caption.append(name, text);
  preserveLiteralFlow(caption);
  figure.append(svg, caption);
  return figure;
}

/** Use only the validated equation grammar; MathML is constructed, never parsed from source or markup. */
export function createEquationView(equation: unknown, translate: Translate): HTMLElement {
  // The shared serializer validates source/AST correspondence and returns a bounded canonical projection.
  // Render that closed snapshot, not an externally mutable input object after its validation.
  const canonical = JSON.parse(serializeEquation(equation)) as Equation;
  const plain = equationToText(canonical);
  const label = translate('editor.equation.label');
  const math = mathElement('math', renderMath(canonical.expression));
  math.setAttribute('display', 'block');
  math.setAttribute('aria-label', plain);
  math.style.maxWidth = '100%';
  math.style.overflowX = 'auto';
  const figure = document.createElement('figure');
  figure.className = 'rich-object-view rich-equation';
  figure.contentEditable = 'false';
  figure.setAttribute('aria-label', label);
  figure.style.minWidth = '0';
  figure.style.maxWidth = '100%';
  const caption = document.createElement('figcaption');
  caption.className = 'rich-object-caption';
  const name = document.createElement('span');
  name.className = 'rich-object-label';
  name.textContent = label;
  const fallback = document.createElement('code');
  fallback.className = 'rich-equation-plain';
  fallback.textContent = plain;
  fallback.style.display = 'block';
  preserveLiteralFlow(fallback);
  caption.append(name, fallback);
  preserveLiteralFlow(caption);
  figure.append(math, caption);
  return figure;
}

/** Return an expanding ordinary-content slot, never a fixed-height crop, image or synthesized body. */
export function createTextBoxView(
  layout: unknown,
  translate: Translate,
  bounds?: RichObjectBounds,
): TextBoxView {
  const plan = planTextBoxGeometry(layout);
  const size = displaySize(plan.widthUm, plan.minHeightUm, readBounds(bounds));
  const paint = plan.minimumFrame.paint;
  const borderUm = paint.strokeWidthUm * size.scale;
  const insetUm = plan.contentInsets.topUm * size.scale;
  const dom = document.createElement('section');
  dom.className = 'rich-object-view rich-text-box';
  dom.setAttribute('role', 'group');
  dom.setAttribute('aria-label', translate('editor.textBox.label'));
  flowFrame(dom, size.widthUm, plan.alignment);
  dom.style.boxSizing = 'border-box';
  dom.style.minHeight = millimeters(size.heightUm);
  dom.style.borderStyle = 'solid';
  dom.style.borderWidth = millimeters(borderUm);
  dom.style.borderColor = color(paint.strokeColor);
  dom.style.backgroundColor = paint.fillColor === null ? 'transparent' : color(paint.fillColor);
  // Odd stroke widths add the plan's conservative micrometer to padding rather than reducing content.
  dom.style.padding = millimeters(insetUm - borderUm);
  dom.style.height = 'auto';
  dom.style.maxHeight = 'none';
  dom.style.overflow = 'visible';
  const contentDOM = document.createElement('div');
  contentDOM.className = 'rich-text-box-content';
  contentDOM.style.minWidth = '0';
  contentDOM.style.minHeight = millimeters(Math.max(0, size.heightUm - 2 * insetUm));
  contentDOM.style.height = 'auto';
  contentDOM.style.maxHeight = 'none';
  contentDOM.style.overflow = 'visible';
  contentDOM.style.overflowWrap = 'anywhere';
  dom.append(contentDOM);
  // The future schema/node view owns ordinary child blocks, editability and pagination. No payload is inserted here.
  return Object.freeze({ dom, contentDOM });
}

function svgPrimitive(primitive: DrawingPrimitive): SVGElement {
  let element: SVGElement;
  switch (primitive.type) {
    case 'rect':
      element = document.createElementNS(svgNamespace, 'rect');
      numeric(element, 'x', primitive.xUm);
      numeric(element, 'y', primitive.yUm);
      numeric(element, 'width', primitive.widthUm);
      numeric(element, 'height', primitive.heightUm);
      break;
    case 'ellipse':
      element = document.createElementNS(svgNamespace, 'ellipse');
      numeric(element, 'cx', primitive.cxUm);
      numeric(element, 'cy', primitive.cyUm);
      numeric(element, 'rx', primitive.rxUm);
      numeric(element, 'ry', primitive.ryUm);
      break;
    case 'line':
      element = document.createElementNS(svgNamespace, 'line');
      numeric(element, 'x1', primitive.x1Um);
      numeric(element, 'y1', primitive.y1Um);
      numeric(element, 'x2', primitive.x2Um);
      numeric(element, 'y2', primitive.y2Um);
      break;
    case 'polygon':
      element = document.createElementNS(svgNamespace, 'polygon');
      element.setAttribute(
        'points',
        primitive.points
          .map((point) => `${coordinate(point.xUm)},${coordinate(point.yUm)}`)
          .join(' '),
      );
      break;
    default:
      return unsupported();
  }
  svgPaint(element, primitive.paint);
  return element;
}

function svgPaint(element: SVGElement, paint: GeometryPaint): void {
  numeric(element, 'stroke-width', paint.strokeWidthUm);
  element.setAttribute('stroke', color(paint.strokeColor));
  element.setAttribute('fill', paint.fillColor === null ? 'none' : color(paint.fillColor));
  if ((paint.lineCap !== 'butt' && paint.lineCap !== 'round') || paint.lineJoin !== 'round')
    unsupported();
  element.setAttribute('stroke-linecap', paint.lineCap);
  element.setAttribute('stroke-linejoin', paint.lineJoin);
}

function renderMath(expression: EquationExpression): MathMLElement {
  switch (expression.kind) {
    case 'number':
      return mathToken('mn', expression.value);
    case 'identifier':
      return mathToken('mi', expression.value);
    case 'symbol':
      if (!Object.hasOwn(equationSymbols, expression.name)) return unsupported();
      return mathToken(
        expression.name === 'sum' || expression.name === 'integral' ? 'mo' : 'mi',
        equationSymbols[expression.name],
      );
    case 'unary':
      return mathElement(
        'mrow',
        mathToken('mo', operator(expression.operator)),
        renderMath(expression.operand),
      );
    case 'binary':
      return mathElement(
        'mrow',
        renderMath(expression.left),
        mathToken('mo', operator(expression.operator)),
        renderMath(expression.right),
      );
    case 'group': {
      if (expression.delimiter !== 'parentheses' && expression.delimiter !== 'braces')
        return unsupported();
      const left = expression.delimiter === 'parentheses' ? '(' : '{';
      const right = expression.delimiter === 'parentheses' ? ')' : '}';
      return mathElement(
        'mrow',
        mathToken('mo', left),
        renderMath(expression.expression),
        mathToken('mo', right),
      );
    }
    case 'fraction':
      return mathElement(
        'mfrac',
        renderMath(expression.numerator),
        renderMath(expression.denominator),
      );
    case 'root':
      return mathElement('msqrt', renderMath(expression.radicand));
    case 'script':
      if (expression.subscript !== undefined && expression.superscript !== undefined)
        return mathElement(
          'msubsup',
          renderMath(expression.base),
          renderMath(expression.subscript),
          renderMath(expression.superscript),
        );
      if (expression.subscript !== undefined)
        return mathElement('msub', renderMath(expression.base), renderMath(expression.subscript));
      if (expression.superscript !== undefined)
        return mathElement('msup', renderMath(expression.base), renderMath(expression.superscript));
      return unsupported();
    case 'factorial':
      return mathElement('mrow', renderMath(expression.operand), mathToken('mo', '!'));
    case 'call': {
      if (!equationFunctions.includes(expression.name)) return unsupported();
      const name = mathToken('mi', expression.name);
      name.setAttribute('mathvariant', 'normal');
      return mathElement(
        'mrow',
        name,
        mathToken('mo', '('),
        renderMath(expression.argument),
        mathToken('mo', ')'),
      );
    }
    default:
      return unsupported();
  }
}

function mathElement(tag: MathTag, ...children: MathMLElement[]): MathMLElement {
  const element = document.createElementNS(mathNamespace, tag);
  element.append(...children);
  return element;
}

function mathToken(tag: 'mi' | 'mn' | 'mo', value: string): MathMLElement {
  const element = mathElement(tag);
  element.textContent = value;
  return element;
}

function operator(value: EquationOperator): string {
  if (!Object.hasOwn(operatorGlyphs, value)) return unsupported();
  return operatorGlyphs[value];
}

function readBounds(value: unknown): RichObjectBounds | undefined {
  if (value === undefined) return undefined;
  if (!value || typeof value !== 'object' || Array.isArray(value)) return unsupported();
  const prototype = Object.getPrototypeOf(value);
  if (prototype !== Object.prototype && prototype !== null) return unsupported();
  if (Reflect.ownKeys(value).length !== 2) return unsupported();
  const dimensions: number[] = [];
  for (const key of ['widthUm', 'heightUm']) {
    const field = Object.getOwnPropertyDescriptor(value, key);
    if (
      !field ||
      !Object.hasOwn(field, 'value') ||
      !field.enumerable ||
      typeof field.value !== 'number' ||
      !Number.isSafeInteger(field.value) ||
      field.value < 1 ||
      field.value > 600_000
    )
      return unsupported();
    dimensions.push(field.value);
  }
  return Object.freeze({ widthUm: dimensions[0]!, heightUm: dimensions[1]! });
}

function displaySize(
  widthUm: number,
  heightUm: number,
  bounds?: RichObjectBounds,
): Readonly<{ widthUm: number; heightUm: number; scale: number }> {
  const scale = bounds ? Math.min(1, bounds.widthUm / widthUm, bounds.heightUm / heightUm) : 1;
  // A viewBox with meet preserves vector proportions even when physical box edges round down by <1um.
  return Object.freeze({
    widthUm: Math.max(1, Math.floor(widthUm * scale)),
    heightUm: Math.max(1, Math.floor(heightUm * scale)),
    scale,
  });
}

function flowFrame(element: HTMLElement, widthUm: number, alignment: DrawingAlignment): void {
  if (alignment !== 'left' && alignment !== 'center' && alignment !== 'right') unsupported();
  element.style.width = millimeters(widthUm);
  element.style.maxWidth = '100%';
  element.style.minWidth = '0';
  element.style.marginInlineStart = alignment === 'left' ? '0' : 'auto';
  element.style.marginInlineEnd = alignment === 'right' ? '0' : 'auto';
}

function preserveLiteralFlow(element: HTMLElement): void {
  element.style.whiteSpace = 'pre-wrap';
  element.style.overflowWrap = 'anywhere';
  element.style.height = 'auto';
  element.style.maxHeight = 'none';
  element.style.overflow = 'visible';
}

function numeric(element: SVGElement, name: SvgNumericAttribute, value: number): void {
  element.setAttribute(name, coordinate(value));
}

function coordinate(value: number): string {
  if (!Number.isSafeInteger(value) || value < 0) return unsupported();
  return String(value);
}

function color(value: string): string {
  if (typeof value !== 'string' || value.length !== 7 || !/^#[0-9a-f]{6}$/i.test(value))
    return unsupported();
  return value;
}

function millimeters(value: number): string {
  if (!Number.isFinite(value) || value < 0 || value > 600_000) return unsupported();
  return `${value / 1000}mm`;
}

function unsupported(): never {
  throw new Error('Unsupported rich object view data.');
}
