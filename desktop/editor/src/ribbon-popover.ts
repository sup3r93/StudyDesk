import { resolveRibbonPopoverLayout, ribbonPopoverKeyAction } from './ribbon-popover-layout';
import type { RibbonPopoverRect } from './ribbon-popover-layout';

export interface RibbonPopoverOptions {
  readonly width: number;
  readonly label: () => string;
  readonly isAvailable: () => boolean;
  readonly scrollRegion?: HTMLElement;
  readonly onClosed?: () => void;
}
const activePopovers = new WeakMap<Document, RibbonPopover>();
const controls =
  'a[href],area[href],button,input:not([type="hidden"]),select,textarea,summary,[tabindex],[contenteditable="true"]';

/** A view-only form portal. It owns neither editor commands nor form values or persistent settings. */
export class RibbonPopover {
  private readonly panel: HTMLElement;
  private readonly options: RibbonPopoverOptions;
  private readonly doc: Document;
  private readonly view: Window;
  private trigger: HTMLElement | null = null;
  private lastFocused: HTMLElement | null = null;
  private opened = false;
  private listening = false;
  private observer: ResizeObserver | null = null;
  private frame: number | null = null;

  constructor(panel: HTMLElement, options: RibbonPopoverOptions) {
    const doc = panel.ownerDocument,
      view = doc.defaultView;
    if (
      !view ||
      !doc.body ||
      !panel.id ||
      /\s/u.test(panel.id) ||
      !Number.isFinite(options.width) ||
      options.width <= 0
    )
      throw new Error(
        'The ribbon popover requires an identified panel, a viewport and a positive width.',
      );
    this.panel = panel;
    this.options = { ...options };
    this.doc = doc;
    this.view = view;
    panel.classList.add('ribbon-popover');
    panel.setAttribute('role', 'dialog');
    panel.setAttribute('aria-modal', 'false');
    if (!panel.hasAttribute('tabindex')) panel.tabIndex = -1;
    panel.hidden = true;
    panel.style.position = 'fixed';
    panel.style.boxSizing = 'border-box';
    panel.style.minWidth = '0';
    panel.style.overflow = 'auto';
    doc.body.append(panel);
  }

  get isOpen(): boolean {
    return this.opened;
  }

  /** Opening an already visible form repositions/refocuses it; it never toggles or rebuilds its fields. */
  open(trigger: HTMLElement, focusTarget?: HTMLElement): boolean {
    if (!this.available() || trigger.ownerDocument !== this.doc || !this.usable(trigger)) {
      if (this.opened) this.close(false);
      return false;
    }
    const active = activePopovers.get(this.doc);
    if (active && active !== this) {
      active.close(false);
      // A caller callback may intentionally open another surface; do not overwrite that ownership.
      if (activePopovers.has(this.doc)) return false;
    }
    const wasOpen = this.opened;
    if (this.trigger && this.trigger !== trigger)
      this.trigger.setAttribute('aria-expanded', 'false');
    this.trigger = trigger;
    trigger.setAttribute('aria-controls', this.panel.id);
    trigger.setAttribute('aria-haspopup', 'dialog');
    trigger.setAttribute('aria-expanded', 'true');
    this.panel.setAttribute('aria-label', this.options.label());
    this.panel.hidden = false;
    if (!wasOpen) this.panel.style.visibility = 'hidden';
    if (!this.position()) {
      if (wasOpen) this.close(false);
      else {
        this.panel.hidden = true;
        this.panel.style.visibility = '';
        trigger.setAttribute('aria-expanded', 'false');
        this.trigger = null;
      }
      return false;
    }
    this.panel.style.visibility = '';
    this.opened = true;
    activePopovers.set(this.doc, this);
    this.listen();
    const target = this.insideFocusable(focusTarget)
      ? focusTarget
      : this.insideFocusable(this.lastFocused)
        ? this.lastFocused
        : (this.orderedControls(this.panel)[0] ?? this.panel);
    target.focus({ preventScroll: true });
    return true;
  }

  close(restoreFocus: boolean): void {
    if (!this.opened) return;
    this.opened = false;
    this.unlisten();
    if (activePopovers.get(this.doc) === this) activePopovers.delete(this.doc);
    const trigger = this.trigger;
    this.trigger = null;
    this.panel.hidden = true;
    this.panel.style.visibility = '';
    trigger?.setAttribute('aria-expanded', 'false');
    this.options.onClosed?.();
    if (restoreFocus && trigger && this.available() && this.usable(trigger))
      trigger.focus({ preventScroll: true });
  }

  /** Locale/context/reflow refresh does not reset a field, move focus or dispatch an editor transaction. */
  refresh(): boolean {
    this.panel.setAttribute('aria-label', this.options.label());
    if (!this.opened) return false;
    if (!this.available() || !this.position()) {
      this.close(false);
      return false;
    }
    return true;
  }

  private available(): boolean {
    return this.options.isAvailable();
  }
  private visible(element: HTMLElement): boolean {
    if (
      !element.isConnected ||
      element.closest('[hidden],[inert]') ||
      element.getClientRects().length === 0
    )
      return false;
    const style = this.view.getComputedStyle(element);
    return (
      style.display !== 'none' && style.visibility !== 'hidden' && style.visibility !== 'collapse'
    );
  }
  private usable(element: HTMLElement): boolean {
    return (
      this.visible(element) &&
      !element.matches(':disabled') &&
      element.getAttribute('aria-disabled') !== 'true'
    );
  }
  private insideFocusable(element: HTMLElement | null | undefined): element is HTMLElement {
    return !!element && this.panel.contains(element) && this.usable(element);
  }
  private inside(event: Event): boolean {
    const path = event.composedPath();
    return path.includes(this.panel) || (!!this.trigger && path.includes(this.trigger));
  }
  private orderedControls(scope: Document | HTMLElement): HTMLElement[] {
    return Array.from(scope.querySelectorAll<HTMLElement>(controls))
      .filter(
        (element) =>
          this.visible(element) &&
          !element.matches(':disabled') &&
          (element.tabIndex >= 0 ||
            (element.isContentEditable && !element.hasAttribute('tabindex'))),
      )
      .map((element, order) => ({ element, order }))
      .sort((left, right) => {
        const a = left.element.tabIndex > 0 ? left.element.tabIndex : Infinity;
        const b = right.element.tabIndex > 0 ? right.element.tabIndex : Infinity;
        return a === b ? left.order - right.order : a - b;
      })
      .map(({ element }) => element);
  }
  private nextControl(): HTMLElement | null {
    const candidates = this.orderedControls(this.doc).filter(
      (element) => !this.panel.contains(element),
    );
    const index = candidates.indexOf(this.trigger!);
    const target = index < 0 ? null : (candidates[index + 1] ?? null);
    // Let native Tab enter an editing surface if it is the next stop; never force editor focus ourselves.
    return target?.closest('[contenteditable]') ? null : target;
  }

  private position(): boolean {
    if (!this.trigger || !this.usable(this.trigger)) return false;
    const visual = this.view.visualViewport;
    const viewport: RibbonPopoverRect = {
      left: visual?.offsetLeft ?? 0,
      top: visual?.offsetTop ?? 0,
      width: visual?.width ?? this.view.innerWidth,
      height: visual?.height ?? this.view.innerHeight,
    };
    this.pixelStyle('width', Math.max(1, Math.min(this.options.width, viewport.width - 16)));
    // scrollHeight includes clipped content: keep the current cap instead of oscillating the observed size.
    const height = Math.max(
      this.panel.getBoundingClientRect().height,
      this.panel.scrollHeight + this.panel.offsetHeight - this.panel.clientHeight,
    );
    const placement = resolveRibbonPopoverLayout(
      this.trigger.getBoundingClientRect(),
      viewport,
      height,
      this.options.width,
    );
    if (!placement) return false;
    this.pixelStyle('left', placement.left);
    this.pixelStyle('top', placement.top);
    this.pixelStyle('width', placement.width);
    this.pixelStyle('maxHeight', placement.maxHeight);
    return true;
  }
  private pixelStyle(property: 'left' | 'top' | 'width' | 'maxHeight', value: number): void {
    const pixels = `${value}px`;
    if (this.panel.style[property] !== pixels) this.panel.style[property] = pixels;
  }
  private readonly pointer = (event: PointerEvent): void => {
    if (!this.available() || !this.inside(event)) this.close(false);
  };
  private readonly focus = (event: FocusEvent): void => {
    if (!this.available() || !this.inside(event)) {
      this.close(false);
      return;
    }
    const target = event.target as HTMLElement | null;
    if (this.insideFocusable(target)) this.lastFocused = target;
  };
  private readonly key = (event: KeyboardEvent): void => {
    if (!this.available()) {
      this.close(false);
      return;
    }
    if (
      event.defaultPrevented ||
      event.isComposing ||
      event.altKey ||
      event.ctrlKey ||
      event.metaKey
    )
      return;
    const fields = this.orderedControls(this.panel);
    const action = ribbonPopoverKeyAction(
      event.key,
      fields.indexOf(this.doc.activeElement as HTMLElement),
      fields.length,
      event.shiftKey,
    );
    if (action === 'native') return;
    const trigger = this.trigger;
    const target = action === 'next-control' ? this.nextControl() : trigger;
    this.close(false);
    event.stopPropagation();
    if (target && this.usable(target)) {
      event.preventDefault();
      target.focus({ preventScroll: true });
    } else if (trigger && this.usable(trigger)) {
      // The native Tab default can leave the frame when no next logical control exists.
      trigger.focus({ preventScroll: true });
      if (event.key === 'Escape') event.preventDefault();
    }
  };
  private readonly scroll = (event: Event): void => {
    if (!this.available()) {
      this.close(false);
      return;
    }
    const path = event.composedPath();
    if (path.includes(this.panel)) return;
    const region = this.options.scrollRegion;
    if (region?.ownerDocument === this.doc && path.includes(region)) {
      // Find navigation may scroll its own paper region while the query field keeps focus.
      this.reflow();
      return;
    }
    this.close(false);
  };
  private readonly pageHide = (): void => this.close(false);
  private readonly reflow = (): void => {
    if (this.frame !== null || !this.opened) return;
    this.frame = this.view.requestAnimationFrame(() => {
      this.frame = null;
      this.refresh();
    });
  };

  private listen(): void {
    if (this.listening) return;
    this.listening = true;
    this.doc.addEventListener('pointerdown', this.pointer, true);
    this.doc.addEventListener('focusin', this.focus, true);
    this.panel.addEventListener('keydown', this.key);
    this.view.addEventListener('scroll', this.scroll, true);
    this.view.addEventListener('resize', this.reflow);
    this.view.addEventListener('pagehide', this.pageHide);
    this.view.visualViewport?.addEventListener('resize', this.reflow);
    this.view.visualViewport?.addEventListener('scroll', this.pageHide);
    if (typeof ResizeObserver !== 'undefined') {
      this.observer = new ResizeObserver(this.reflow);
      this.observer.observe(this.trigger!);
      this.observer.observe(this.panel);
      this.observer.observe(this.doc.body);
    }
    // Window blur is deliberately ignored: native color/select pickers must keep the form open.
  }
  private unlisten(): void {
    if (!this.listening) return;
    this.listening = false;
    this.doc.removeEventListener('pointerdown', this.pointer, true);
    this.doc.removeEventListener('focusin', this.focus, true);
    this.panel.removeEventListener('keydown', this.key);
    this.view.removeEventListener('scroll', this.scroll, true);
    this.view.removeEventListener('resize', this.reflow);
    this.view.removeEventListener('pagehide', this.pageHide);
    this.view.visualViewport?.removeEventListener('resize', this.reflow);
    this.view.visualViewport?.removeEventListener('scroll', this.pageHide);
    this.observer?.disconnect();
    this.observer = null;
    if (this.frame !== null) this.view.cancelAnimationFrame(this.frame);
    this.frame = null;
  }
}
