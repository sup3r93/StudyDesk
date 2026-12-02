import type { Editor } from '@tiptap/core';
import { TextSelection } from '@tiptap/pm/state';
import type { EditorState, Transaction } from '@tiptap/pm/state';
import {
  buildDocumentOutline,
  maximumOutlineHeadings,
  validateOutlineTarget,
} from './document-outline';
import type { DocumentOutlineSnapshot, OutlineCurrentDocument } from './document-outline';
import type { Translate } from './study-templates';

/** Construct only a guarded selection transaction; no command wrapper or document edit is involved. */
export function createOutlineNavigationTransaction(
  state: EditorState,
  snapshot: DocumentOutlineSnapshot,
  headingPosition: number,
  current: OutlineCurrentDocument | null,
): Transaction | null {
  if (!current || current.document !== state.doc) return null;
  const target = validateOutlineTarget(snapshot, headingPosition, current);
  return target
    ? state.tr
        .setSelection(TextSelection.create(state.doc, target.selectionPosition))
        .setMeta('addToHistory', false)
        .scrollIntoView()
    : null;
}

/** Keep a long outline to one tab stop while ordinary button activation retains Enter/Space behavior. */
export function outlineFocusIndex(key: string, index: number, count: number): number | null {
  if (
    !Number.isSafeInteger(count) ||
    count < 1 ||
    count > maximumOutlineHeadings ||
    !Number.isSafeInteger(index) ||
    index < 0 ||
    index >= count
  )
    return null;
  if (key === 'ArrowDown') return Math.min(count - 1, index + 1);
  if (key === 'ArrowUp') return Math.max(0, index - 1);
  if (key === 'Home') return 0;
  if (key === 'End') return count - 1;
  return null;
}

/** Own only presentation DOM outside the ProseMirror document, with no storage or native bridge privileges. */
export class DocumentOutlineView {
  private readonly editor: Editor;
  private readonly paperScroll: HTMLElement;
  private readonly translate: Translate;
  private readonly current: () => OutlineCurrentDocument | null;
  private readonly workspace: HTMLElement;
  private readonly panel: HTMLElement;
  private readonly title: HTMLElement;
  private readonly hint: HTMLElement;
  private readonly status: HTMLElement;
  private readonly list: HTMLOListElement;
  private readonly closeButton: HTMLButtonElement;
  private readonly readToggle: HTMLButtonElement;
  private buttons: HTMLButtonElement[] = [];
  private snapshot: DocumentOutlineSnapshot | null = null;
  private open = false;
  private timer: number | undefined;
  private generation = 0;
  private failed = false;
  private focusOrigin: HTMLElement | null = null;
  onVisibilityChanged: (() => void) | undefined;

  constructor(
    editor: Editor,
    paperScroll: HTMLElement,
    footer: HTMLElement,
    translate: Translate,
    current: () => OutlineCurrentDocument | null,
  ) {
    this.editor = editor;
    this.paperScroll = paperScroll;
    this.translate = translate;
    this.current = current;
    this.workspace = document.createElement('div');
    this.workspace.id = 'document-workspace';
    paperScroll.before(this.workspace);
    this.panel = document.createElement('nav');
    this.panel.id = 'document-outline';
    this.panel.className = 'outline-panel';
    this.panel.hidden = true;
    this.title = document.createElement('h2');
    this.title.id = 'document-outline-title';
    this.panel.setAttribute('aria-labelledby', this.title.id);
    const header = document.createElement('div');
    header.className = 'outline-header';
    this.closeButton = document.createElement('button');
    this.closeButton.type = 'button';
    this.closeButton.addEventListener('click', () => this.setOpen(false, true));
    header.append(this.title, this.closeButton);
    this.hint = document.createElement('p');
    this.hint.className = 'outline-hint';
    this.hint.id = 'document-outline-hint';
    this.status = document.createElement('p');
    this.status.className = 'outline-status';
    this.status.setAttribute('role', 'status');
    this.status.setAttribute('aria-live', 'polite');
    this.list = document.createElement('ol');
    this.list.className = 'outline-list';
    this.list.setAttribute('aria-describedby', this.hint.id);
    this.panel.append(header, this.hint, this.status, this.list);
    this.workspace.append(this.panel, paperScroll);
    this.readToggle = document.createElement('button');
    this.readToggle.type = 'button';
    this.readToggle.className = 'outline-toggle';
    this.readToggle.setAttribute('aria-controls', this.panel.id);
    this.readToggle.addEventListener('click', () => this.toggle());
    footer.append(this.readToggle);
    this.panel.addEventListener('keydown', (event) => {
      if (event.key === 'Escape') {
        event.preventDefault();
        this.setOpen(false, true);
        return;
      }
      const button = (event.target as Element | null)?.closest('button');
      const index = this.buttons.indexOf(button as HTMLButtonElement);
      const target = outlineFocusIndex(event.key, index, this.buttons.length);
      if (target !== null && !event.altKey && !event.ctrlKey && !event.metaKey) {
        event.preventDefault();
        this.focusItem(target);
      }
    });
    this.refreshLanguage();
  }

  get isOpen(): boolean {
    return this.open && this.current() !== null;
  }

  /** Invalidate navigation authority immediately; a delayed callback can only rebuild its exact current context. */
  documentChanged(immediate = false): void {
    const captured = this.current();
    const previous = this.snapshot;
    this.failed = false;
    this.generation++;
    const generation = this.generation;
    window.clearTimeout(this.timer);
    this.timer = undefined;
    this.snapshot = null;
    if (
      !captured ||
      previous?.identity.pageId !== captured.pageId ||
      previous?.identity.sessionId !== captured.sessionId
    ) {
      this.list.replaceChildren();
      this.buttons = [];
    } else {
      for (const button of this.buttons) button.disabled = true;
    }
    if (!captured) {
      this.open = false;
      this.focusOrigin = null;
    }
    this.updateVisibility();
    this.setStatus(
      this.translate(captured ? 'editor.outline.updating' : 'editor.outline.selectNote'),
    );
    if (!captured) return;
    if (immediate) this.rebuild(captured);
    else
      this.timer = window.setTimeout(() => {
        if (generation === this.generation) this.rebuild(captured);
      }, 120);
  }

  toggle(): void {
    this.setOpen(!this.isOpen, true);
  }

  /** Relocalize chrome and empty-heading labels only; never change the note or its stored heading text. */
  refreshLanguage(): void {
    this.title.textContent = this.translate('editor.outline.title');
    this.hint.textContent = this.translate('editor.outline.hint');
    this.closeButton.textContent = this.translate('editor.outline.close');
    this.closeButton.setAttribute('aria-label', this.translate('editor.outline.close'));
    this.updateVisibility();
    if (this.snapshot) this.render();
    else
      this.setStatus(
        this.translate(
          this.failed
            ? 'editor.outline.unavailable'
            : this.current()
              ? 'editor.outline.updating'
              : 'editor.outline.selectNote',
        ),
      );
  }

  private setOpen(value: boolean, moveFocus: boolean): void {
    if (value && !this.current()) return;
    const active = document.activeElement;
    const closingFromPanel = active instanceof HTMLElement && this.panel.contains(active);
    if (value && !this.isOpen && moveFocus)
      this.focusOrigin =
        active instanceof HTMLElement && active !== document.body && !closingFromPanel
          ? active
          : null;
    this.open = value;
    this.updateVisibility();
    if (this.isOpen) {
      const captured = this.current();
      if (
        captured &&
        (!this.snapshot ||
          !sameContext(captured, {
            ...this.snapshot.identity,
            document: this.snapshot.document,
          }))
      )
        this.documentChanged(true);
      else this.render();
      if (moveFocus) (this.buttons[0] ?? this.closeButton).focus();
    } else {
      const origin = this.focusOrigin;
      this.focusOrigin = null;
      // Closing via another outside toggle keeps that toggle focused. Escape/Close inside
      // the panel returns to its invoker, unless native mode changes hid or disabled it.
      if (moveFocus && closingFromPanel && !this.restoreVisibleFocus(origin))
        this.restoreVisibleFocus(this.readToggle);
    }
  }

  /** Use only a connected, rendered control; a removed/localized ribbon must never swallow the return focus. */
  private restoreVisibleFocus(element: HTMLElement | null): boolean {
    if (
      !element?.isConnected ||
      element.closest('[hidden]') ||
      element.matches(':disabled') ||
      !element.getClientRects().length
    )
      return false;
    element.focus();
    return document.activeElement === element;
  }

  private updateVisibility(): void {
    const visible = this.isOpen;
    this.panel.hidden = !visible;
    this.workspace.classList.toggle('outline-visible', visible);
    this.readToggle.disabled = this.current() === null;
    this.readToggle.textContent = this.translate(
      visible ? 'editor.outline.hide' : 'editor.outline.show',
    );
    this.readToggle.setAttribute('aria-expanded', String(visible));
    this.readToggle.setAttribute('aria-pressed', String(visible));
    this.onVisibilityChanged?.();
  }

  private rebuild(captured: OutlineCurrentDocument): void {
    if (!sameContext(captured, this.current())) return;
    try {
      const snapshot = buildDocumentOutline(captured.document, captured);
      if (!sameContext(captured, this.current())) return;
      this.snapshot = snapshot;
      this.failed = false;
      if (this.isOpen) this.render();
    } catch {
      this.failed = true;
      this.snapshot = null;
      this.list.replaceChildren();
      this.buttons = [];
      this.setStatus(this.translate('editor.outline.unavailable'));
    }
  }

  private render(): void {
    const snapshot = this.snapshot;
    if (!snapshot || !this.isOpen) return;
    const focused = this.buttons.indexOf(document.activeElement as HTMLButtonElement);
    const buttons: HTMLButtonElement[] = [];
    const items = snapshot.headings.map((heading) => {
      const item = document.createElement('li');
      const button = document.createElement('button');
      button.type = 'button';
      button.dataset.depth = String(heading.depth);
      button.tabIndex = buttons.length === 0 ? 0 : -1;
      const label = heading.label || this.translate('editor.outline.untitled');
      button.setAttribute(
        'aria-label',
        this.translate('editor.outline.target', heading.level, label) +
          (heading.labelTruncated ? ' ' + this.translate('editor.outline.truncated') : ''),
      );
      button.title = button.getAttribute('aria-label')!;
      const level = document.createElement('span');
      level.className = 'outline-level';
      level.textContent = this.translate('editor.outline.level', heading.level);
      level.setAttribute('aria-hidden', 'true');
      const text = document.createElement('span');
      text.className = 'outline-label';
      text.textContent = label;
      button.append(level, text);
      button.addEventListener('focus', () => {
        for (const other of this.buttons) other.tabIndex = other === button ? 0 : -1;
      });
      button.addEventListener('click', () => this.activate(snapshot, heading.position));
      item.append(button);
      buttons.push(button);
      return item;
    });
    this.buttons = buttons;
    this.list.replaceChildren(...items);
    this.setStatus(
      this.translate(
        snapshot.limited
          ? 'editor.outline.limited'
          : snapshot.headings.length
            ? 'editor.outline.count'
            : 'editor.outline.empty',
        snapshot.limited ? snapshot.maximumHeadings : snapshot.headings.length,
      ),
    );
    if (focused >= 0 && buttons.length) this.focusItem(Math.min(focused, buttons.length - 1));
  }

  private activate(snapshot: DocumentOutlineSnapshot, position: number): void {
    const transaction = createOutlineNavigationTransaction(
      this.editor.state,
      snapshot,
      position,
      this.current(),
    );
    if (!transaction) {
      this.documentChanged(true);
      this.setStatus(this.translate('editor.outline.stale'));
      return;
    }
    this.editor.view.dispatch(transaction);
    const latest = this.current();
    if (!latest || !validateOutlineTarget(snapshot, position, latest)) return;
    this.editor.view.focus();
    // Read-only PM views do not focus their content DOM. Focus the existing scroll region, without adding document attributes.
    if (!this.editor.isEditable) this.paperScroll.focus({ preventScroll: true });
  }

  private focusItem(index: number): void {
    this.buttons.forEach((button, position) => {
      button.tabIndex = position === index ? 0 : -1;
    });
    this.buttons[index]?.focus();
  }

  private setStatus(text: string): void {
    if (this.status.textContent !== text) this.status.textContent = text;
  }
}

function sameContext(
  first: OutlineCurrentDocument,
  second: OutlineCurrentDocument | null,
): boolean {
  return (
    !!second &&
    first.document === second.document &&
    first.pageId === second.pageId &&
    first.sessionId === second.sessionId
  );
}
