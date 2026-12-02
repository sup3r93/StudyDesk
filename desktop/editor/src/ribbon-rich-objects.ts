import type { Editor } from '@tiptap/core';
import {
  drawingKinds,
  drawingLimits,
  validateDrawing,
  validateTextBoxLayout,
} from './drawing-model';
import type { DrawingData, DrawingKind, TextBoxLayout } from './drawing-model';
import { EquationError, equationLimits, parseEquation, serializeEquation } from './equation-model';
import type { Equation } from './equation-model';
import { createDrawingView, createEquationView, createTextBoxView } from './rich-object-views';
import type { Translate } from './study-templates';
import { RibbonPopover } from './ribbon-popover';

export type RichObjectTool = 'equation' | 'drawing' | 'textBox';
export interface RichObjectCommands {
  equation(payload: Equation, replaceSelected: boolean): boolean;
  drawing(payload: DrawingData, replaceSelected: boolean): boolean;
  /** Replacing a text box updates its layout only; the owning command must retain ordinary child content. */
  textBox(payload: TextBoxLayout, replaceSelected: boolean): boolean;
}
type Payload =
  | { tool: 'equation'; value: Equation }
  | { tool: 'drawing'; value: DrawingData }
  | { tool: 'textBox'; value: TextBoxLayout };
type Field =
  | 'source'
  | 'kind'
  | 'widthUm'
  | 'heightUm'
  | 'minHeightUm'
  | 'alignment'
  | 'strokeWidthUm'
  | 'strokeColor'
  | 'fillColor'
  | 'transparent'
  | 'text'
  | 'paddingUm';
type Control = HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement;
interface Failure {
  key: string;
  values: readonly unknown[];
  field?: Field;
  offset?: number | null;
}
class InputFailure extends Error {
  readonly detail: Failure;
  constructor(detail: Failure) {
    super('Invalid rich object input.');
    this.detail = detail;
  }
}

// Every source below was accepted by the real frozen equation API in the private pure preset check.
const examples = Object.freeze([
  { key: 'fraction', source: '\\frac{a}{b}' },
  { key: 'root', source: '\\sqrt{x}' },
  { key: 'scripts', source: 'x_{i}^{2}' },
  { key: 'quadratic', source: '\\frac{-b+\\sqrt{b^2-4*a*c}}{2*a}' },
  { key: 'taylor', source: 'exp(x)=1+x+x^2/2!+x^3/3!' },
  { key: 'trigonometry', source: 'sin(x)^2+cos(x)^2=1' },
]);

/** Compare the exact reviewed document and selection; ordinary view/locale refresh alone does not invalidate a form. */
export function richObjectBaselineMatches(
  state: Editor['state'],
  baseline: Editor['state'] | null,
): boolean {
  return baseline !== null && state.doc === baseline.doc && state.selection.eq(baseline.selection);
}

/** A private integration of validated rich-object forms with the shared nonmodal popup lifecycle. */
export class RichObjectTools {
  private readonly root: HTMLElement;
  private readonly popover: RibbonPopover;
  private readonly editor: Editor;
  private readonly translate: Translate;
  private readonly commands: RichObjectCommands;
  private readonly heading: HTMLElement;
  private readonly mode: HTMLElement;
  private readonly hint: HTMLElement;
  private readonly selectionHint: HTMLElement;
  private readonly form: HTMLFormElement;
  private readonly equationPanel: HTMLElement;
  private readonly geometryPanel: HTMLElement;
  private readonly appearancePanel: HTMLElement;
  private readonly textPanel: HTMLElement;
  private readonly fields = new Map<Field, Control>();
  private readonly errors = new Map<Field, HTMLElement>();
  private readonly literalBaselines = new Map<'source' | 'text', { raw: string; shown: string }>();
  private readonly preset: HTMLSelectElement;
  private readonly preview: HTMLElement;
  private readonly previewGroup: HTMLElement;
  private readonly previewMessage: HTMLElement;
  private readonly status: HTMLElement;
  private readonly applyButton: HTMLButtonElement;
  private readonly previewButton: HTMLButtonElement;
  private readonly applyLabel: HTMLElement;
  private current: RichObjectTool | null = null;
  private baseline: Editor['state'] | null = null;
  private editing = false;
  private composing = false;
  private generation = 0;
  private failure: Failure | null = null;
  private previewPayload: Payload | null = null;
  private previewMessageKey = 'editor.richObject.previewHint';

  constructor(
    host: HTMLElement,
    editor: Editor,
    translate: Translate,
    commands: RichObjectCommands,
  ) {
    this.editor = editor;
    this.translate = translate;
    this.commands = commands;
    this.root = document.createElement('section');
    this.root.id = 'ribbon-rich-objects';
    this.root.className = 'ribbon-insert-tools ribbon-rich-objects';
    this.root.hidden = true;
    this.heading = document.createElement('h2');
    this.heading.id = 'ribbon-rich-objects-title';
    this.root.setAttribute('aria-labelledby', this.heading.id);
    this.mode = document.createElement('p');
    this.mode.className = 'ribbon-rich-mode';
    this.hint = document.createElement('p');
    this.hint.id = 'ribbon-rich-objects-hint';
    this.hint.className = 'ribbon-hint';
    this.selectionHint = document.createElement('p');
    this.selectionHint.className = 'ribbon-hint';
    this.root.append(this.heading, this.mode, this.hint, this.selectionHint);
    this.form = document.createElement('form');
    this.form.id = 'ribbon-rich-objects-form';
    this.form.noValidate = true;
    this.form.addEventListener('submit', (event) => {
      event.preventDefault();
      if (!this.composing) this.apply();
    });
    this.form.addEventListener('compositionstart', () => {
      this.composing = true;
    });
    this.form.addEventListener('compositionend', () => {
      this.composing = false;
    });
    this.form.addEventListener('input', () => {
      this.invalidatePreview();
      this.clearValidation();
      this.updateVisibility();
    });
    this.form.addEventListener('change', () => {
      this.invalidatePreview();
      this.clearValidation();
      this.updateVisibility();
    });

    this.equationPanel = this.group('editor.equation.label');
    const source = this.field(this.equationPanel, 'source', 'editor.richObject.source', 'textarea');
    (source as HTMLTextAreaElement).rows = 5;
    this.preset = document.createElement('select');
    this.preset.dataset.title = 'editor.richObject.example';
    const choose = document.createElement('option');
    choose.value = '';
    choose.dataset.label = 'editor.richObject.chooseExample';
    this.preset.append(choose);
    for (const example of examples) {
      const option = document.createElement('option');
      option.value = example.key;
      option.dataset.label = `editor.richObject.example.${example.key}`;
      this.preset.append(option);
    }
    const presetLabel = document.createElement('label');
    presetLabel.className = 'select-label';
    presetLabel.append(this.label('editor.richObject.example'), this.preset);
    this.equationPanel.append(presetLabel);
    this.preset.addEventListener('change', () => {
      const example = examples.find((item) => item.key === this.preset.value);
      if (example) this.setLiteral('source', example.source);
      this.invalidatePreview();
    });

    this.geometryPanel = this.group('editor.richObject.geometry');
    this.field(
      this.geometryPanel,
      'kind',
      'editor.richObject.kind',
      'select',
      drawingKinds.map((kind) => [kind, `editor.drawing.kind.${kind}`]),
    );
    this.field(this.geometryPanel, 'widthUm', 'editor.pageLayout.width');
    this.field(this.geometryPanel, 'heightUm', 'editor.pageLayout.height');
    this.field(this.geometryPanel, 'minHeightUm', 'editor.richObject.minHeight');
    this.field(this.geometryPanel, 'paddingUm', 'editor.richObject.padding');
    this.field(
      this.geometryPanel,
      'alignment',
      'editor.richObject.alignment',
      'select',
      ['left', 'center', 'right'].map((side) => [side, `editor.align.${side}`]),
    );
    this.appearancePanel = this.group('editor.richObject.appearance');
    this.field(this.appearancePanel, 'strokeWidthUm', 'editor.richObject.strokeWidth');
    this.field(this.appearancePanel, 'strokeColor', 'editor.richObject.strokeColor');
    const transparent = this.field(
      this.appearancePanel,
      'transparent',
      'editor.richObject.transparent',
    ) as HTMLInputElement;
    transparent.type = 'checkbox';
    this.field(this.appearancePanel, 'fillColor', 'editor.richObject.fillColor');
    this.textPanel = this.group('editor.richObject.literalText');
    const text = this.field(this.textPanel, 'text', 'editor.richObject.literalText', 'textarea');
    (text as HTMLTextAreaElement).rows = 4;
    this.root.append(this.form);

    this.previewGroup = document.createElement('section');
    this.previewGroup.className = 'ribbon-rich-preview-group';
    const previewTitle = document.createElement('h3');
    previewTitle.id = 'ribbon-rich-preview-title';
    previewTitle.dataset.label = 'editor.richObject.preview';
    this.previewGroup.setAttribute('aria-labelledby', previewTitle.id);
    this.previewMessage = document.createElement('p');
    this.previewMessage.className = 'ribbon-hint';
    this.preview = document.createElement('div');
    this.preview.className = 'ribbon-rich-preview';
    this.preview.hidden = true;
    this.previewGroup.append(previewTitle, this.previewMessage, this.preview);
    this.root.append(this.previewGroup);
    this.status = document.createElement('p');
    this.status.id = 'ribbon-rich-objects-status';
    this.status.className = 'utility-status';
    this.status.tabIndex = -1;
    this.status.setAttribute('role', 'status');
    this.status.setAttribute('aria-live', 'polite');
    this.root.append(this.status);
    const footer = document.createElement('div');
    footer.className = 'ribbon-tool-footer';
    this.previewButton = this.button('editor.richObject.preview');
    this.previewButton.addEventListener('click', () => this.updatePreview());
    this.applyButton = this.button('editor.richObject.insert');
    this.applyLabel = this.applyButton.querySelector('span')!;
    this.applyButton.type = 'submit';
    this.applyButton.setAttribute('form', this.form.id);
    const close = this.button('editor.close');
    close.addEventListener('click', () => this.close(true));
    footer.append(this.previewButton, this.applyButton, close);
    this.root.append(footer);
    host.append(this.root);
    this.popover = new RibbonPopover(this.root, {
      width: 600,
      label: () => this.heading.textContent ?? '',
      isAvailable: () =>
        !this.editor.isDestroyed && this.editor.isEditable && this.current !== null,
      onClosed: () => this.closed(),
    });
    this.refreshLanguage();
  }

  /** Initial values are validated before they are presented as an editable object. */
  open(tool: RichObjectTool, trigger: HTMLButtonElement, initial?: unknown): void {
    if (!['equation', 'drawing', 'textBox'].includes(tool))
      throw new Error('Unsupported rich object tool.');
    if (this.editor.isDestroyed || !this.editor.isEditable) return;
    if (this.isOpen && this.current === tool && initial === undefined) {
      this.popover.open(trigger);
      return;
    }
    this.close(false);
    this.literalBaselines.clear();
    this.generation++;
    this.current = tool;
    this.editing = initial !== undefined;
    this.baseline = this.editor.state;
    this.composing = false;
    this.form.hidden = false;
    this.previewGroup.hidden = false;
    this.applyButton.disabled = false;
    this.previewButton.disabled = false;
    this.preset.value = '';
    let focus: HTMLElement;
    try {
      if (initial !== undefined) this.populate(this.readInitial(tool, initial));
      else if (tool === 'equation') this.setLiteral('source', '');
      else this.populate(this.defaults(tool));
      this.updateVisibility();
      this.refreshLanguage();
      focus = this.fields.get(
        tool === 'equation' ? 'source' : tool === 'drawing' ? 'kind' : 'widthUm',
      )!;
    } catch {
      this.form.hidden = true;
      this.previewGroup.hidden = true;
      this.applyButton.disabled = true;
      this.previewButton.disabled = true;
      this.refreshLanguage();
      this.showFailure({ key: 'editor.richObject.error.initial', values: [] });
      focus = this.status;
    }
    if (!this.popover.open(trigger, focus)) this.closed();
  }

  get isOpen(): boolean {
    return this.popover.isOpen;
  }

  /** Reset/read-only/tab changes close with false; the shared popup owns focus and aria state. */
  close(restoreFocus: boolean): void {
    this.popover.close(restoreFocus);
  }

  refresh(): void {
    if (this.isOpen) this.popover.refresh();
  }

  private closed(): void {
    this.generation++;
    this.current = null;
    this.baseline = null;
    this.composing = false;
    this.clearValidation();
    this.invalidatePreview();
  }

  /** Names and feedback are translated without changing typed source, measurements, colors or selection. */
  refreshLanguage(): void {
    if (this.isOpen && (this.editor.isDestroyed || !this.editor.isEditable)) this.close(false);
    const applyKey = this.editing ? 'editor.richObject.update' : 'editor.richObject.insert';
    this.applyButton.dataset.title = applyKey;
    this.applyLabel.dataset.label = applyKey;
    for (const element of this.root.querySelectorAll<HTMLElement>('[data-label]'))
      element.textContent = this.translate(element.dataset.label!);
    for (const element of this.root.querySelectorAll<HTMLElement>('[data-title]')) {
      const value = this.translate(element.dataset.title!);
      element.title = value;
      element.setAttribute('aria-label', value);
    }
    const title =
      this.current === 'equation'
        ? 'editor.equation.label'
        : this.current === 'textBox'
          ? 'editor.textBox.label'
          : 'editor.richObject.drawing';
    this.heading.textContent = this.translate(title);
    this.mode.textContent = this.translate(
      this.editing ? 'editor.richObject.editing' : 'editor.richObject.inserting',
    );
    this.hint.textContent = this.translate(
      this.current === 'equation'
        ? 'editor.richObject.equationHint'
        : this.current === 'textBox'
          ? 'editor.richObject.textBoxHint'
          : 'editor.richObject.drawingHint',
      this.current === 'equation'
        ? equationLimits.maximumSourceBytes
        : drawingLimits.maximumTextScalars,
    );
    this.previewMessage.textContent = this.translate(this.previewMessageKey);
    this.selectionHint.hidden =
      this.current === null || (this.editing && this.current !== 'textBox');
    this.selectionHint.textContent = this.translate(
      this.current === 'textBox'
        ? this.editing
          ? 'editor.richObject.textBoxEditing'
          : 'editor.richObject.textBoxInsertion'
        : 'editor.richObject.replaceSelection',
    );
    if (this.failure) this.writeFailure(this.failure);
    if (this.previewPayload && this.isOpen) this.renderPreview(this.previewPayload);
    this.popover.refresh();
  }

  private defaults(tool: 'drawing' | 'textBox'): Payload {
    const appearance = { strokeWidthUm: 250, strokeColor: '#223344', fillColor: null };
    if (tool === 'drawing')
      return {
        tool,
        value: {
          ...appearance,
          kind: 'rectangle',
          widthUm: 100000,
          heightUm: 60000,
          alignment: 'center',
          text: '',
        },
      };
    return {
      tool,
      value: {
        ...appearance,
        widthUm: 100000,
        minHeightUm: 30000,
        paddingUm: 3000,
        alignment: 'left',
      },
    };
  }

  private readInitial(tool: RichObjectTool, initial: unknown): Payload {
    if (tool === 'equation')
      return { tool, value: JSON.parse(serializeEquation(initial)) as Equation };
    if (tool === 'drawing') {
      validateDrawing(initial);
      return { tool, value: Object.freeze({ ...initial }) };
    }
    validateTextBoxLayout(initial);
    return { tool, value: Object.freeze({ ...initial }) };
  }

  private populate(payload: Payload): void {
    if (payload.tool === 'equation') {
      this.setLiteral('source', payload.value.source);
      return;
    }
    const value = payload.value;
    for (const key of ['widthUm', 'strokeWidthUm'] as const)
      this.fields.get(key)!.value = this.mm(value[key]);
    this.fields.get('alignment')!.value = value.alignment;
    this.fields.get('strokeColor')!.value = value.strokeColor;
    this.fields.get('fillColor')!.value = value.fillColor ?? '#FFFFFF';
    (this.fields.get('transparent') as HTMLInputElement).checked = value.fillColor === null;
    if (payload.tool === 'drawing') {
      this.fields.get('kind')!.value = payload.value.kind;
      this.fields.get('heightUm')!.value = this.mm(payload.value.heightUm);
      this.setLiteral('text', payload.value.text);
    } else {
      this.fields.get('minHeightUm')!.value = this.mm(payload.value.minHeightUm);
      this.fields.get('paddingUm')!.value = this.mm(payload.value.paddingUm);
    }
  }

  private updateVisibility(): void {
    const equation = this.current === 'equation';
    this.equationPanel.hidden = !equation;
    this.geometryPanel.hidden = equation;
    this.appearancePanel.hidden = equation;
    this.textPanel.hidden = this.current !== 'drawing';
    for (const key of ['kind', 'heightUm'] as const)
      this.fields.get(key)!.closest('label')!.hidden = this.current !== 'drawing';
    for (const key of ['minHeightUm', 'paddingUm'] as const)
      this.fields.get(key)!.closest('label')!.hidden = this.current !== 'textBox';
    const line =
      this.current === 'drawing' && ['line', 'arrow'].includes(this.fields.get('kind')!.value);
    for (const key of ['transparent', 'fillColor'] as const) {
      this.fields.get(key)!.closest('label')!.hidden = line;
      this.fields.get(key)!.disabled = line;
    }
    this.fields.get('fillColor')!.disabled =
      line || (this.fields.get('transparent') as HTMLInputElement).checked;
  }

  private readPayload(): Payload {
    if (this.current === 'equation') {
      try {
        return { tool: 'equation', value: parseEquation(this.literal('source')) };
      } catch (error) {
        if (error instanceof EquationError) {
          const key =
            error.code === 'equation_limit'
              ? 'editor.richObject.error.equationLimit'
              : error.code === 'equation_syntax'
                ? 'editor.richObject.error.syntaxAt'
                : 'editor.richObject.error.equation';
          throw new InputFailure({
            key,
            values: [error.offset === null ? 1 : error.offset + 1],
            field: 'source',
            offset: error.offset,
          });
        }
        throw error;
      }
    }
    const widthUm = this.measure('widthUm', 10000, 300000);
    const strokeWidthUm = this.measure('strokeWidthUm', 0, 5000);
    const strokeColor = this.color('strokeColor');
    const alignment = this.fields.get('alignment')!.value;
    if (alignment !== 'left' && alignment !== 'center' && alignment !== 'right')
      this.fail('alignment', 'editor.richObject.error.selection');
    if (this.current === 'drawing') {
      const kind = this.fields.get('kind')!.value;
      if (!drawingKinds.some((known) => known === kind))
        this.fail('kind', 'editor.richObject.error.selection');
      const line = kind === 'line' || kind === 'arrow';
      if (line && strokeWidthUm === 0)
        this.fail('strokeWidthUm', 'editor.richObject.error.visibleStroke');
      const text = this.literal('text');
      let scalars = 0;
      if (text.length > drawingLimits.maximumTextScalars * 2)
        this.fail('text', 'editor.richObject.error.text');
      for (const character of text) {
        const code = character.codePointAt(0)!;
        if (
          ++scalars > drawingLimits.maximumTextScalars ||
          (code >= 0xd800 && code <= 0xdfff) ||
          (code < 32 && ![9, 10, 13].includes(code)) ||
          code === 127
        )
          this.fail('text', 'editor.richObject.error.text');
      }
      const value = {
        kind: kind as DrawingKind,
        alignment,
        widthUm,
        heightUm: this.measure('heightUm', 10000, 300000),
        strokeWidthUm,
        strokeColor,
        fillColor: line ? null : this.fill(),
        text,
      };
      validateDrawing(value);
      return { tool: 'drawing', value: Object.freeze(value) };
    }
    if (this.current !== 'textBox') throw new Error('No active rich object tool.');
    const minHeightUm = this.measure('minHeightUm', 10000, 300000);
    const paddingUm = this.measure('paddingUm', 0, 10000);
    const inset = 2 * Math.ceil(strokeWidthUm / 2) + paddingUm;
    if (widthUm - 2 * inset < 2000 || minHeightUm - 2 * inset < 2000)
      this.fail('paddingUm', 'editor.richObject.error.textBoxBody');
    const value = {
      alignment,
      widthUm,
      minHeightUm,
      paddingUm,
      strokeWidthUm,
      strokeColor,
      fillColor: this.fill(),
    };
    validateTextBoxLayout(value);
    return { tool: 'textBox', value: Object.freeze(value) };
  }

  private apply(): void {
    if (!this.isOpen || this.form.hidden || this.composing) return;
    if (this.editor.isDestroyed || !this.editor.isEditable) {
      this.close(false);
      return;
    }
    this.clearValidation();
    if (!richObjectBaselineMatches(this.editor.state, this.baseline)) {
      this.showFailure({ key: 'editor.richObject.error.stale', values: [] });
      return;
    }
    const generation = this.generation;
    try {
      const payload = this.readPayload();
      let changed: boolean;
      switch (payload.tool) {
        case 'equation':
          changed = this.commands.equation(payload.value, this.editing) === true;
          break;
        case 'drawing':
          changed = this.commands.drawing(payload.value, this.editing) === true;
          break;
        case 'textBox':
          changed = this.commands.textBox(payload.value, this.editing) === true;
          break;
      }
      if (generation !== this.generation || !this.isOpen) return;
      if (!changed) {
        this.showFailure({ key: 'editor.richObject.error.unavailable', values: [] });
        return;
      }
      this.close(false);
      if (!this.editor.isDestroyed && this.editor.isEditable && this.visible(this.editor.view.dom))
        this.editor.view.focus();
    } catch (error) {
      if (generation === this.generation && this.isOpen)
        this.showFailure(
          error instanceof InputFailure
            ? error.detail
            : { key: 'editor.richObject.error.unavailable', values: [] },
        );
    }
  }

  private updatePreview(): void {
    if (!this.isOpen || this.form.hidden || this.composing) return;
    if (this.editor.isDestroyed || !this.editor.isEditable) {
      this.close(false);
      return;
    }
    this.clearValidation();
    try {
      this.renderPreview(this.readPayload());
    } catch (error) {
      this.invalidatePreview();
      this.showFailure(
        error instanceof InputFailure
          ? error.detail
          : { key: 'editor.richObject.error.preview', values: [] },
      );
    }
  }

  private renderPreview(payload: Payload): void {
    const bounds = { widthUm: 160000, heightUm: 80000 };
    const view =
      payload.tool === 'equation'
        ? createEquationView(payload.value, this.translate)
        : payload.tool === 'drawing'
          ? createDrawingView(payload.value, this.translate, bounds)
          : createTextBoxView(payload.value, this.translate, bounds).dom;
    this.preview.replaceChildren(view);
    this.preview.hidden = false;
    this.previewPayload = payload;
    this.previewMessageKey =
      payload.tool === 'textBox'
        ? 'editor.richObject.textBoxPreview'
        : 'editor.richObject.previewHint';
    this.previewMessage.textContent = this.translate(this.previewMessageKey);
  }

  private invalidatePreview(): void {
    this.previewPayload = null;
    this.preview.replaceChildren();
    this.preview.hidden = true;
    this.previewMessageKey = 'editor.richObject.previewStale';
    this.previewMessage.textContent = this.translate(this.previewMessageKey);
  }

  private measure(field: Field, minimum: number, maximum: number): number {
    const raw = this.fields.get(field)!.value;
    const match = /^(\d+)(?:\.(\d{1,3}))?$/.exec(raw);
    if (!match || match[0] !== raw) this.fail(field, 'editor.richObject.error.measurement');
    const whole = Number(match[1]);
    if (!Number.isSafeInteger(whole) || whole > Math.floor(Number.MAX_SAFE_INTEGER / 1000))
      this.fail(field, 'editor.richObject.error.measurement');
    const value = whole * 1000 + Number((match[2] ?? '').padEnd(3, '0'));
    if (!Number.isSafeInteger(value) || value < minimum || value > maximum)
      this.fail(field, 'editor.richObject.error.range', [minimum / 1000, maximum / 1000]);
    return value;
  }

  private color(field: 'strokeColor' | 'fillColor'): string {
    const value = this.fields.get(field)!.value;
    if (value.length !== 7 || !/^#[0-9a-f]{6}$/i.test(value))
      this.fail(field, 'editor.richObject.error.color');
    return value;
  }

  private fill(): string | null {
    return (this.fields.get('transparent') as HTMLInputElement).checked
      ? null
      : this.color('fillColor');
  }
  /** Preserve an unchanged loaded literal even if a textarea exposes different line endings. */
  private setLiteral(field: 'source' | 'text', raw: string): void {
    const control = this.fields.get(field)!;
    control.value = raw;
    this.literalBaselines.set(field, { raw, shown: control.value });
  }
  private literal(field: 'source' | 'text'): string {
    const shown = this.fields.get(field)!.value;
    const baseline = this.literalBaselines.get(field);
    return baseline && shown === baseline.shown ? baseline.raw : shown;
  }
  private mm(value: number): string {
    const fraction = String(value % 1000)
      .padStart(3, '0')
      .replace(/0+$/, '');
    return String(Math.floor(value / 1000)) + (fraction ? '.' + fraction : '');
  }
  private fail(field: Field, key: string, values: readonly unknown[] = []): never {
    throw new InputFailure({ field, key, values });
  }

  private group(key: string): HTMLElement {
    const group = document.createElement('fieldset');
    group.className = 'ribbon-rich-group';
    const legend = document.createElement('legend');
    legend.dataset.label = key;
    group.append(legend);
    this.form.append(group);
    return group;
  }

  private field(
    parent: HTMLElement,
    key: Field,
    resource: string,
    kind: 'text' | 'textarea' | 'select' = 'text',
    options: readonly (readonly [string, string])[] = [],
  ): Control {
    const wrapper = document.createElement('label');
    wrapper.className = 'input-label ribbon-rich-field';
    const control =
      kind === 'textarea'
        ? document.createElement('textarea')
        : kind === 'select'
          ? document.createElement('select')
          : document.createElement('input');
    if (control instanceof HTMLInputElement) {
      control.type = 'text';
      control.inputMode = key.endsWith('Um') ? 'decimal' : 'text';
    }
    if (control instanceof HTMLInputElement || control instanceof HTMLTextAreaElement) {
      control.autocomplete = 'off';
      control.spellcheck = false;
    }
    for (const [value, label] of options) {
      const option = document.createElement('option');
      option.value = value;
      option.dataset.label = label;
      (control as HTMLSelectElement).append(option);
    }
    control.id = `ribbon-rich-${key}`;
    control.dataset.title = resource;
    const error = document.createElement('span');
    error.id = `ribbon-rich-${key}-error`;
    error.className = 'ribbon-rich-field-error';
    control.setAttribute(
      'aria-describedby',
      `ribbon-rich-objects-hint ${error.id} ribbon-rich-objects-status`,
    );
    wrapper.append(this.label(resource), control, error);
    parent.append(wrapper);
    this.fields.set(key, control);
    this.errors.set(key, error);
    return control;
  }

  private label(key: string): HTMLElement {
    const span = document.createElement('span');
    span.dataset.label = key;
    return span;
  }
  private button(key: string): HTMLButtonElement {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'ribbon-command';
    button.dataset.title = key;
    button.append(this.label(key));
    button.addEventListener('mousedown', (event) => event.preventDefault());
    return button;
  }
  private clearValidation(): void {
    this.failure = null;
    this.status.textContent = '';
    for (const [key, field] of this.fields) {
      field.removeAttribute('aria-invalid');
      this.errors.get(key)!.textContent = '';
    }
  }
  private writeFailure(failure: Failure): void {
    const text = this.translate(failure.key, ...failure.values);
    this.status.textContent = text;
    if (failure.field) {
      this.fields.get(failure.field)!.setAttribute('aria-invalid', 'true');
      this.errors.get(failure.field)!.textContent = text;
    }
  }
  private showFailure(failure: Failure): void {
    this.failure = failure;
    this.writeFailure(failure);
    const target = failure.field ? this.fields.get(failure.field)! : this.status;
    this.focus(target);
    if (
      failure.field === 'source' &&
      failure.offset !== undefined &&
      failure.offset !== null &&
      this.visible(target)
    ) {
      const source = this.fields.get('source') as HTMLTextAreaElement;
      const position = Math.max(0, Math.min(source.value.length, failure.offset));
      source.setSelectionRange(position, Math.min(source.value.length, position + 1));
    }
  }
  private visible(element: HTMLElement): boolean {
    return (
      element.isConnected &&
      !element.closest('[hidden], [inert]') &&
      element.getClientRects().length > 0
    );
  }
  private focus(element: HTMLElement): void {
    if (this.visible(element)) {
      element.focus();
      element.scrollIntoView({ block: 'nearest' });
    }
  }
}
