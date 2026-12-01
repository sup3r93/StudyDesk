import type { Editor } from '@tiptap/core';
import { createRibbonIcon } from './ribbon-icons';
import { resolveRibbonMenuLayout, ribbonMenuItemIndex } from './ribbon-menu-layout';
import type { RibbonMenuRect } from './ribbon-menu-layout';
import { applyTextFormat, captureTextFormat, changeTextCase } from './ribbon-text-tools';
import type { CaseMode, TextFormatSnapshot } from './ribbon-text-tools';
import type { Translate } from './study-templates';

/** Own a compact case menu and an in-memory visual-format snapshot, never the OS clipboard. */
export class RibbonTextTools {
  private readonly root: HTMLElement;
  private readonly menu: HTMLElement;
  private readonly status: HTMLElement;
  private readonly notice: HTMLElement;
  private readonly items: HTMLButtonElement[] = [];
  private readonly doc: Document;
  private readonly view: Window;
  private copied: TextFormatSnapshot | null = null;
  private trigger: HTMLButtonElement | null = null;
  private statusKey: string | null = null;
  private noticeKey: string | null = null;
  private noticeTimer: number | null = null;
  private epoch = 0;
  private listening = false;

  constructor(
    host: HTMLElement,
    private readonly editor: Editor,
    private readonly translate: Translate,
  ) {
    this.doc = host.ownerDocument;
    const view = this.doc.defaultView;
    if (!view || !this.doc.body) throw new Error('The ribbon menu requires a document viewport.');
    this.view = view;
    this.root = this.doc.createElement('div');
    this.root.id = 'ribbon-case-menu-portal';
    this.root.className = 'ribbon-case-menu';
    this.menu = this.doc.createElement('div');
    this.menu.id = 'ribbon-text-tools';
    this.menu.setAttribute('role', 'menu');
    this.root.append(this.menu);
    this.root.style.position = 'fixed';
    this.root.style.overflowY = 'auto';
    this.root.hidden = true;
    for (const [index, mode] of (
      ['upper', 'lower', 'sentence', 'title', 'toggle'] as const
    ).entries()) {
      const button = this.doc.createElement('button');
      button.type = 'button';
      button.className = 'ribbon-case-menu-item';
      button.setAttribute('role', 'menuitem');
      button.tabIndex = index === 0 ? 0 : -1;
      button.dataset.title = `editor.case.${mode}`;
      const label = this.doc.createElement('span');
      label.dataset.label = `editor.case.${mode}`;
      button.append(createRibbonIcon(`editor.case.${mode}`), label);
      button.addEventListener('mousedown', (event) => event.preventDefault());
      button.addEventListener('click', () => this.case(mode));
      button.addEventListener('focus', () => this.roving(index));
      this.menu.append(button);
      this.items.push(button);
    }
    this.status = this.doc.createElement('p');
    this.status.className = 'ribbon-menu-status';
    this.status.setAttribute('role', 'status');
    this.status.setAttribute('aria-live', 'polite');
    this.status.hidden = true;
    this.root.append(this.status);
    this.root.addEventListener('keydown', (event) => this.menuKey(event));
    this.notice = this.doc.createElement('p');
    this.notice.className = 'ribbon-format-notice';
    this.notice.setAttribute('role', 'status');
    this.notice.setAttribute('aria-live', 'polite');
    this.notice.style.position = 'fixed';
    this.notice.style.pointerEvents = 'none';
    this.notice.hidden = true;
    // Both surfaces are portals. They never increase toolbar height or participate in its scrolling layout.
    this.doc.body.append(this.root, this.notice);
    this.refreshLanguage();
  }

  get isOpen(): boolean {
    return !this.root.hidden;
  }
  get hasFormat(): boolean {
    return this.copied !== null;
  }

  open(trigger: HTMLButtonElement, last = false): void {
    if (!this.editable() || trigger.disabled || !this.visible(trigger)) return;
    if (this.isOpen && this.trigger === trigger) {
      this.close(true);
      return;
    }
    this.close(false);
    this.epoch++;
    this.trigger = trigger;
    trigger.setAttribute('aria-controls', this.menu.id);
    trigger.setAttribute('aria-expanded', 'true');
    this.root.hidden = false;
    this.root.style.visibility = 'hidden';
    if (!this.position()) {
      this.close(false);
      return;
    }
    this.root.style.visibility = '';
    this.listen();
    this.focusItem(last ? this.items.length - 1 : 0);
  }

  /** Context closure cancels owned listeners/notices without changing editor selection or copied visual data. */
  close(restoreFocus: boolean): void {
    this.epoch++;
    this.root.hidden = true;
    this.root.style.visibility = '';
    const trigger = this.trigger;
    trigger?.setAttribute('aria-expanded', 'false');
    this.trigger = null;
    this.unlisten();
    this.statusKey = null;
    this.status.textContent = '';
    this.status.hidden = true;
    this.hideNotice();
    if (restoreFocus && this.editable() && trigger && !trigger.disabled && this.visible(trigger))
      trigger.focus({ preventScroll: true });
  }

  /** Called by the separate Format ribbon button; capture never includes note text or semantic links. */
  captureFormat(): void {
    this.close(false);
    if (!this.editable()) return;
    const epoch = this.epoch;
    const captured = captureTextFormat(this.editor);
    if (epoch !== this.epoch || !this.editable()) return;
    if (captured) {
      this.copied = captured;
      this.showNotice('editor.formatPainter.copied');
      this.focusEditor();
    } else this.showNotice('editor.formatPainter.unavailable');
  }

  /** A false helper result is a refusal/no-op, never an acknowledgement or a forced editor focus. */
  applyFormat(): void {
    this.close(false);
    if (!this.editable()) return;
    if (!this.copied) {
      this.showNotice('editor.formatPainter.unavailable');
      return;
    }
    const epoch = this.epoch;
    const changed = applyTextFormat(this.editor, this.copied);
    if (epoch !== this.epoch || !this.editable()) return;
    this.showNotice(changed ? 'editor.formatPainter.applied' : 'editor.textTools.unchanged');
    if (changed) this.focusEditor();
  }

  refreshLanguage(): void {
    this.menu.setAttribute('aria-label', this.translate('editor.case.label'));
    for (const element of this.root.querySelectorAll<HTMLElement>('[data-label]'))
      element.textContent = this.translate(element.dataset.label!);
    for (const button of this.items) {
      const label = this.translate(button.dataset.title!);
      button.title = label;
      button.setAttribute('aria-label', label);
    }
    if (this.statusKey) this.status.textContent = this.translate(this.statusKey);
    if (this.noticeKey) this.notice.textContent = this.translate(this.noticeKey);
    if (this.isOpen && (!this.editable() || !this.position())) this.close(false);
  }

  private case(mode: CaseMode): void {
    if (!this.isOpen) return;
    if (!this.editable()) {
      this.close(false);
      return;
    }
    if (this.editor.state.selection.empty) {
      this.feedback('editor.case.selectText');
      return;
    }
    const epoch = this.epoch;
    const changed = changeTextCase(
      this.editor,
      mode,
      this.doc.documentElement.lang === 'it' ? 'it' : 'en',
    );
    if (epoch !== this.epoch || !this.editable()) return;
    if (changed) {
      this.close(false);
      this.focusEditor();
    } else this.feedback('editor.textTools.unchanged');
  }

  private menuKey(event: KeyboardEvent): void {
    if (event.defaultPrevented || event.isComposing || !this.isOpen) return;
    if (!this.editable()) {
      this.close(false);
      return;
    }
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      this.close(true);
      return;
    }
    if (event.key === 'Tab') {
      const anchor = this.trigger;
      const target = this.tabTarget(event.shiftKey ? -1 : 1);
      this.close(false);
      if (target) {
        event.preventDefault();
        target.focus();
      } else if (anchor && !anchor.disabled && this.visible(anchor)) {
        // Let native Tab leave the frame when no next logical control exists; never force editor focus.
        anchor.focus({ preventScroll: true });
      }
      return;
    }
    if (event.altKey || event.ctrlKey || event.metaKey) return;
    const index = this.items.indexOf(this.doc.activeElement as HTMLButtonElement);
    const next = ribbonMenuItemIndex(event.key, index, this.items.length);
    if (next !== null) {
      event.preventDefault();
      event.stopPropagation();
      this.focusItem(next);
    }
  }

  private tabTarget(direction: 1 | -1): HTMLElement | null {
    const anchor = this.trigger;
    if (!anchor) return null;
    const editorRoot = this.editor.view.dom;
    const candidates = Array.from(
      this.doc.querySelectorAll<HTMLElement>(
        'a[href],button,input:not([type="hidden"]),select,textarea,[tabindex],[contenteditable="true"]',
      ),
    )
      .filter(
        (element) =>
          element.tabIndex >= 0 &&
          !element.matches(':disabled') &&
          !this.root.contains(element) &&
          element !== this.notice &&
          !editorRoot.contains(element) &&
          this.visible(element),
      )
      .map((element, order) => ({ element, order }))
      .sort((left, right) => {
        const a = left.element.tabIndex > 0 ? left.element.tabIndex : Infinity;
        const b = right.element.tabIndex > 0 ? right.element.tabIndex : Infinity;
        return a === b ? left.order - right.order : a - b;
      });
    const index = candidates.findIndex(({ element }) => element === anchor);
    return index < 0 ? null : (candidates[index + direction]?.element ?? null);
  }

  private roving(index: number): void {
    this.items.forEach((item, current) => {
      item.tabIndex = current === index ? 0 : -1;
    });
  }
  private focusItem(index: number): void {
    const item = this.items[index];
    if (!item || !this.isOpen) return;
    this.roving(index);
    item.focus({ preventScroll: true });
    item.scrollIntoView({ block: 'nearest' });
  }

  private position(): boolean {
    if (!this.trigger || !this.visible(this.trigger)) return false;
    const visual = this.view.visualViewport;
    const viewport: RibbonMenuRect = {
      left: visual?.offsetLeft ?? 0,
      top: visual?.offsetTop ?? 0,
      width: visual?.width ?? this.view.innerWidth,
      height: visual?.height ?? this.view.innerHeight,
    };
    this.root.style.width = `${Math.max(1, Math.min(260, viewport.width - 16))}px`;
    const anchor = this.trigger.getBoundingClientRect();
    const naturalHeight = this.root.scrollHeight + this.root.offsetHeight - this.root.clientHeight;
    const placement = resolveRibbonMenuLayout(anchor, viewport, naturalHeight);
    if (!placement) return false;
    this.root.style.left = `${placement.left}px`;
    this.root.style.top = `${placement.top}px`;
    this.root.style.width = `${placement.width}px`;
    this.root.style.maxHeight = `${placement.maxHeight}px`;
    return true;
  }

  private feedback(key: string): void {
    this.statusKey = key;
    this.status.textContent = this.translate(key);
    this.status.hidden = false;
    if (this.isOpen && !this.position()) this.close(false);
  }

  private showNotice(key: string): void {
    this.hideNotice();
    this.noticeKey = key;
    this.notice.textContent = this.translate(key);
    this.notice.hidden = false;
    this.view.addEventListener('pagehide', this.pageHide);
    this.noticeTimer = this.view.setTimeout(() => this.hideNotice(), 4000);
  }
  private hideNotice(): void {
    if (this.noticeTimer !== null) this.view.clearTimeout(this.noticeTimer);
    this.noticeTimer = null;
    this.noticeKey = null;
    this.notice.hidden = true;
    this.notice.textContent = '';
    if (!this.listening) this.view.removeEventListener('pagehide', this.pageHide);
  }

  private readonly outsidePointer = (event: PointerEvent): void => {
    if (!this.inside(event.target)) this.close(false);
  };
  private readonly outsideFocus = (event: FocusEvent): void => {
    if (!this.inside(event.target)) this.close(false);
  };
  private readonly viewportChanged = (): void => this.close(false);
  private readonly scrolled = (event: Event): void => {
    if (!(event.target instanceof Node) || !this.root.contains(event.target)) this.close(false);
  };
  private readonly pageHide = (): void => this.close(false);

  private inside(target: EventTarget | null): boolean {
    return (
      target instanceof Node &&
      (this.root.contains(target) || this.trigger?.contains(target) === true)
    );
  }
  private listen(): void {
    if (this.listening) return;
    this.listening = true;
    this.doc.addEventListener('pointerdown', this.outsidePointer, true);
    this.doc.addEventListener('focusin', this.outsideFocus, true);
    this.doc.addEventListener('scroll', this.scrolled, true);
    this.view.addEventListener('resize', this.viewportChanged);
    this.view.addEventListener('blur', this.viewportChanged);
    this.view.addEventListener('pagehide', this.pageHide);
    this.view.visualViewport?.addEventListener('resize', this.viewportChanged);
    this.view.visualViewport?.addEventListener('scroll', this.viewportChanged);
  }
  private unlisten(): void {
    if (!this.listening) return;
    this.listening = false;
    this.doc.removeEventListener('pointerdown', this.outsidePointer, true);
    this.doc.removeEventListener('focusin', this.outsideFocus, true);
    this.doc.removeEventListener('scroll', this.scrolled, true);
    this.view.removeEventListener('resize', this.viewportChanged);
    this.view.removeEventListener('blur', this.viewportChanged);
    this.view.removeEventListener('pagehide', this.pageHide);
    this.view.visualViewport?.removeEventListener('resize', this.viewportChanged);
    this.view.visualViewport?.removeEventListener('scroll', this.viewportChanged);
  }
  private editable(): boolean {
    return !this.editor.isDestroyed && this.editor.isEditable;
  }
  private visible(element: HTMLElement): boolean {
    return (
      element.isConnected &&
      !element.closest('[hidden], [inert], [aria-hidden="true"]') &&
      element.getClientRects().length > 0 &&
      !['hidden', 'collapse'].includes(this.view.getComputedStyle(element).visibility)
    );
  }
  private focusEditor(): void {
    if (this.editable() && this.visible(this.editor.view.dom)) this.editor.view.focus();
  }
}
