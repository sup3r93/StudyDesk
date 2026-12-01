import { Node } from '@tiptap/core';
import type { Editor, JSONContent } from '@tiptap/core';
import type { DOMOutputSpec } from '@tiptap/pm/model';
import { registerStudyNodeView, requireExactFields, validatePlainText } from './study-node-views';
import type { StudyTranslate } from './study-node-views';

export const diagramKinds = ['process', 'cycle', 'hierarchy', 'list'] as const;
export type DiagramKind = (typeof diagramKinds)[number];
export const maximumDiagramElements = 12;
export interface DiagramElement {
  id: string;
  label: string;
  parentId: string | null;
}
export interface DiagramData {
  kind: DiagramKind;
  elements: DiagramElement[];
}
export type DiagramAction =
  | { type: 'label'; id: string; label: string }
  | { type: 'add'; parentId: string | null }
  | { type: 'remove'; id: string }
  | { type: 'move'; id: string; direction: -1 | 1 }
  | { type: 'parent'; id: string; parentId: string | null }
  | { type: 'kind'; kind: DiagramKind };

/** Validate a bounded ordered graph, with one root and no cycle or excessive depth in hierarchy mode. */
export function validateDiagram(value: unknown): asserts value is DiagramData {
  requireExactFields(value, ['kind', 'elements']);
  if (
    !diagramKinds.includes(value.kind as DiagramKind) ||
    !Array.isArray(value.elements) ||
    value.elements.length < 1 ||
    value.elements.length > maximumDiagramElements
  )
    throw new Error('Unsupported guided diagram.');
  const ids = new Set<string>();
  for (const element of value.elements) {
    requireExactFields(element, ['id', 'label', 'parentId']);
    if (
      typeof element.id !== 'string' ||
      !/^[a-f0-9]{32}$/.test(element.id) ||
      ids.has(element.id) ||
      (element.parentId !== null &&
        (typeof element.parentId !== 'string' || !/^[a-f0-9]{32}$/.test(element.parentId)))
    )
      throw new Error('Invalid diagram identity.');
    validatePlainText(element.label, 120, false);
    ids.add(element.id);
  }
  const data = value as unknown as DiagramData;
  if (data.kind !== 'hierarchy') {
    if (data.elements.some((element) => element.parentId !== null))
      throw new Error('Only hierarchies can have parents.');
    return;
  }
  if (data.elements.filter((element) => element.parentId === null).length !== 1)
    throw new Error('A hierarchy requires one root.');
  const byId = new Map(data.elements.map((element) => [element.id, element]));
  for (const element of data.elements) {
    const visited = new Set<string>();
    let item: DiagramElement | undefined = element;
    while (item) {
      if (visited.has(item.id) || visited.size >= 6)
        throw new Error('Hierarchy cycle or depth limit.');
      visited.add(item.id);
      if (item.parentId === null) break;
      item = byId.get(item.parentId);
      if (!item) throw new Error('Hierarchy parent is missing.');
    }
  }
}

/** Generate local opaque element identifiers without using any server identity or credential. */
function elementId(): string {
  return crypto.randomUUID().replaceAll('-', '');
}

/** Start with empty user-fillable labels; diagram structure contains no generated study facts. */
export function createDiagram(kind: DiagramKind): DiagramData {
  if (!diagramKinds.includes(kind)) throw new Error('Unsupported diagram kind.');
  const first = elementId();
  const result: DiagramData = {
    kind,
    elements: [
      { id: first, label: '', parentId: null },
      { id: elementId(), label: '', parentId: kind === 'hierarchy' ? first : null },
    ],
  };
  validateDiagram(result);
  return result;
}

/** Produce an immutable proposed edit, rejecting invalid parenting, removal and ordering changes. */
export function changeDiagram(data: DiagramData, action: DiagramAction): DiagramData | null {
  validateDiagram(data);
  const next: DiagramData = {
    kind: data.kind,
    elements: data.elements.map((element) => ({ ...element })),
  };
  const item =
    'id' in action ? next.elements.find((element) => element.id === action.id) : undefined;
  if ('id' in action && !item) return null;
  if (action.type === 'label') item!.label = action.label;
  else if (action.type === 'kind') {
    if (action.kind === data.kind) return null;
    next.kind = action.kind;
    const root = next.elements[0]!.id;
    for (const element of next.elements)
      element.parentId = action.kind === 'hierarchy' && element.id !== root ? root : null;
  } else if (action.type === 'add') {
    if (next.elements.length >= maximumDiagramElements) return null;
    next.elements.push({ id: elementId(), label: '', parentId: action.parentId });
  } else if (action.type === 'remove') {
    if (next.elements.length === 1 || (next.kind === 'hierarchy' && item!.parentId === null))
      return null;
    const removed = new Set([action.id]);
    for (let pass = 0; pass < maximumDiagramElements; pass++)
      for (const element of next.elements)
        if (element.parentId && removed.has(element.parentId)) removed.add(element.id);
    next.elements = next.elements.filter((element) => !removed.has(element.id));
  } else if (action.type === 'parent') item!.parentId = action.parentId;
  else if (action.type === 'move') {
    const siblings = next.elements.filter((element) => element.parentId === item!.parentId);
    const index = siblings.findIndex((element) => element.id === action.id);
    const adjacent = siblings[index + action.direction];
    if (!adjacent) return null;
    const from = next.elements.indexOf(item!);
    const to = next.elements.indexOf(adjacent);
    [next.elements[from], next.elements[to]] = [next.elements[to]!, next.elements[from]!];
  }
  try {
    validateDiagram(next);
  } catch {
    return null;
  }
  return JSON.stringify(next) === JSON.stringify(data) ? null : next;
}

/** Insert a real schema node only in edit mode and acknowledge only an accepted document change. */
export function insertGuidedDiagram(editor: Editor, kind: DiagramKind): boolean {
  if (!editor.extensionManager || !editor.isEditable) return false;
  const before = editor.state.doc;
  const applied = editor.commands.insertContent({
    type: 'guidedDiagram',
    attrs: createDiagram(kind),
  });
  return applied && !editor.state.doc.eq(before);
}

/** Apply every diagram operation through an undoable ProseMirror transaction and the document-size guard. */
export function updateGuidedDiagram(
  editor: Editor,
  position: number,
  action: DiagramAction,
): boolean {
  if (!editor.extensionManager || !editor.isEditable) return false;
  const node = editor.state.doc.nodeAt(position);
  if (node?.type.name !== 'guidedDiagram') return false;
  const current = node.attrs as DiagramData;
  const next = changeDiagram(current, action);
  if (!next) return false;
  const before = editor.state.doc;
  editor.view.dispatch(editor.state.tr.setNodeMarkup(position, undefined, next));
  return !editor.state.doc.eq(before);
}

/** Return a deterministic parent-first sequence, retaining the sibling order stored in the document. */
export function diagramDisplayOrder(
  data: DiagramData,
): { element: DiagramElement; depth: number }[] {
  validateDiagram(data);
  if (data.kind !== 'hierarchy') return data.elements.map((element) => ({ element, depth: 0 }));
  const result: { element: DiagramElement; depth: number }[] = [];
  function append(parentId: string | null, depth: number): void {
    for (const element of data.elements.filter((item) => item.parentId === parentId)) {
      result.push({ element, depth });
      append(element.id, depth + 1);
    }
  }
  append(null, 0);
  return result;
}

/** Build inert HTML output with ordinary text nodes; no label is interpreted as HTML, SVG, a script or a URL. */
export function diagramOutput(data: DiagramData, translate: StudyTranslate): DOMOutputSpec {
  validateDiagram(data);
  return [
    'figure',
    {
      'data-guided-diagram': data.kind,
      'data-elements': JSON.stringify(data.elements),
      class: 'guided-diagram',
    },
    ['figcaption', {}, translate(`editor.diagram.${data.kind}`)],
    [
      'ol',
      { class: 'diagram-items', 'data-kind': data.kind },
      ...diagramDisplayOrder(data).map(({ element, depth }, index): DOMOutputSpec => [
        'li',
        { class: 'diagram-card', 'data-depth': depth },
        element.label || translate('editor.diagram.emptyLabel', index + 1),
      ]),
    ],
    ...(data.kind === 'cycle'
      ? [
          [
            'p',
            { class: 'diagram-cycle-note' },
            translate('editor.diagram.cycleNote'),
          ] as DOMOutputSpec,
        ]
      : []),
  ];
}

/** Bound pasted attribute text before JSON parsing can allocate an oversized structured value. */
export function readDiagramElement(element: Pick<Element, 'getAttribute'>): DiagramData | false {
  const raw = element.getAttribute('data-elements');
  if (raw === null || raw.length > 32768) return false;
  try {
    const data = { kind: element.getAttribute('data-guided-diagram'), elements: JSON.parse(raw) };
    validateDiagram(data);
    return data;
  } catch {
    return false;
  }
}

/** Persist guided diagrams as bounded structured attributes and edit them through ordinary accessible controls. */
export const GuidedDiagram = Node.create<{ translate: StudyTranslate }>({
  name: 'guidedDiagram',
  group: 'block',
  atom: true,
  draggable: false,
  addOptions() {
    return { translate: (key) => key };
  },
  addAttributes() {
    return { kind: { default: 'process' }, elements: { default: [] } };
  },
  parseHTML() {
    return [
      {
        tag: 'figure[data-guided-diagram]',
        getAttrs: (element) => readDiagramElement(element as HTMLElement),
      },
    ];
  },
  renderHTML({ node }) {
    return diagramOutput(node.attrs as DiagramData, this.options.translate);
  },
  addNodeView() {
    return ({ node, editor, getPos }) => {
      const translate = this.options.translate;
      const dom = document.createElement('figure');
      dom.className = 'guided-diagram';
      dom.contentEditable = 'false';
      const caption = document.createElement('figcaption');
      const cards = document.createElement('ol');
      cards.className = 'diagram-items';
      const cycleNote = document.createElement('p');
      cycleNote.className = 'diagram-cycle-note';
      const controls = document.createElement('div');
      controls.className = 'diagram-controls';
      const kindLabel = document.createElement('label');
      const kindCaption = document.createElement('span');
      const kind = document.createElement('select');
      kindLabel.append(kindCaption, kind);
      for (const value of diagramKinds) {
        const option = document.createElement('option');
        option.value = value;
        kind.append(option);
      }
      const label = document.createElement('label');
      const labelCaption = document.createElement('span');
      const input = document.createElement('input');
      input.type = 'text';
      input.maxLength = 240;
      label.append(labelCaption, input);
      const parentLabel = document.createElement('label');
      const parentCaption = document.createElement('span');
      const parent = document.createElement('select');
      parentLabel.append(parentCaption, parent);
      const status = document.createElement('span');
      status.className = 'diagram-status';
      status.setAttribute('role', 'status');
      controls.append(kindLabel, label, parentLabel);
      let selectedId = (node.attrs as DiagramData).elements[0]?.id ?? '';
      const buttons: { element: HTMLButtonElement; key: string; action: () => DiagramAction }[] =
        [];
      const addButton = (key: string, action: () => DiagramAction) => {
        const button = document.createElement('button');
        button.type = 'button';
        button.addEventListener('click', () => apply(action()));
        controls.append(button);
        buttons.push({ element: button, key, action });
      };
      /** Keep a failed bounded edit local and visibly restore the last accepted document values. */
      const apply = (action: DiagramAction) => {
        const position = getPos();
        const previousIds = new Set(
          (node.attrs as DiagramData).elements.map((element) => element.id),
        );
        const applied =
          typeof position === 'number' && updateGuidedDiagram(editor, position, action);
        if (applied && action.type === 'add')
          selectedId = (editor.state.doc.nodeAt(position!)!.attrs as DiagramData).elements.find(
            (element) => !previousIds.has(element.id),
          )!.id;
        refresh();
        status.textContent = applied ? '' : translate('editor.diagram.changeRejected');
      };
      addButton('editor.diagram.add', () => ({
        type: 'add',
        parentId: (node.attrs as DiagramData).kind === 'hierarchy' ? selectedId : null,
      }));
      addButton('editor.diagram.remove', () => ({ type: 'remove', id: selectedId }));
      addButton('editor.diagram.moveUp', () => ({ type: 'move', id: selectedId, direction: -1 }));
      addButton('editor.diagram.moveDown', () => ({ type: 'move', id: selectedId, direction: 1 }));
      controls.append(status);
      dom.append(caption, cards, cycleNote, controls);
      kind.addEventListener('change', () =>
        apply({ type: 'kind', kind: kind.value as DiagramKind }),
      );
      input.addEventListener('input', () =>
        apply({ type: 'label', id: selectedId, label: input.value }),
      );
      parent.addEventListener('change', () =>
        apply({ type: 'parent', id: selectedId, parentId: parent.value || null }),
      );
      /** Refresh only DOM controls; readonly and language changes never dispatch an editor transaction. */
      const refresh = () => {
        const data = node.attrs as DiagramData;
        validateDiagram(data);
        if (!data.elements.some((element) => element.id === selectedId))
          selectedId = data.elements[0]!.id;
        const selected = data.elements.find((element) => element.id === selectedId)!;
        const editable = editor.isEditable;
        caption.textContent = translate(`editor.diagram.${data.kind}`);
        cards.dataset.kind = data.kind;
        cards.replaceChildren(
          ...diagramDisplayOrder(data).map(({ element, depth }, index) => {
            const card = document.createElement('li');
            card.className = 'diagram-card';
            card.dataset.depth = String(depth);
            card.dataset.selected = String(editable && element.id === selectedId);
            card.textContent = element.label || translate('editor.diagram.emptyLabel', index + 1);
            if (editable) {
              card.tabIndex = 0;
              card.setAttribute('role', 'button');
              card.setAttribute(
                'aria-label',
                translate('editor.diagram.selectElement', index + 1) + ': ' + card.textContent,
              );
              const select = () => {
                selectedId = element.id;
                refresh();
                input.focus();
              };
              card.addEventListener('click', select);
              card.addEventListener('keydown', (event) => {
                if (event.key === 'Enter' || event.key === ' ') {
                  event.preventDefault();
                  select();
                }
              });
            }
            return card;
          }),
        );
        cycleNote.hidden = data.kind !== 'cycle';
        cycleNote.textContent = translate('editor.diagram.cycleNote');
        controls.hidden = !editable;
        kindCaption.textContent = translate('editor.diagram.layout');
        labelCaption.textContent = translate('editor.diagram.label');
        parentCaption.textContent = translate('editor.diagram.parent');
        for (const option of kind.options)
          option.textContent = translate(`editor.diagram.${option.value}`);
        kind.value = data.kind;
        if (input.value !== selected.label) input.value = selected.label;
        input.setAttribute('aria-label', translate('editor.diagram.label'));
        input.disabled = !editable;
        kind.disabled = !editable;
        parentLabel.hidden = data.kind !== 'hierarchy' || selected.parentId === null;
        parent.replaceChildren(
          ...data.elements
            .filter((element) => element.id !== selected.id)
            .map((element, index) => {
              const option = document.createElement('option');
              option.value = element.id;
              option.textContent =
                element.label || translate('editor.diagram.emptyLabel', index + 1);
              return option;
            }),
        );
        parent.value = selected.parentId ?? '';
        parent.disabled = !editable;
        for (const button of buttons) {
          button.element.textContent = translate(button.key);
          button.element.disabled = !editable || changeDiagram(data, button.action()) === null;
        }
      };
      const unregister = registerStudyNodeView(editor, refresh);
      refresh();
      return {
        dom,
        update(updated) {
          if (updated.type !== node.type) return false;
          node = updated;
          refresh();
          return true;
        },
        stopEvent: (event) =>
          !!(event.target as Element | null)?.closest('.diagram-controls, [role="button"]'),
        ignoreMutation: () => true,
        destroy: unregister,
      };
    };
  },
});

/** Extract only ordinary saved labels for statistics; no raw attributes are treated as markup. */
export function diagramText(node: JSONContent): string {
  return node.type === 'guidedDiagram'
    ? (node.attrs as DiagramData).elements.map((element) => element.label).join(' ')
    : '';
}
