'use strict';

/**
 * Future real-CEF fixture, not a product module. Definition alone performs no DOM work.
 * A native CI host must explicitly call this only after qualifying a format-3 Host/bundle pair.
 * No private ProseMirror/editor instance, factory command, debug API, network or OS input is used.
 */
function installR26RichRuntimeProbe() {
  const toolbar = document.getElementById('toolbar');
  const paper = document.getElementById('paper-scroll');
  const editor = document.querySelector('.tiptap');
  const panel = document.getElementById('ribbon-rich-objects');
  const commands = Object.freeze({
    equation: 'editor.equation.label',
    drawing: 'editor.richObject.drawing',
    textBox: 'editor.textBox.label',
  });
  if (
    !toolbar ||
    !paper ||
    !editor ||
    !panel ||
    !window.studyDesk ||
    typeof window.studyDesk.snapshot !== 'function' ||
    Object.values(commands).some(
      (key) => !toolbar.querySelector('button[data-title="' + key + '"]'),
    )
  ) {
    throw new Error('The qualified rich-object runtime is unavailable.');
  }
  const allowedFields = new Set([
    'source',
    'kind',
    'widthUm',
    'heightUm',
    'minHeightUm',
    'alignment',
    'strokeWidthUm',
    'strokeColor',
    'fillColor',
    'transparent',
    'text',
    'paddingUm',
  ]);
  const svgNamespace = 'http://www.w3.org/2000/svg';
  const mathNamespace = 'http://www.w3.org/1998/Math/MathML';
  const mathTags = new Set([
    'math',
    'mrow',
    'mfrac',
    'msqrt',
    'msub',
    'msup',
    'msubsup',
    'mi',
    'mn',
    'mo',
  ]);
  let disposed = false;
  let tool = null;
  let editing = false;
  let trigger = null;
  let baseline = null;
  let candidate = null;
  let stableSamples = 0;
  let phaseBody = null;
  let attemptSnapshot = null;
  let attemptFields = null;
  let savedBody = null;
  let textBoxBody = null;
  let lastEquationCheck = null;

  function live() {
    if (disposed) throw new Error('The runtime fixture has been disposed.');
  }
  function snapshot() {
    live();
    const raw = window.studyDesk.snapshot();
    if (typeof raw !== 'string') throw new Error('The synthetic document is not loaded.');
    const value = JSON.parse(raw);
    if (value?.content?.type !== 'doc') throw new Error('The synthetic snapshot is invalid.');
    return { raw, value, body: JSON.stringify(value.content) };
  }
  function visible(element) {
    return (
      !!element &&
      element.isConnected &&
      !element.closest('[hidden],[inert]') &&
      element.getClientRects().length > 0 &&
      getComputedStyle(element).visibility !== 'hidden'
    );
  }
  function geometry() {
    const bounds = paper.getBoundingClientRect();
    return [
      bounds.left,
      bounds.top,
      bounds.width,
      bounds.height,
      paper.scrollLeft,
      paper.scrollTop,
      toolbar.getBoundingClientRect().height,
    ];
  }
  function sameGeometry(left, right) {
    return (
      !!left &&
      !!right &&
      left.length === right.length &&
      left.every((value, index) => Number.isFinite(value) && Math.abs(value - right[index]) <= 1)
    );
  }
  function floating() {
    if (
      !visible(panel) ||
      panel.parentElement !== document.body ||
      getComputedStyle(panel).position !== 'fixed'
    )
      return false;
    const rect = panel.getBoundingClientRect();
    return (
      [rect.left, rect.top, rect.right, rect.bottom, rect.width, rect.height].every(
        Number.isFinite,
      ) &&
      rect.width > 0 &&
      rect.height > 0 &&
      rect.left >= -1 &&
      rect.top >= -1 &&
      rect.right <= innerWidth + 1 &&
      rect.bottom <= innerHeight + 1
    );
  }
  function rawFields() {
    return JSON.stringify(
      Array.from(panel.querySelectorAll('input,textarea,select')).map((field) => [
        field.id || field.dataset.title || '',
        field.value,
        field.type === 'checkbox' ? field.checked : null,
      ]),
    );
  }
  function nodes(type) {
    const found = [];
    let visited = 0;
    function visit(node, depth) {
      if (++visited > 10000 || depth > 48) throw new Error('The test document exceeds its bound.');
      if (node.type === type) found.push(node);
      for (const child of node.content || []) visit(child, depth + 1);
    }
    visit(snapshot().value.content, 0);
    return found;
  }
  function view(type, ordinal, scope = editor) {
    const selector =
      type === 'equation'
        ? '.rich-equation'
        : type === 'drawing'
          ? '.rich-drawing'
          : '.rich-text-box';
    return scope.querySelectorAll(selector)[ordinal] || null;
  }
  function safeMarkup(root, namespace, tags) {
    if (!root || root.namespaceURI !== namespace || !tags.has(root.localName)) return false;
    for (const element of [root, ...root.querySelectorAll('*')]) {
      if (element.namespaceURI !== namespace || !tags.has(element.localName)) return false;
      for (const attribute of element.attributes) {
        const name = attribute.localName.toLowerCase();
        if (
          name.startsWith('on') ||
          name === 'href' ||
          name === 'src' ||
          /\burl\s*\(/iu.test(attribute.value)
        )
          return false;
      }
    }
    return true;
  }
  function finiteRect(element) {
    const rect = element?.getBoundingClientRect();
    return (
      !!rect &&
      [rect.left, rect.top, rect.width, rect.height].every(Number.isFinite) &&
      rect.width > 0 &&
      rect.height > 0
    );
  }
  function bodyUnchanged() {
    return phaseBody !== null && snapshot().body === phaseBody;
  }
  /** Failure-only facts. Text, source and identity values remain private and are never returned. */
  function equationDiagnostics() {
    const observation = lastEquationCheck;
    const scope = observation?.preview ? panel.querySelector('.ribbon-rich-preview') : editor;
    const figure = observation && scope ? view('equation', observation.ordinal, scope) : null;
    const math = figure?.querySelector('math');
    const fallback = figure?.querySelector('.rich-equation-plain');
    const figureRect = figure?.getBoundingClientRect();
    const mathRect = math?.getBoundingClientRect();
    const fallbackRect = fallback?.getBoundingClientRect();
    const fraction = math?.querySelector('mfrac');
    const numerator = fraction?.children[0];
    const denominator = fraction?.children[1];
    const numeratorRect = numerator?.getBoundingClientRect();
    const denominatorRect = denominator?.getBoundingClientRect();
    const number = (value) => (Number.isFinite(value) ? value : 0);
    const sourceAvailable = typeof observation?.expectedSource === 'string';
    const source = observation
      ? nodes('equation')[observation.ordinal]?.attrs?.equation?.source
      : null;
    const fractionValid =
      !observation?.fraction ||
      (!!fraction &&
        fraction.children.length === 2 &&
        finiteRect(numerator) &&
        finiteRect(denominator) &&
        denominatorRect.top > numeratorRect.top + 1 &&
        numeratorRect.bottom <= denominatorRect.bottom);
    return {
      equationObservationAvailable: observation !== null,
      equationPreview: observation?.preview === true,
      equationExpectedFraction: observation?.fraction === true,
      equationFigureCount: scope?.querySelectorAll('.rich-equation').length ?? 0,
      equationMathCount: figure?.querySelectorAll('math').length ?? 0,
      equationFigureVisible: visible(figure),
      equationMathRectPositive: finiteRect(math),
      equationFallbackRectPositive: finiteRect(fallback),
      equationPlainMatches: !!fallback && fallback.textContent === observation?.expectedPlain,
      equationAriaMatches: !!math && math.getAttribute('aria-label') === observation?.expectedPlain,
      equationMarkupAllowed: safeMarkup(math, mathNamespace, mathTags),
      equationFractionLayoutValid: fractionValid,
      equationSourceExpectationAvailable: sourceAvailable,
      equationSourceMatches: sourceAvailable && source === observation.expectedSource,
      equationFigureWidth: number(figureRect?.width),
      equationFigureHeight: number(figureRect?.height),
      equationMathWidth: number(mathRect?.width),
      equationMathHeight: number(mathRect?.height),
      equationFallbackWidth: number(fallbackRect?.width),
      equationFallbackHeight: number(fallbackRect?.height),
      equationNumeratorTop: number(numeratorRect?.top),
      equationNumeratorBottom: number(numeratorRect?.bottom),
      equationDenominatorTop: number(denominatorRect?.top),
      equationDenominatorBottom: number(denominatorRect?.bottom),
    };
  }
  function clickPoint(element) {
    live();
    if (!visible(element)) throw new Error('The real input target is unavailable.');
    element.scrollIntoView({
      behavior: 'instant',
      block: 'center',
      inline: 'nearest',
    });
    const rect = element.getBoundingClientRect();
    const left = Math.max(0, rect.left),
      right = Math.min(innerWidth, rect.right);
    const top = Math.max(0, rect.top),
      bottom = Math.min(innerHeight, rect.bottom);
    if (right - left < 2 || bottom - top < 2)
      throw new Error('The input target is outside the viewport.');
    // Future native code sends a real CEF mouse event at these view coordinates, never Windows input.
    return { x: (left + right) / 2, y: (top + bottom) / 2 };
  }

  return Object.freeze({
    prepare(nextTool, replaceSelected = false) {
      live();
      if (!Object.hasOwn(commands, nextTool) || typeof replaceSelected !== 'boolean') return false;
      document.getElementById('ribbon-tab-insert').click();
      tool = nextTool;
      editing = replaceSelected;
      trigger = toolbar.querySelector(
        'button[data-title="' +
          (editing ? 'editor.richObject.editSelected' : commands[tool]) +
          '"]',
      );
      if (!trigger || trigger.disabled) return false;
      trigger.scrollIntoView({
        behavior: 'instant',
        block: 'nearest',
        inline: 'nearest',
      });
      phaseBody = snapshot().body;
      baseline = null;
      candidate = null;
      stableSamples = 0;
      return true;
    },
    beginGeometryCapture() {
      live();
      baseline = null;
      candidate = null;
      stableSamples = 0;
      return true;
    },
    captureStableGeometry() {
      live();
      const current = geometry();
      stableSamples = sameGeometry(candidate, current) ? stableSamples + 1 : 0;
      candidate = current;
      if (stableSamples < 2 || !bodyUnchanged()) return false;
      baseline = current;
      return true;
    },
    open() {
      live();
      if (!trigger || trigger.disabled) return false;
      trigger.click();
      return true;
    },
    popupReady() {
      live();
      return (
        floating() &&
        panel.getAttribute('role') === 'dialog' &&
        panel.getAttribute('aria-modal') === 'false' &&
        !!panel.getAttribute('aria-label') &&
        panel.contains(document.activeElement) &&
        trigger?.getAttribute('aria-expanded') === 'true' &&
        bodyUnchanged() &&
        sameGeometry(geometry(), baseline)
      );
    },
    applyNameEquivalent() {
      live();
      const button = panel.querySelector('button[type="submit"][form="ribbon-rich-objects-form"]');
      const label = button?.querySelector('[data-label]');
      const expectedKey = editing ? 'editor.richObject.update' : 'editor.richObject.insert';
      const text = label?.textContent.trim();
      // This reads the actual rendered control; r25's stale Insert aria-label in edit mode must fail.
      return (
        visible(button) &&
        label?.dataset.label === expectedKey &&
        !!text &&
        !text.startsWith('editor.') &&
        button.getAttribute('aria-label') === text &&
        button.title === text
      );
    },
    fill(values) {
      live();
      if (!floating() || !values || typeof values !== 'object' || Array.isArray(values))
        return false;
      for (const [key, raw] of Object.entries(values)) {
        if (!allowedFields.has(key)) return false;
        const field = panel.querySelector('#ribbon-rich-' + key);
        if (!visible(field) || field.disabled) return false;
        if (field.type === 'checkbox') {
          if (typeof raw !== 'boolean') return false;
          field.checked = raw;
        } else {
          if (typeof raw !== 'string') return false;
          field.value = raw;
        }
        field.dispatchEvent(new Event('input', { bubbles: true }));
        field.dispatchEvent(new Event('change', { bubbles: true }));
      }
      return true;
    },
    rememberAttempt() {
      live();
      attemptSnapshot = snapshot().raw;
      attemptFields = rawFields();
      return true;
    },
    preview() {
      live();
      const button = panel.querySelector('button[data-title="editor.richObject.preview"]');
      if (!visible(button) || button.disabled) return false;
      button.click();
      return true;
    },
    submit() {
      live();
      const button = panel.querySelector('button[type="submit"][form="ribbon-rich-objects-form"]');
      if (!visible(button) || button.disabled) return false;
      button.click();
      return true;
    },
    unchangedAttempt() {
      live();
      return snapshot().raw === attemptSnapshot && rawFields() === attemptFields;
    },
    rejected() {
      live();
      const status = panel.querySelector('#ribbon-rich-objects-status');
      const target = panel.querySelector('[aria-invalid="true"]') || status;
      return (
        floating() &&
        !!status?.textContent.trim() &&
        document.activeElement === target &&
        this.unchangedAttempt() &&
        sameGeometry(geometry(), baseline)
      );
    },
    equationRendered(
      ordinal,
      expectedPlain,
      fraction = false,
      preview = false,
      expectedSource = null,
    ) {
      live();
      lastEquationCheck = { ordinal, expectedPlain, fraction, preview, expectedSource };
      const scope = preview ? panel.querySelector('.ribbon-rich-preview') : editor;
      const figure = view('equation', ordinal, scope);
      const math = figure?.querySelector('math');
      const fallback = figure?.querySelector('.rich-equation-plain');
      if (
        !visible(figure) ||
        !finiteRect(math) ||
        !finiteRect(fallback) ||
        fallback.textContent !== expectedPlain ||
        math.getAttribute('aria-label') !== expectedPlain ||
        !safeMarkup(math, mathNamespace, mathTags)
      )
        return false;
      if (fraction) {
        const node = math.querySelector('mfrac');
        if (
          !node ||
          node.children.length !== 2 ||
          !finiteRect(node.children[0]) ||
          !finiteRect(node.children[1])
        )
          return false;
        const numerator = node.children[0].getBoundingClientRect();
        const denominator = node.children[1].getBoundingClientRect();
        // Actual CEF MathML layout must separate the numerator and denominator, not merely expose tags.
        if (denominator.top <= numerator.top + 1 || numerator.bottom > denominator.bottom)
          return false;
      }
      return true;
    },
    drawingRendered(ordinal, expectedText, preview = false) {
      live();
      const scope = preview ? panel.querySelector('.ribbon-rich-preview') : editor;
      const figure = view('drawing', ordinal, scope);
      const svg = figure?.querySelector('svg');
      const caption = figure?.querySelector('.rich-drawing-text');
      if (
        !visible(figure) ||
        !finiteRect(svg) ||
        !caption ||
        (expectedText.length > 0 && !finiteRect(caption)) ||
        caption.textContent !== expectedText ||
        !safeMarkup(svg, svgNamespace, new Set(['svg', 'rect', 'ellipse', 'line', 'polygon'])) ||
        svg.getAttribute('preserveAspectRatio') !== 'xMidYMid meet'
      )
        return false;
      const box = svg.viewBox.baseVal;
      if (!(box.width > 0 && box.height > 0)) return false;
      for (const primitive of svg.children) {
        const bounds = primitive.getBBox();
        const stroke = Number(primitive.getAttribute('stroke-width')) / 2;
        if (
          ![bounds.x, bounds.y, bounds.width, bounds.height, stroke].every(Number.isFinite) ||
          bounds.x - stroke < -1 ||
          bounds.y - stroke < -1 ||
          bounds.x + bounds.width + stroke > box.width + 1 ||
          bounds.y + bounds.height + stroke > box.height + 1
        )
          return false;
      }
      const frame = figure.getBoundingClientRect(),
        text = caption.getBoundingClientRect();
      return (
        frame.bottom >= text.bottom - 1 &&
        caption.scrollHeight <= caption.clientHeight + 2 &&
        getComputedStyle(caption).overflowY !== 'hidden'
      );
    },
    textBoxExpanded(ordinal, expectedText) {
      live();
      const frame = view('textBox', ordinal);
      const content = frame?.querySelector('.rich-text-box-content');
      if (!visible(frame) || !finiteRect(content) || content.textContent !== expectedText)
        return false;
      const bounds = frame.getBoundingClientRect(),
        body = content.getBoundingClientRect();
      const minimum = Number.parseFloat(getComputedStyle(frame).minHeight);
      return (
        frame.clientHeight > minimum + 2 &&
        bounds.bottom >= body.bottom - 1 &&
        frame.scrollHeight <= frame.clientHeight + 2 &&
        content.scrollHeight <= content.clientHeight + 2 &&
        getComputedStyle(frame).overflowY !== 'hidden'
      );
    },
    rememberTextBoxBody(ordinal) {
      live();
      const node = nodes('textBox')[ordinal];
      if (!node) return false;
      textBoxBody = JSON.stringify(node.content);
      return true;
    },
    textBoxBodyRetained(ordinal) {
      live();
      const node = nodes('textBox')[ordinal];
      return !!node && textBoxBody !== null && JSON.stringify(node.content) === textBoxBody;
    },
    modelPayloadEquals(type, ordinal, expected) {
      live();
      if (!Object.hasOwn(commands, type)) return false;
      const node = nodes(type)[ordinal];
      return (
        !!node &&
        JSON.stringify(node.attrs?.[type === 'textBox' ? 'layout' : type]) ===
          JSON.stringify(expected)
      );
    },
    changedAndFocused(type, expectedCount) {
      live();
      return (
        !visible(panel) &&
        document.activeElement === editor &&
        !bodyUnchanged() &&
        snapshot().value.content.attrs?.documentFormatVersion === 3 &&
        nodes(type).length === expectedCount
      );
    },
    undoRestored() {
      live();
      return document.activeElement === editor && bodyUnchanged();
    },
    escaped() {
      live();
      return (
        !visible(panel) &&
        document.activeElement === trigger &&
        trigger?.getAttribute('aria-expanded') === 'false' &&
        bodyUnchanged() &&
        sameGeometry(geometry(), baseline)
      );
    },
    closedWithoutOldFocus() {
      live();
      return (
        !visible(panel) &&
        !panel.contains(document.activeElement) &&
        document.activeElement !== trigger
      );
    },
    pointForRichNode(type, ordinal) {
      const figure = view(type, ordinal);
      return clickPoint(
        type === 'drawing'
          ? figure?.querySelector('svg')
          : type === 'equation'
            ? figure?.querySelector('math')
            : figure?.querySelector('.rich-text-box-content p'),
      );
    },
    selectionOffersEdit() {
      live();
      const button = toolbar.querySelector('button[data-title="editor.richObject.editSelected"]');
      return !!button && !button.disabled;
    },
    rememberSavedBody() {
      live();
      savedBody = snapshot().body;
      return true;
    },
    reloadedBodyMatches() {
      live();
      return savedBody !== null && snapshot().body === savedBody;
    },
    summary() {
      live();
      return {
        available: true,
        popupVisible: visible(panel),
        popupFixedAndClamped: floating(),
        editorFocus: document.activeElement === editor,
        popupFocus: panel.contains(document.activeElement),
        equationCount: nodes('equation').length,
        drawingCount: nodes('drawing').length,
        textBoxCount: nodes('textBox').length,
        paperScrollTop: paper.scrollTop,
        paperViewportHeight: paper.clientHeight,
        viewportWidth: innerWidth,
        viewportHeight: innerHeight,
        savedBodyRemembered: savedBody !== null,
        reloadedBodyMatches: savedBody !== null && snapshot().body === savedBody,
        snapshotSequence: snapshot().value.sequence,
        ...equationDiagnostics(),
      };
    },
    dispose() {
      // Fixture lifecycle only. Product/browser disposal must be tested by the future native host.
      disposed = true;
      baseline = null;
      candidate = null;
      phaseBody = null;
      attemptSnapshot = null;
      attemptFields = null;
      savedBody = null;
      textBoxBody = null;
      lastEquationCheck = null;
      return true;
    },
  });
}
