'use strict';

/** Additional test-only observations/actions; the copied r26 fixture only receives repository formatting. */
function installR30RichActions() {
  const probe = installR26RichRuntimeProbe();
  const editor = document.querySelector('.tiptap');
  const panel = document.getElementById('ribbon-rich-objects');
  let retainedViews = [];
  let ordinarySelection = null;
  let rememberedFocus = null;
  // The conservative installation baseline also covers a click preceding this observer.
  let clickBaselineAt = Date.now();
  let trustedDownObserved = false;
  let pendingTrustedDown = null;
  let expectedPointerElement = null;
  let lastPointerPoint = null;
  let lastDownGap = 0;
  let readyGap = 0;
  let pointGap = 0;
  let trustedDownCount = 0;
  let trustedUpCount = 0;
  let trustedClickCount = 0;
  const emptyEvent = () => ({
    observed: false,
    trusted: false,
    expectedTarget: false,
    expectedHit: false,
    x: 0,
    y: 0,
    detail: 0,
    buttons: 0,
  });
  let lastDown = emptyEvent();
  let lastUp = emptyEvent();
  let lastClick = emptyEvent();
  const eventFacts = (event) => ({
    observed: true,
    trusted: event.isTrusted,
    expectedTarget: !!expectedPointerElement?.contains(event.target),
    expectedHit: !!expectedPointerElement?.contains(
      document.elementFromPoint(event.clientX, event.clientY),
    ),
    x: Number.isFinite(event.clientX) ? event.clientX : 0,
    y: Number.isFinite(event.clientY) ? event.clientY : 0,
    detail: Number.isFinite(event.detail) ? event.detail : 0,
    buttons: Number.isFinite(event.buttons) ? event.buttons : 0,
  });
  const observeDown = (event) => {
    if (!editor.contains(event.target)) return;
    lastDown = eventFacts(event);
    if (event.isTrusted) {
      lastDownGap = Date.now() - clickBaselineAt;
      trustedDownCount++;
      pendingTrustedDown = event;
    }
  };
  // Document bubbling follows ProseMirror's editor handler. Its timestamp is conservative.
  const observeDownCompleted = (event) => {
    if (event !== pendingTrustedDown) return;
    clickBaselineAt = Date.now();
    trustedDownObserved = true;
    pendingTrustedDown = null;
  };
  const observeUp = (event) => {
    if (!editor.contains(event.target)) return;
    lastUp = eventFacts(event);
    if (event.isTrusted) trustedUpCount++;
  };
  const observeClick = (event) => {
    if (!editor.contains(event.target)) return;
    lastClick = eventFacts(event);
    if (event.isTrusted) trustedClickCount++;
  };
  document.addEventListener('mousedown', observeDown, { capture: true, passive: true });
  document.addEventListener('mousedown', observeDownCompleted, { passive: true });
  document.addEventListener('mouseup', observeUp, { capture: true, passive: true });
  document.addEventListener('click', observeClick, { capture: true, passive: true });
  const rememberPoint = (element, location) => {
    expectedPointerElement = element;
    const hit = document.elementFromPoint(location.x, location.y);
    lastPointerPoint = {
      x: location.x,
      y: location.y,
      expectedHit: !!element?.contains(hit),
    };
    pointGap = Date.now() - clickBaselineAt;
  };
  const read = () => JSON.parse(window.studyDesk.snapshot()).content;
  const plain = (node) =>
    node.type === 'text' ? node.text : (node.content || []).map(plain).join('');
  const find = (type) => {
    const result = [];
    const visit = (node) => {
      if (node.type === type) result.push(node);
      for (const child of node.content || []) visit(child);
    };
    visit(read());
    return result;
  };
  const visible = (element) =>
    !!element && !element.closest('[hidden]') && element.getClientRects().length > 0;
  const point = (rect) => {
    const left = Math.max(0, rect.left),
      right = Math.min(innerWidth, rect.right);
    const top = Math.max(0, rect.top),
      bottom = Math.min(innerHeight, rect.bottom);
    if (![left, right, top, bottom].every(Number.isFinite) || right - left < 1 || bottom - top < 1)
      throw new Error('The CEF input point is unavailable.');
    return {
      x: (left + right) / 2,
      y: (top + bottom) / 2,
      viewportWidth: innerWidth,
      viewportHeight: innerHeight,
    };
  };
  return Object.freeze({
    probe,
    fillExact(values) {
      if (!probe.fill(values)) return false;
      return Object.entries(values).every(([key, value]) => {
        const field = panel.querySelector('#ribbon-rich-' + key);
        return (
          !!field && (field.type === 'checkbox' ? field.checked === value : field.value === value)
        );
      });
    },
    rememberActive() {
      rememberedFocus = document.activeElement;
      return panel.contains(rememberedFocus);
    },
    nativeTabMovedInside() {
      return (
        visible(panel) &&
        panel.contains(document.activeElement) &&
        document.activeElement !== rememberedFocus
      );
    },
    singleClickReady() {
      readyGap = Date.now() - clickBaselineAt;
      return pendingTrustedDown === null && readyGap >= 501;
    },
    pointForRichNode(type, ordinal) {
      const location = probe.pointForRichNode(type, ordinal);
      const selector =
        type === 'equation'
          ? '.rich-equation'
          : type === 'drawing'
            ? '.rich-drawing'
            : '.rich-text-box';
      rememberPoint(editor.querySelectorAll(selector)[ordinal], location);
      return JSON.stringify({
        ...location,
        viewportWidth: innerWidth,
        viewportHeight: innerHeight,
      });
    },
    ordinaryPoint() {
      const paragraph = editor.querySelector(':scope > p');
      const text = paragraph?.firstChild;
      if (!text || text.nodeType !== Node.TEXT_NODE || text.textContent.length < 20) return null;
      paragraph.scrollIntoView({ behavior: 'instant', block: 'center', inline: 'nearest' });
      const range = document.createRange();
      range.setStart(text, 0);
      range.setEnd(text, 1);
      const location = point(range.getBoundingClientRect());
      rememberPoint(paragraph, location);
      return JSON.stringify(location);
    },
    ordinarySelectionRemembered() {
      const selection = document.getSelection();
      if (!selection || selection.rangeCount !== 1 || selection.isCollapsed) return false;
      const range = selection.getRangeAt(0);
      const paragraph = editor.querySelector(':scope > p');
      if (
        range.startContainer !== paragraph?.firstChild ||
        range.endContainer !== range.startContainer ||
        range.endOffset - range.startOffset !== 1
      )
        return false;
      ordinarySelection = { before: plain(read()), index: range.startOffset, length: 1 };
      return true;
    },
    ordinarySelectionReplaced() {
      return (
        !!ordinarySelection &&
        plain(read()) ===
          ordinarySelection.before.slice(0, ordinarySelection.index) +
            ordinarySelection.before.slice(ordinarySelection.index + ordinarySelection.length)
      );
    },
    bodyTyped(expected) {
      return find('textBox').length === 1 && plain(find('textBox')[0]) === expected;
    },
    loadedTextBoxText(expected) {
      return find('textBox').length === 1 && plain(find('textBox')[0]) === expected;
    },
    textboxAfterDrawing() {
      const content = read().content || [];
      const at = content.findIndex((node) => node.type === 'drawing');
      return (
        at >= 0 &&
        content[at + 1]?.type === 'textBox' &&
        content.filter((node) => node.type === 'drawing').length === 1
      );
    },
    sourceShown(expected) {
      return panel.querySelector('#ribbon-rich-source')?.value === expected;
    },
    fieldShown(key, expected) {
      const field = panel.querySelector('#ribbon-rich-' + key);
      return !!field && field.value === expected;
    },
    footerReachable() {
      const submit = panel.querySelector('button[type="submit"]');
      if (!visible(panel) || !visible(submit)) return false;
      panel.scrollTop = panel.scrollHeight;
      submit.focus({ preventScroll: true });
      const frame = panel.getBoundingClientRect(),
        button = submit.getBoundingClientRect();
      return (
        button.top >= frame.top - 1 &&
        button.bottom <= frame.bottom + 1 &&
        document.activeElement === submit
      );
    },
    rememberViews() {
      retainedViews = Array.from(editor.querySelectorAll('.rich-object-view')).map((figure) => {
        const node = figure.classList.contains('rich-text-box') ? figure : figure.parentElement;
        return { node, text: node.textContent, label: node.getAttribute('aria-label') };
      });
      return retainedViews.length > 0;
    },
    oldViewsDetachedAndUnaffected() {
      return (
        retainedViews.length > 0 &&
        retainedViews.every(
          (value) =>
            !value.node.isConnected &&
            value.node.textContent === value.text &&
            value.node.getAttribute('aria-label') === value.label,
        )
      );
    },
    counts() {
      return JSON.stringify({
        equations: find('equation').length,
        drawings: find('drawing').length,
        textBoxes: find('textBox').length,
      });
    },
    snapshot() {
      return window.studyDesk.snapshot();
    },
    visibleViewport(width, height) {
      return Math.abs(innerWidth - width) <= 2 && Math.abs(innerHeight - height) <= 2;
    },
    summary() {
      const button = document.querySelector(
        '#toolbar button[data-title="editor.richObject.editSelected"]',
      );
      const selection = document.getSelection();
      return {
        ...probe.summary(),
        trustedDownObserved,
        trustedDownPending: pendingTrustedDown !== null,
        trustedDownCount,
        trustedUpCount,
        trustedClickCount,
        lastDownGapMilliseconds: lastDownGap,
        readyGapMilliseconds: readyGap,
        pointGapMilliseconds: pointGap,
        pointObserved: lastPointerPoint !== null,
        pointX: lastPointerPoint?.x ?? 0,
        pointY: lastPointerPoint?.y ?? 0,
        pointHitExpected: lastPointerPoint?.expectedHit === true,
        down: lastDown,
        up: lastUp,
        click: lastClick,
        expectedElementConnected: expectedPointerElement?.isConnected === true,
        selectedExpectedNode: !!expectedPointerElement?.closest('.ProseMirror-selectednode'),
        selectedNodeCount: editor.querySelectorAll('.ProseMirror-selectednode').length,
        editButtonPresent: !!button,
        editButtonVisible: visible(button),
        editButtonDisabled: button?.disabled !== false,
        selectionPresent: !!selection && selection.rangeCount > 0,
        selectionCollapsed: selection?.isCollapsed === true,
        selectionAnchorInEditor: !!selection && editor.contains(selection.anchorNode),
        selectionFocusInEditor: !!selection && editor.contains(selection.focusNode),
        selectionAnchorInExpected:
          !!selection && !!expectedPointerElement?.contains(selection.anchorNode),
        selectionFocusInExpected:
          !!selection && !!expectedPointerElement?.contains(selection.focusNode),
      };
    },
    dispose() {
      document.removeEventListener('mousedown', observeDown, true);
      document.removeEventListener('mousedown', observeDownCompleted);
      document.removeEventListener('mouseup', observeUp, true);
      document.removeEventListener('click', observeClick, true);
      pendingTrustedDown = null;
      expectedPointerElement = null;
      lastPointerPoint = null;
      retainedViews = [];
      ordinarySelection = null;
      rememberedFocus = null;
      return probe.dispose();
    },
  });
}
