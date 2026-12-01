import type { Editor } from '@tiptap/core';
import { applyPageLayout, getDocumentPageLayout, pageLayoutPresets } from './document-page-layout';
import type { DocumentPageLayout } from './document-page-layout';
import { RibbonPopover } from './ribbon-popover';
import type { Translate } from './study-templates';

const layoutFields = [
  'widthUm',
  'heightUm',
  'marginTopUm',
  'marginRightUm',
  'marginBottomUm',
  'marginLeftUm',
] as const satisfies readonly (keyof DocumentPageLayout)[];
type LayoutField = (typeof layoutFields)[number];

/** Edit physical geometry explicitly; typed text remains untouched until the user chooses a preset. */
export class PageLayoutTools {
  private readonly root: HTMLElement;
  private readonly popover: RibbonPopover;
  private readonly form: HTMLFormElement;
  private readonly preset: HTMLSelectElement;
  private readonly fields = new Map<LayoutField, HTMLInputElement>();
  private readonly status: HTMLElement;
  private readonly applyButton: HTMLButtonElement;
  private statusKey: string | null = null;
  private landscape = false;

  constructor(
    host: HTMLElement,
    private readonly editor: Editor,
    private readonly translate: Translate,
  ) {
    this.root = host.ownerDocument.createElement('section');
    this.root.id = 'ribbon-page-layout';
    this.root.className = 'ribbon-insert-tools ribbon-page-layout-tools';
    this.root.hidden = true;
    const heading = document.createElement('h2');
    heading.id = 'ribbon-page-layout-title';
    heading.dataset.label = 'editor.pageLayout.title';
    this.root.setAttribute('aria-labelledby', heading.id);
    const hint = this.label('editor.pageLayout.hint');
    hint.id = 'ribbon-page-layout-hint';
    hint.className = 'ribbon-hint';
    this.root.append(heading, hint);

    this.form = document.createElement('form');
    this.form.id = 'ribbon-page-layout-form';
    this.form.noValidate = true;
    this.form.addEventListener('submit', (event) => {
      event.preventDefault();
      this.apply();
    });
    const presetLabel = document.createElement('label');
    presetLabel.className = 'select-label ribbon-page-layout-preset';
    this.preset = document.createElement('select');
    this.preset.dataset.title = 'editor.pageLayout.preset';
    const custom = document.createElement('option');
    custom.value = 'custom';
    custom.dataset.label = 'editor.pageLayout.custom';
    this.preset.append(custom);
    for (const preset of pageLayoutPresets) {
      const option = document.createElement('option');
      option.value = preset.key;
      option.dataset.label = `editor.paperPreset.${preset.key}`;
      this.preset.append(option);
    }
    this.preset.addEventListener('change', () => this.choosePreset());
    presetLabel.append(this.label('editor.pageLayout.preset'), this.preset);
    this.form.append(presetLabel);
    const size = this.group('editor.paperSize');
    this.field(size, 'widthUm', 'editor.pageLayout.width');
    this.field(size, 'heightUm', 'editor.pageLayout.height');
    const margins = this.group('editor.margins');
    this.field(margins, 'marginTopUm', 'editor.pageLayout.top');
    this.field(margins, 'marginRightUm', 'editor.pageLayout.right');
    this.field(margins, 'marginBottomUm', 'editor.pageLayout.bottom');
    this.field(margins, 'marginLeftUm', 'editor.pageLayout.left');
    this.root.append(this.form);

    this.status = document.createElement('p');
    this.status.id = 'ribbon-page-layout-status';
    this.status.className = 'utility-status';
    this.status.tabIndex = -1;
    this.status.setAttribute('role', 'status');
    this.status.setAttribute('aria-live', 'polite');
    this.root.append(this.status);
    const footer = document.createElement('div');
    footer.className = 'ribbon-tool-footer';
    this.applyButton = this.button('editor.pageLayout.apply');
    this.applyButton.type = 'submit';
    this.applyButton.setAttribute('form', this.form.id);
    const close = this.button('editor.close');
    close.addEventListener('click', () => this.close(true));
    footer.append(this.applyButton, close);
    this.root.append(footer);
    this.popover = new RibbonPopover(this.root, {
      width: 600,
      label: () => this.translate('editor.pageLayout.title'),
      isAvailable: () => !this.editor.isDestroyed && this.editor.isEditable,
      onClosed: () => this.clearValidation(),
    });
    this.refreshLanguage();
  }

  /** Read current support before showing geometry; a rejected quick command may supply its attempted values. */
  open(trigger: HTMLButtonElement, proposedLayout?: DocumentPageLayout, rejected = false): void {
    if (this.editor.isDestroyed || !this.editor.isEditable) return;
    if (this.isOpen && proposedLayout === undefined && !rejected) {
      this.close(true);
      return;
    }
    this.close(false);
    this.clearValidation();
    this.form.hidden = false;
    this.applyButton.disabled = false;
    this.refreshLanguage();
    let target: HTMLElement = this.preset;
    try {
      const current = getDocumentPageLayout(this.editor.state.doc.attrs);
      const layout = proposedLayout ?? current;
      if (!layoutFields.every((key) => Number.isSafeInteger(layout[key]) && layout[key] >= 0))
        throw new Error('Unsupported page layout proposal.');
      for (const key of layoutFields) this.fields.get(key)!.value = this.millimeters(layout[key]);
      this.landscape = layout.widthUm > layout.heightUm;
      this.updatePreset();
      if (rejected) {
        this.feedback('editor.pageLayout.unavailable');
        target = this.status;
      }
    } catch {
      // Unsupported geometry must not be presented as the previous document's editable dimensions.
      this.form.hidden = true;
      this.applyButton.disabled = true;
      this.feedback('editor.pageLayout.unavailable');
      target = this.status;
    }
    if (!this.popover.open(trigger, target)) this.close(false);
    else this.focus(target);
  }

  get isOpen(): boolean {
    return this.popover.isOpen;
  }

  /** Native context/read-only changes release the portal without focusing an old trigger. */
  close(restoreFocus: boolean): void {
    const wasOpen = this.isOpen;
    this.popover.close(restoreFocus);
    if (!wasOpen) this.clearValidation();
  }

  /** Translate names, hints and errors without changing any input value or selected preset. */
  refreshLanguage(): void {
    for (const element of this.root.querySelectorAll<HTMLElement>('[data-label]'))
      element.textContent = this.translate(element.dataset.label!);
    for (const element of this.root.querySelectorAll<HTMLElement>('[data-title]')) {
      const text = this.translate(element.dataset.title!);
      element.title = text;
      element.setAttribute('aria-label', text);
    }
    if (this.statusKey) this.status.textContent = this.translate(this.statusKey);
    if (this.isOpen) this.popover.refresh();
  }

  private group(key: string): HTMLElement {
    const group = document.createElement('fieldset');
    group.className = 'ribbon-page-layout-group';
    const legend = document.createElement('legend');
    legend.dataset.label = key;
    const fields = document.createElement('div');
    fields.className = 'ribbon-page-layout-fields';
    group.append(legend, fields);
    this.form.append(group);
    return fields;
  }

  private field(parent: HTMLElement, key: LayoutField, resource: string): void {
    const label = document.createElement('label');
    label.className = 'select-label';
    const input = document.createElement('input');
    // Text inputs retain incomplete, comma-decimal and invalid user text without number-input sanitation.
    input.type = 'text';
    input.inputMode = 'decimal';
    input.autocomplete = 'off';
    input.spellcheck = false;
    input.id = `ribbon-page-layout-${key}`;
    input.dataset.title = resource;
    input.setAttribute('aria-describedby', 'ribbon-page-layout-hint ribbon-page-layout-status');
    if (key === 'widthUm' || key === 'heightUm')
      input.addEventListener('input', () => this.updatePreset());
    label.append(this.label(resource), input);
    parent.append(label);
    this.fields.set(key, input);
  }

  private label(key: string): HTMLElement {
    const label = document.createElement('span');
    label.dataset.label = key;
    return label;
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

  private choosePreset(): void {
    const preset = pageLayoutPresets.find((candidate) => candidate.key === this.preset.value);
    if (!preset) return;
    const width = this.micrometers(this.fields.get('widthUm')!.value);
    const height = this.micrometers(this.fields.get('heightUm')!.value);
    if (width !== null && height !== null) this.landscape = width > height;
    this.fields.get('widthUm')!.value = this.millimeters(
      this.landscape ? preset.heightUm : preset.widthUm,
    );
    this.fields.get('heightUm')!.value = this.millimeters(
      this.landscape ? preset.widthUm : preset.heightUm,
    );
    // Selecting paper deliberately changes only its sides; all four raw margin strings survive.
  }

  private updatePreset(): void {
    const width = this.micrometers(this.fields.get('widthUm')!.value);
    const height = this.micrometers(this.fields.get('heightUm')!.value);
    const preset = pageLayoutPresets.find(
      (candidate) =>
        (candidate.widthUm === width && candidate.heightUm === height) ||
        (candidate.widthUm === height && candidate.heightUm === width),
    );
    this.preset.value = preset?.key ?? 'custom';
    if (width !== null && height !== null) this.landscape = width > height;
  }

  private apply(): void {
    if (!this.isOpen || this.form.hidden) return;
    if (this.editor.isDestroyed || !this.editor.isEditable) {
      this.close(false);
      return;
    }
    this.clearValidation();
    const entries: [LayoutField, number][] = [];
    for (const key of layoutFields) {
      const value = this.micrometers(this.fields.get(key)!.value);
      if (value === null) {
        this.invalid('editor.pageLayout.invalidNumber', [key]);
        return;
      }
      if ((key === 'widthUm' || key === 'heightUm') && (value < 50_000 || value > 600_000)) {
        this.invalid('editor.pageLayout.invalidPaper', [key]);
        return;
      }
      if (key !== 'widthUm' && key !== 'heightUm' && value > 100_000) {
        this.invalid('editor.pageLayout.invalidMargin', [key]);
        return;
      }
      entries.push([key, value]);
    }
    const layout = Object.fromEntries(entries) as unknown as DocumentPageLayout;
    if (layout.widthUm - layout.marginLeftUm - layout.marginRightUm < 20_000) {
      this.invalid('editor.pageLayout.invalidBody', ['marginLeftUm', 'marginRightUm']);
      return;
    }
    if (layout.heightUm - layout.marginTopUm - layout.marginBottomUm < 20_000) {
      this.invalid('editor.pageLayout.invalidBody', ['marginTopUm', 'marginBottomUm']);
      return;
    }
    try {
      const current = getDocumentPageLayout(this.editor.state.doc.attrs);
      // An unchanged v1/v2 layout closes without a transaction, upgrade or saved-status acknowledgement.
      if (
        !layoutFields.every((key) => current[key] === layout[key]) &&
        !applyPageLayout(this.editor, layout)
      ) {
        this.feedback('editor.pageLayout.unavailable');
        this.focus(this.status);
        return;
      }
    } catch {
      this.feedback('editor.pageLayout.unavailable');
      this.focus(this.status);
      return;
    }
    this.close(false);
    if (!this.editor.isDestroyed && this.editor.isEditable && this.visible(this.editor.view.dom))
      this.editor.commands.focus();
  }

  /** Parse decimal text directly into integer micrometers; never round or rewrite an input. */
  private micrometers(raw: string): number | null {
    const match = /^(\d+)(?:[.,](\d{1,3}))?$/.exec(raw);
    if (!match || match[0] !== raw) return null;
    const whole = Number(match[1]);
    if (!Number.isSafeInteger(whole) || whole > Math.floor(Number.MAX_SAFE_INTEGER / 1000))
      return null;
    const value = whole * 1000 + Number((match[2] ?? '').padEnd(3, '0'));
    return Number.isSafeInteger(value) ? value : null;
  }

  private millimeters(value: number): string {
    const whole = Math.floor(value / 1000);
    const fraction = String(value % 1000)
      .padStart(3, '0')
      .replace(/0+$/, '');
    return (
      String(whole) +
      (fraction ? (document.documentElement.lang === 'it' ? ',' : '.') + fraction : '')
    );
  }

  private invalid(key: string, fields: readonly LayoutField[]): void {
    for (const field of fields) this.fields.get(field)!.setAttribute('aria-invalid', 'true');
    this.feedback(key);
    this.focus(this.fields.get(fields[0]!)!);
  }

  private clearValidation(): void {
    for (const field of this.fields.values()) field.removeAttribute('aria-invalid');
    this.feedback(null);
  }

  private feedback(key: string | null): void {
    this.statusKey = key;
    this.status.textContent = key ? this.translate(key) : '';
    if (this.isOpen) this.popover.refresh();
  }

  private visible(element: HTMLElement): boolean {
    return (
      element.isConnected &&
      !element.closest('[hidden], [inert]') &&
      element.getClientRects().length > 0
    );
  }

  private focus(element: HTMLElement): void {
    if (!this.isOpen || !this.visible(element)) return;
    element.focus({ preventScroll: true });
    const bounds = this.root.getBoundingClientRect();
    const field = element.getBoundingClientRect();
    const top = bounds.top + this.root.clientTop;
    const bottom = top + this.root.clientHeight;
    if (field.top < top) this.root.scrollTop += field.top - top;
    else if (field.bottom > bottom) this.root.scrollTop += field.bottom - bottom;
  }
}
