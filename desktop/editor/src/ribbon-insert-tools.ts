import type { Editor } from '@tiptap/core';
import { insertCoverPage } from './ribbon-cover';
import { createRibbonIcon } from './ribbon-icons';
import { RibbonPopover } from './ribbon-popover';
import {
  formatRibbonDate,
  insertRibbonDate,
  insertRibbonSymbol,
  insertSizedTable,
  ribbonSymbols,
} from './ribbon-command-tools';
import type { Translate } from './study-templates';

type Tool = 'table' | 'symbols' | 'date' | 'cover';

/** Own bounded insertion controls without moving the editor selection or persisting UI state. */
export class RibbonInsertTools {
  private readonly root: HTMLElement;
  private readonly popover: RibbonPopover;
  private readonly panels = new Map<Tool, HTMLElement>();
  private readonly status: HTMLElement;
  private readonly rows: HTMLInputElement;
  private readonly columns: HTMLInputElement;
  private readonly header: HTMLInputElement;
  private readonly tableButtons: HTMLButtonElement[] = [];
  private readonly datePreview: HTMLElement;
  private statusKey: string | null = null;
  private tablePreview: readonly [number, number] | null = null;
  private current: Tool | null = null;

  constructor(
    host: HTMLElement,
    private readonly editor: Editor,
    private readonly translate: Translate,
  ) {
    this.root = host.ownerDocument.createElement('section');
    this.root.id = 'ribbon-insert-tools';
    this.root.className = 'ribbon-insert-tools';
    this.root.hidden = true;
    const heading = document.createElement('h2');
    heading.id = 'ribbon-insert-title';
    this.root.setAttribute('aria-labelledby', heading.id);
    this.root.append(heading);

    const table = this.panel('table');
    const grid = document.createElement('div');
    grid.className = 'ribbon-table-grid';
    grid.setAttribute('role', 'group');
    grid.dataset.ariaLabel = 'editor.table.quickGrid';
    table.append(grid);
    for (let row = 1; row <= 6; row++) {
      for (let column = 1; column <= 8; column++) {
        const button = document.createElement('button');
        button.type = 'button';
        button.dataset.rows = String(row);
        button.dataset.columns = String(column);
        button.tabIndex = row === 1 && column === 1 ? 0 : -1;
        button.addEventListener('mousedown', (event) => event.preventDefault());
        button.addEventListener('pointerenter', () => this.previewTable(row, column));
        button.addEventListener('focus', () => this.previewTable(row, column));
        button.addEventListener('click', () => this.insertTable(row, column));
        button.addEventListener('keydown', (event) => {
          if (event.isComposing || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey)
            return;
          const offset = {
            ArrowLeft: [0, -1],
            ArrowRight: [0, 1],
            ArrowUp: [-1, 0],
            ArrowDown: [1, 0],
            Home: [1 - row, 1 - column],
            End: [6 - row, 8 - column],
          }[event.key];
          if (!offset) return;
          event.preventDefault();
          const nextRow = Math.max(1, Math.min(6, row + offset[0]!));
          const nextColumn = Math.max(1, Math.min(8, column + offset[1]!));
          for (const cell of this.tableButtons) cell.tabIndex = -1;
          const next = this.tableButtons[(nextRow - 1) * 8 + nextColumn - 1]!;
          next.tabIndex = 0;
          this.focus(next);
        });
        grid.append(button);
        this.tableButtons.push(button);
      }
    }
    const dimensions = document.createElement('div');
    dimensions.className = 'ribbon-tool-fields';
    this.rows = this.number(dimensions, 'editor.table.rows', 3);
    this.columns = this.number(dimensions, 'editor.table.columns', 3);
    const header = document.createElement('label');
    header.className = 'check-label';
    this.header = document.createElement('input');
    this.header.type = 'checkbox';
    this.header.checked = true;
    this.header.dataset.title = 'editor.table.withHeader';
    header.append(this.header, this.label('editor.table.withHeader'));
    dimensions.append(header);
    this.action(dimensions, 'editor.table.insert', () => {
      if (!this.rows.checkValidity() || !this.columns.checkValidity()) {
        this.rows.setAttribute('aria-invalid', String(!this.rows.checkValidity()));
        this.columns.setAttribute('aria-invalid', String(!this.columns.checkValidity()));
        this.feedback('editor.table.invalidSize');
        this.focus(this.rows.checkValidity() ? this.columns : this.rows);
        return;
      }
      this.rows.removeAttribute('aria-invalid');
      this.columns.removeAttribute('aria-invalid');
      this.insertTable(Number(this.rows.value), Number(this.columns.value));
    });
    table.append(dimensions);
    const hint = this.label('editor.table.sizeHint');
    hint.className = 'ribbon-hint';
    table.append(hint);

    const symbols = this.panel('symbols');
    const gallery = document.createElement('div');
    gallery.className = 'ribbon-symbol-grid';
    for (const symbol of ribbonSymbols) {
      const button = document.createElement('button');
      button.type = 'button';
      button.textContent = symbol;
      button.dataset.symbol = symbol;
      button.addEventListener('mousedown', (event) => event.preventDefault());
      button.addEventListener('click', () => this.complete(insertRibbonSymbol(editor, symbol)));
      gallery.append(button);
    }
    symbols.append(gallery);

    const date = this.panel('date');
    this.datePreview = document.createElement('p');
    this.datePreview.className = 'ribbon-hint';
    date.append(this.datePreview);
    this.action(date, 'editor.insertDate', () =>
      this.complete(insertRibbonDate(editor, this.language(), false)),
    );
    this.action(date, 'editor.insertDateTime', () =>
      this.complete(insertRibbonDate(editor, this.language(), true)),
    );
    const literal = this.label('editor.date.literalHint');
    literal.className = 'ribbon-hint';
    date.append(literal);

    const cover = this.panel('cover');
    const covers = document.createElement('div');
    covers.className = 'ribbon-cover-gallery';
    for (const style of ['simple', 'academic'] as const) {
      const card = document.createElement('button');
      card.type = 'button';
      card.className = 'ribbon-cover-card';
      card.dataset.title = `editor.cover.${style}`;
      card.append(createRibbonIcon(`editor.cover.${style}`), this.label(`editor.cover.${style}`));
      card.addEventListener('mousedown', (event) => event.preventDefault());
      card.addEventListener('click', () =>
        this.complete(insertCoverPage(editor, style, translate)),
      );
      covers.append(card);
    }
    cover.append(covers);
    const coverHint = this.label('editor.cover.hint');
    coverHint.className = 'ribbon-hint';
    cover.append(coverHint);

    this.status = document.createElement('p');
    this.status.className = 'utility-status';
    this.status.id = 'ribbon-insert-status';
    this.status.setAttribute('role', 'status');
    this.status.setAttribute('aria-live', 'polite');
    this.rows.setAttribute('aria-describedby', this.status.id);
    this.columns.setAttribute('aria-describedby', this.status.id);
    this.root.append(this.status);
    const footer = document.createElement('div');
    footer.className = 'ribbon-tool-footer';
    this.action(footer, 'editor.close', () => this.close(true));
    this.root.append(footer);
    this.popover = new RibbonPopover(this.root, {
      width: 400,
      label: () => this.translate(`editor.tools.${this.current ?? 'table'}`),
      isAvailable: () => !this.editor.isDestroyed && this.editor.isEditable,
      onClosed: () => this.closed(),
    });
    this.refreshLanguage();
  }

  /** Show one floating insertion surface without changing document, selection or toolbar height. */
  open(tool: Tool, trigger: HTMLButtonElement): void {
    if (this.editor.isDestroyed || !this.editor.isEditable) return;
    if (this.current === tool && this.isOpen) {
      this.close(true);
      return;
    }
    this.close(false);
    this.current = tool;
    for (const [key, panel] of this.panels) panel.hidden = key !== tool;
    this.refreshLanguage();
    const target =
      tool === 'table'
        ? this.tableButtons.find((button) => button.tabIndex === 0)
        : (this.panels.get(tool)?.querySelector<HTMLElement>('button, input') ?? undefined);
    if (!this.popover.open(trigger, target)) this.close(false);
    else if (target) this.focus(target);
  }

  /** Report visibility without exposing internal input or selection state. */
  get isOpen(): boolean {
    return this.popover.isOpen;
  }

  /** Every closure releases the portal's listeners; raw dimensions survive context changes. */
  close(restoreFocus: boolean): void {
    const wasOpen = this.isOpen;
    this.popover.close(restoreFocus);
    if (!wasOpen) this.closed();
  }

  private closed(): void {
    this.current = null;
    this.feedback(null);
  }

  /** Localize labels and examples while preserving any dimensions the user has entered. */
  refreshLanguage(): void {
    // The portal is outside the ribbon, so it owns all of its translated labels and names.
    for (const element of this.root.querySelectorAll<HTMLElement>('[data-label]'))
      element.textContent = this.translate(element.dataset.label!);
    for (const element of this.root.querySelectorAll<HTMLElement>('[data-title]')) {
      const text = this.translate(element.dataset.title!);
      element.title = text;
      element.setAttribute('aria-label', text);
    }
    for (const element of this.root.querySelectorAll<HTMLElement>('[data-aria-label]'))
      element.setAttribute('aria-label', this.translate(element.dataset.ariaLabel!));
    for (const button of this.tableButtons) {
      const title = this.translate(
        'editor.table.dimensions',
        Number(button.dataset.rows),
        Number(button.dataset.columns),
      );
      button.title = title;
      button.setAttribute('aria-label', title);
    }
    for (const button of this.root.querySelectorAll<HTMLButtonElement>('[data-symbol]')) {
      const title = this.translate('editor.symbol.insert', button.dataset.symbol!);
      button.title = title;
      button.setAttribute('aria-label', title);
    }
    this.datePreview.textContent = this.translate(
      'editor.date.preview',
      formatRibbonDate(this.language(), true) ?? '',
    );
    if (this.current)
      this.root.querySelector('h2')!.textContent = this.translate(`editor.tools.${this.current}`);
    if (this.statusKey) this.status.textContent = this.translate(this.statusKey);
    else if (this.tablePreview)
      this.status.textContent = this.translate('editor.table.dimensions', ...this.tablePreview);
    if (this.isOpen) this.popover.refresh();
  }

  private panel(key: Tool): HTMLElement {
    const panel = document.createElement('div');
    panel.id = `ribbon-insert-${key}`;
    panel.className = `ribbon-insert-panel ribbon-insert-panel--${key}`;
    panel.hidden = true;
    this.panels.set(key, panel);
    this.root.append(panel);
    return panel;
  }

  private label(key: string): HTMLElement {
    const span = document.createElement('span');
    span.dataset.label = key;
    return span;
  }

  private number(parent: HTMLElement, key: string, value: number): HTMLInputElement {
    const label = document.createElement('label');
    label.className = 'select-label';
    const input = document.createElement('input');
    input.type = 'number';
    input.min = '1';
    input.max = '20';
    input.step = '1';
    input.required = true;
    input.value = String(value);
    input.dataset.title = key;
    label.append(this.label(key), input);
    parent.append(label);
    return input;
  }

  private action(parent: HTMLElement, key: string, action: () => void): void {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'ribbon-command';
    button.dataset.title = key;
    button.append(createRibbonIcon(key), this.label(key));
    button.addEventListener('mousedown', (event) => event.preventDefault());
    button.addEventListener('click', action);
    parent.append(button);
  }

  private previewTable(rows: number, columns: number): void {
    for (const button of this.tableButtons)
      button.classList.toggle(
        'table-preview',
        Number(button.dataset.rows) <= rows && Number(button.dataset.columns) <= columns,
      );
    this.statusKey = null;
    this.tablePreview = [rows, columns];
    this.status.textContent = this.translate('editor.table.dimensions', rows, columns);
    if (this.isOpen) this.popover.refresh();
  }

  private insertTable(rows: number, columns: number): void {
    this.complete(insertSizedTable(this.editor, rows, columns, this.header.checked));
  }

  private complete(changed: boolean): void {
    if (!changed) {
      this.feedback('editor.tools.unavailable');
      return;
    }
    this.close(false);
    if (!this.editor.isDestroyed && this.editor.isEditable && this.visible(this.editor.view.dom))
      this.editor.commands.focus();
  }

  private feedback(key: string | null): void {
    this.statusKey = key;
    this.tablePreview = null;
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

  /** Scroll only this fixed form, never the document page or the ribbon viewport. */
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

  private language(): 'it' | 'en' {
    return document.documentElement.lang === 'it' ? 'it' : 'en';
  }
}
