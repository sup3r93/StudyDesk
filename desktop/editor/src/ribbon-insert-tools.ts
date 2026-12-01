import type { Editor } from '@tiptap/core';
import { insertCoverPage } from './ribbon-cover';
import { createRibbonIcon } from './ribbon-icons';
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
  private readonly panels = new Map<Tool, HTMLElement>();
  private readonly status: HTMLElement;
  private readonly rows: HTMLInputElement;
  private readonly columns: HTMLInputElement;
  private readonly header: HTMLInputElement;
  private readonly tableButtons: HTMLButtonElement[] = [];
  private readonly datePreview: HTMLElement;
  private trigger: HTMLButtonElement | null = null;
  private statusKey: string | null = null;
  private tablePreview: readonly [number, number] | null = null;
  private current: Tool | null = null;

  constructor(
    host: HTMLElement,
    private readonly editor: Editor,
    private readonly translate: Translate,
  ) {
    this.root = document.createElement('section');
    this.root.className = 'ribbon-insert-tools';
    this.root.hidden = true;
    const heading = document.createElement('h2');
    heading.id = 'ribbon-insert-title';
    this.root.setAttribute('aria-labelledby', heading.id);
    this.root.append(heading);
    host.append(this.root);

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
          next.focus();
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
        (this.rows.checkValidity() ? this.columns : this.rows).focus();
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
    this.rows.setAttribute('aria-describedby', this.status.id);
    this.columns.setAttribute('aria-describedby', this.status.id);
    this.root.append(this.status);
    const footer = document.createElement('div');
    footer.className = 'ribbon-tool-footer';
    this.action(footer, 'editor.close', () => this.close(true));
    this.root.append(footer);
    this.refreshLanguage();
  }

  /** Show a single insertion surface; opening it never changes document or selection. */
  open(tool: Tool, trigger: HTMLButtonElement): void {
    if (!this.editor.isEditable) return;
    if (this.current === tool && !this.root.hidden) {
      this.close(true);
      return;
    }
    this.close(false);
    this.trigger = trigger;
    this.current = tool;
    trigger.setAttribute('aria-expanded', 'true');
    this.root.hidden = false;
    this.root.querySelector('h2')!.textContent = this.translate(`editor.tools.${tool}`);
    for (const [key, panel] of this.panels) panel.hidden = key !== tool;
    this.refreshLanguage();
    const target =
      tool === 'table'
        ? this.tableButtons.find((button) => button.tabIndex === 0)
        : this.panels.get(tool)?.querySelector<HTMLElement>('button, input');
    target?.focus();
    this.root.scrollIntoView({ block: 'nearest' });
  }

  /** Report visibility without exposing internal input or selection state. */
  get isOpen(): boolean {
    return !this.root.hidden;
  }

  /** Context changes close utilities without stealing focus from native navigation. */
  close(restoreFocus: boolean): void {
    this.root.hidden = true;
    this.current = null;
    this.trigger?.setAttribute('aria-expanded', 'false');
    if (restoreFocus && this.editor.isEditable) this.trigger?.focus();
    this.trigger = null;
    this.feedback(null);
  }

  /** Localize labels and examples while preserving any dimensions the user has entered. */
  refreshLanguage(): void {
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
    this.editor.commands.focus();
  }

  private feedback(key: string | null): void {
    this.statusKey = key;
    this.tablePreview = null;
    this.status.textContent = key ? this.translate(key) : '';
  }

  private language(): 'it' | 'en' {
    return document.documentElement.lang === 'it' ? 'it' : 'en';
  }
}
