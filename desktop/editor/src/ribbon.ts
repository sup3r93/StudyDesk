import type { Editor } from '@tiptap/core';
import { createRibbonIcon } from './ribbon-icons';
import { RibbonInsertTools } from './ribbon-insert-tools';
import { PageLayoutTools } from './ribbon-page-layout';
import { RibbonTextTools } from './ribbon-text-panel';
import { RibbonPopover } from './ribbon-popover';
import { scrollFindSelection } from './ribbon-search-scroll';
import { RichObjectTools } from './ribbon-rich-objects';
import type { RichObjectTool } from './ribbon-rich-objects';
import {
  insertRichEquation,
  insertRichDrawing,
  insertRichTextBox,
  selectedRichObject,
} from './rich-object-commands';
import { applyPageLayout, getDocumentPageLayout, pageLayoutPresets } from './document-page-layout';
import type { DocumentPageLayout } from './document-page-layout';
import { resizeRibbonFont } from './ribbon-command-tools';
import { ribbonListAvailability, ribbonTabFocusIndex } from './editor-presentation';
import { createFindNavigationTransaction, createFindReplacementTransaction } from './ribbon-search';
import { applyRibbonLink, removeRibbonLink } from './ribbon-link';
import { diagramKinds, insertGuidedDiagram } from './guided-diagrams';
import {
  alignments,
  findTextMatches,
  fontFamilies,
  fontSizes,
  isSafeLink,
  lineHeights,
} from './document-model';
import { buildStudyTemplate, templateNames } from './study-templates';
import type { Translate } from './study-templates';

interface OutlineControls {
  toggle(): void;
  isOpen(): boolean;
  available(): boolean;
}

interface ButtonState {
  element: HTMLButtonElement;
  active?: () => boolean;
  available?: () => boolean;
}

/** Present existing commands in named, spaced groups with a contextual table panel. */
export class EditorRibbon {
  private readonly buttons: ButtonState[] = [];
  private readonly root: HTMLElement;
  private readonly outlineToggle: HTMLButtonElement;
  private readonly heading: HTMLSelectElement;
  private readonly family: HTMLSelectElement;
  private readonly size: HTMLSelectElement;
  private readonly spacing: HTMLSelectElement;
  private readonly color: HTMLInputElement;
  private readonly highlight: HTMLInputElement;
  private readonly format: HTMLSelectElement;
  private readonly orientation: HTMLSelectElement;
  private readonly margins: HTMLSelectElement;
  private readonly findPanel: HTMLElement;
  private readonly findButton: HTMLButtonElement;
  private readonly findPopover: RibbonPopover;
  private pendingFindFrame: number | null = null;
  private readonly cancelFindPointer = (): void => this.cancelPendingFind();
  private readonly query: HTMLInputElement;
  private readonly replacement: HTMLInputElement;
  private readonly caseSensitive: HTMLInputElement;
  private readonly matchStatus: HTMLElement;
  private readonly linkPanel: HTMLElement;
  private readonly linkButton: HTMLButtonElement;
  private readonly linkPopover: RibbonPopover;
  private readonly link: HTMLInputElement;
  private readonly linkStatus: HTMLElement;
  private readonly tabs: HTMLButtonElement[] = [];
  private readonly panels: HTMLElement[] = [];
  private selectedTab = 0;
  private readonly insertTools: RibbonInsertTools;
  private readonly pageLayoutTools: PageLayoutTools;
  private readonly pageLayoutButton: HTMLButtonElement;
  private readonly richTools: RichObjectTools;
  private readonly textTools: RibbonTextTools;
  private readonly textToolsButton: HTMLButtonElement;

  /** Construct the ribbon without adding native privileges or introducing any network-capable feature. */
  constructor(
    private readonly editor: Editor,
    private readonly translate: Translate,
    setZoom: (value: string) => void,
    requestImage: () => void,
    private readonly outlineControls: OutlineControls,
  ) {
    const root = document.getElementById('toolbar');
    if (!root) throw new Error('The packaged editor toolbar is missing.');
    this.root = root;
    root.setAttribute('role', 'region');
    const tabBar = document.createElement('div');
    tabBar.className = 'ribbon-tabbar';
    const tabs = document.createElement('div');
    tabs.className = 'ribbon-tabs';
    tabs.setAttribute('role', 'tablist');
    tabBar.append(tabs);
    root.append(tabBar);
    for (const [index, key] of ['text', 'insert', 'study', 'layout', 'table'].entries()) {
      const tab = document.createElement('button');
      tab.type = 'button';
      tab.id = `ribbon-tab-${key}`;
      tab.setAttribute('role', 'tab');
      tab.dataset.title = `editor.tab.${key}`;
      tab.append(createRibbonIcon(`editor.tab.${key}`));
      const tabLabel = document.createElement('span');
      tabLabel.dataset.label = `editor.tab.${key}`;
      tab.append(tabLabel);
      tab.hidden = key === 'table';
      const panel = document.createElement('div');
      panel.id = `ribbon-panel-${key}`;
      panel.className = 'ribbon-panel';
      panel.setAttribute('role', 'tabpanel');
      panel.setAttribute('aria-labelledby', tab.id);
      tab.setAttribute('aria-controls', panel.id);
      tab.addEventListener('click', () => this.selectTab(index));
      tab.addEventListener('keydown', (event) => {
        if (event.defaultPrevented || event.isComposing) return;
        const visible = this.tabs
          .map((item, position) => ({ item, position }))
          .filter(({ item }) => !item.hidden);
        const next = ribbonTabFocusIndex(
          event.key,
          visible.findIndex(({ position }) => position === index),
          visible.length,
          event.altKey || event.ctrlKey || event.metaKey || event.shiftKey,
        );
        if (next !== null) {
          event.preventDefault();
          const position = visible[next]?.position;
          if (position !== undefined) {
            this.selectTab(position);
            this.tabs[position]?.focus();
          }
        }
      });
      tabs.append(tab);
      root.append(panel);
      this.tabs.push(tab);
      this.panels.push(panel);
    }
    const [text, insert, study, layout, tablePanel] = this.panels as [
      HTMLElement,
      HTMLElement,
      HTMLElement,
      HTMLElement,
      HTMLElement,
    ];
    const history = document.createElement('div');
    history.className = 'ribbon-quick-actions';
    history.setAttribute('role', 'toolbar');
    history.dataset.ariaLabel = 'editor.group.history';
    tabBar.append(history);
    this.button(
      history,
      'editor.undo',
      '↶',
      () => editor.chain().focus().undo().run(),
      undefined,
      () => editor.can().undo(),
    );
    this.button(
      history,
      'editor.redo',
      '↷',
      () => editor.chain().focus().redo().run(),
      undefined,
      () => editor.can().redo(),
    );
    const formatPainter = this.group(text, 'editor.group.format', 'format');
    this.button(formatPainter, 'editor.formatPainter.copy', 'copy', () =>
      this.textTools.captureFormat(),
    );
    this.button(
      formatPainter,
      'editor.formatPainter.apply',
      'apply',
      () => this.textTools.applyFormat(),
      undefined,
      () => this.textTools.hasFormat,
    );
    const font = this.group(text, 'editor.group.font', 'font');
    this.heading = this.select(
      font,
      'editor.style',
      [
        ['paragraph', 'editor.paragraph'],
        ['1', 'editor.heading1'],
        ['2', 'editor.heading2'],
        ['3', 'editor.heading3'],
      ],
      (value) => {
        if (value === 'paragraph') editor.chain().focus().setParagraph().run();
        else
          editor
            .chain()
            .focus()
            .setHeading({ level: Number(value) as 1 | 2 | 3 })
            .run();
      },
    );
    this.family = this.select(
      font,
      'editor.font',
      fontFamilies.map((value) => [value, value]),
      (value) => editor.chain().focus().setMark('textStyle', { fontFamily: value }).run(),
      true,
    );
    this.size = this.select(
      font,
      'editor.fontSize',
      fontSizes.map((value) => [String(value), String(value)]),
      (value) =>
        editor
          .chain()
          .focus()
          .setMark('textStyle', { fontSize: Number(value) })
          .run(),
      true,
    );
    this.button(font, 'editor.fontGrow', 'A+', () => this.resizeFont(1));
    this.button(font, 'editor.fontShrink', 'A-', () => this.resizeFont(-1));
    const marks = font;
    for (const [mark, key, glyph] of [
      ['bold', 'bold', 'B'],
      ['italic', 'italic', 'I'],
      ['underline', 'underline', 'U'],
      ['strike', 'strike', 'S'],
      ['subscript', 'subscript', 'x₂'],
      ['superscript', 'superscript', 'x²'],
    ]) {
      this.button(
        marks,
        `editor.${key}`,
        glyph!,
        () => editor.chain().focus().toggleMark(mark!).run(),
        () => editor.isActive(mark!),
      );
    }
    this.color = this.colorControl(marks, 'editor.color', '#223340', (value) =>
      editor.chain().focus().setMark('textStyle', { color: value }).run(),
    );
    this.highlight = this.colorControl(marks, 'editor.highlight', '#fff1a8', (value) =>
      editor.chain().focus().setMark('textStyle', { backgroundColor: value }).run(),
    );
    this.button(marks, 'editor.clearHighlight', '◩', () =>
      editor.chain().focus().setMark('textStyle', { backgroundColor: null }).run(),
    );
    this.button(marks, 'editor.clearFormatting', 'T×', () =>
      editor.chain().focus().unsetAllMarks().clearNodes().run(),
    );
    this.textToolsButton = this.button(font, 'editor.textTools', 'Aa', () => this.openTextTools());
    this.textToolsButton.setAttribute('aria-expanded', 'false');
    this.textToolsButton.setAttribute('aria-controls', 'ribbon-text-tools');
    this.textToolsButton.setAttribute('aria-haspopup', 'menu');
    this.textToolsButton.classList.add('ribbon-command--menu');
    this.textToolsButton.addEventListener('keydown', (event) => {
      if (event.isComposing || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey)
        return;
      if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
        event.preventDefault();
        if (!this.textTools.isOpen) this.openTextTools(event.key === 'ArrowUp');
      }
    });
    this.arrangeFont(font);
    const paragraph = this.group(text, 'editor.group.paragraph', 'paragraph');
    for (const [index, alignment] of alignments.entries())
      this.button(
        paragraph,
        `editor.align.${alignment}`,
        ['≡←', '≡', '→≡', '☰'][index]!,
        () => this.setParagraph({ textAlign: alignment }),
        () => editor.isActive({ textAlign: alignment }),
      );
    this.spacing = this.select(
      paragraph,
      'editor.lineHeight',
      lineHeights.map((value) => [String(value), String(value)]),
      (value) => this.setParagraph({ lineHeight: Number(value) }),
      true,
    );
    this.button(
      paragraph,
      'editor.bullets',
      '• ≡',
      () => editor.chain().focus().toggleBulletList().run(),
      () => editor.isActive('bulletList'),
    );
    this.button(
      paragraph,
      'editor.numbering',
      '1. ≡',
      () => editor.chain().focus().toggleOrderedList().run(),
      () => editor.isActive('orderedList'),
    );
    this.button(
      paragraph,
      'editor.checklist',
      '☑',
      () => editor.chain().focus().toggleList('taskList', 'taskItem').run(),
      () => editor.isActive('taskList'),
    );
    this.button(
      paragraph,
      'editor.outdent',
      '⇤',
      () =>
        editor
          .chain()
          .focus()
          .liftListItem(editor.isActive('taskList') ? 'taskItem' : 'listItem')
          .run(),
      undefined,
      () => ribbonListAvailability(editor).outdent,
    );
    this.button(
      paragraph,
      'editor.indent',
      '⇥',
      () =>
        editor
          .chain()
          .focus()
          .sinkListItem(editor.isActive('taskList') ? 'taskItem' : 'listItem')
          .run(),
      undefined,
      () => ribbonListAvailability(editor).indent,
    );
    this.arrangeParagraph(paragraph);
    const styles = this.group(text, 'editor.group.styles', 'styles');
    for (const level of [0, 1, 2, 3] as const) {
      const key = level === 0 ? 'editor.paragraph' : `editor.heading${level}`;
      this.button(
        styles,
        key,
        undefined,
        () =>
          level === 0
            ? editor.chain().focus().setParagraph().run()
            : editor.chain().focus().setHeading({ level }).run(),
        () => (level === 0 ? !editor.isActive('heading') : editor.isActive('heading', { level })),
      );
    }
    const search = this.group(text, 'editor.group.editing', 'editing');
    this.findButton = this.button(search, 'editor.findReplace', undefined, () => this.openFind());
    this.findButton.setAttribute('aria-controls', 'ribbon-find');
    this.findButton.setAttribute('aria-haspopup', 'dialog');
    this.findButton.setAttribute('aria-expanded', 'false');
    this.button(search, 'editor.selectAll', undefined, () =>
      editor.chain().focus().selectAll().run(),
    );

    const pages = this.group(insert, 'editor.group.pages', 'pages large');
    const tables = this.group(insert, 'editor.group.tables', 'tables large');
    const media = this.group(insert, 'editor.group.media', 'media large');
    const links = this.group(insert, 'editor.group.links', 'links large');
    const blocks = this.group(insert, 'editor.group.text', 'blocks');
    this.button(media, 'editor.image', undefined, requestImage);
    const coverButton = this.button(pages, 'editor.cover', undefined, () =>
      this.openInsertTool('cover', coverButton),
    );
    coverButton.setAttribute('aria-expanded', 'false');
    coverButton.setAttribute('aria-controls', 'ribbon-insert-cover');
    const tableButton = this.button(tables, 'editor.table', undefined, () =>
      this.openInsertTool('table', tableButton),
    );
    tableButton.setAttribute('aria-expanded', 'false');
    tableButton.setAttribute('aria-controls', 'ribbon-insert-table');
    this.linkButton = this.button(links, 'editor.link', undefined, () => this.openLink());
    this.linkButton.setAttribute('aria-controls', 'ribbon-link');
    this.linkButton.setAttribute('aria-haspopup', 'dialog');
    this.linkButton.setAttribute('aria-expanded', 'false');
    this.button(
      blocks,
      'editor.quote',
      undefined,
      () => editor.chain().focus().toggleBlockquote().run(),
      () => editor.isActive('blockquote'),
    );
    this.button(blocks, 'editor.horizontalRule', undefined, () =>
      editor.chain().focus().setHorizontalRule().run(),
    );
    this.button(
      blocks,
      'editor.codeBlock',
      undefined,
      () => editor.chain().focus().toggleCodeBlock().run(),
      () => editor.isActive('codeBlock'),
    );
    this.button(pages, 'editor.pageBreak', undefined, () =>
      editor.chain().focus().insertContent({ type: 'pageBreak' }).run(),
    );
    const symbols = this.group(insert, 'editor.group.symbols', 'symbols large');
    const symbolButton = this.button(symbols, 'editor.symbols', undefined, () =>
      this.openInsertTool('symbols', symbolButton),
    );
    symbolButton.setAttribute('aria-expanded', 'false');
    symbolButton.setAttribute('aria-controls', 'ribbon-insert-symbols');
    const dateButton = this.button(blocks, 'editor.dateTime', undefined, () =>
      this.openInsertTool('date', dateButton),
    );
    dateButton.setAttribute('aria-expanded', 'false');
    dateButton.setAttribute('aria-controls', 'ribbon-insert-date');
    const equationButton = this.button(symbols, 'editor.equation.label', undefined, () =>
      this.openRichTool('equation', equationButton),
    );
    const drawingButton = this.button(media, 'editor.richObject.drawing', undefined, () =>
      this.openRichTool('drawing', drawingButton),
    );
    const textBoxButton = this.button(blocks, 'editor.textBox.label', undefined, () =>
      this.openRichTool('textBox', textBoxButton),
    );
    const editObjectButton = this.button(
      blocks,
      'editor.richObject.editSelected',
      undefined,
      () => {
        const selected = selectedRichObject(editor);
        if (selected) this.openRichTool(selected.type, editObjectButton, selected.payload);
      },
      undefined,
      () => selectedRichObject(editor) !== null,
    );
    for (const button of [equationButton, drawingButton, textBoxButton, editObjectButton]) {
      button.setAttribute('aria-expanded', 'false');
      button.setAttribute('aria-controls', 'ribbon-rich-objects');
      button.setAttribute('aria-haspopup', 'dialog');
    }
    const tableRows = this.group(tablePanel, 'editor.group.tableRows', 'table-rows');
    const tableColumns = this.group(tablePanel, 'editor.group.tableColumns', 'table-columns');
    const tableStructure = this.group(tablePanel, 'editor.group.tableStructure', 'table-structure');
    const tableRemove = this.group(tablePanel, 'editor.group.tableRemove', 'table-remove');
    for (const [key, command] of [
      ['rowBefore', 'addRowBefore'],
      ['rowAfter', 'addRowAfter'],
      ['deleteRow', 'deleteRow'],
      ['columnBefore', 'addColumnBefore'],
      ['columnAfter', 'addColumnAfter'],
      ['deleteColumn', 'deleteColumn'],
      ['headerRow', 'toggleHeaderRow'],
      ['headerColumn', 'toggleHeaderColumn'],
      ['mergeCells', 'mergeCells'],
      ['splitCell', 'splitCell'],
      ['deleteTable', 'deleteTable'],
    ] as const)
      this.button(
        key.startsWith('delete')
          ? tableRemove
          : key.startsWith('row')
            ? tableRows
            : key.startsWith('column')
              ? tableColumns
              : tableStructure,
        `editor.table.${key}`,
        undefined,
        () => editor.chain().focus()[command]().run(),
        undefined,
        () => editor.can()[command](),
      );

    const diagrams = this.group(insert, 'editor.group.diagrams', 'diagrams');
    for (const kind of diagramKinds)
      this.button(diagrams, `editor.diagram.${kind}`, undefined, () =>
        insertGuidedDiagram(editor, kind),
      );

    const revision = this.group(study, 'editor.group.revision', 'revision');
    const clinical = this.group(study, 'editor.group.clinical', 'clinical large');
    for (const name of templateNames)
      this.button(
        ['question', 'definition', 'example', 'warning'].includes(name) ? revision : clinical,
        `editor.template.${name}`,
        undefined,
        () => editor.chain().focus().insertContent(buildStudyTemplate(name, translate)).run(),
      );
    const disclaimer = document.createElement('p');
    disclaimer.className = 'ribbon-hint';
    disclaimer.dataset.label = 'editor.templatesHint';
    study.append(disclaimer);
    const paper = this.group(layout, 'editor.group.paper', 'paper');
    const view = this.group(layout, 'editor.group.view', 'view');
    this.format = this.select(
      paper,
      'editor.paperSize',
      [
        ['a4', 'editor.a4'],
        ['letter', 'editor.letter'],
        ['custom', 'editor.pageLayout.custom'],
      ],
      (value) =>
        value === 'custom' ? this.openPageLayout() : this.setDocument('pageFormat', value),
    );
    this.orientation = this.select(
      paper,
      'editor.orientation',
      [
        ['portrait', 'editor.portrait'],
        ['landscape', 'editor.landscape'],
      ],
      (value) => this.setDocument('pageOrientation', value),
    );
    this.margins = this.select(
      paper,
      'editor.margins',
      [
        ['15', 'editor.margin15'],
        ['20', 'editor.margin20'],
        ['25', 'editor.margin25'],
        ['custom', 'editor.pageLayout.custom'],
      ],
      (value) =>
        value === 'custom'
          ? this.openPageLayout()
          : this.setDocument('pageMarginMm', Number(value)),
    );
    this.pageLayoutButton = this.button(paper, 'editor.pageLayout.title', undefined, () =>
      this.openPageLayout(),
    );
    this.pageLayoutButton.setAttribute('aria-expanded', 'false');
    this.pageLayoutButton.setAttribute('aria-controls', 'ribbon-page-layout');
    this.select(
      view,
      'editor.viewZoom',
      [
        ['fit', 'editor.fitWidth'],
        ...['50', '75', '100', '125', '150', '200'].map((value) => [value, value + '%'] as const),
      ],
      setZoom,
    );
    this.button(paper, 'editor.pageBreak', undefined, () =>
      editor.chain().focus().insertContent({ type: 'pageBreak' }).run(),
    );
    const printHint = document.createElement('p');
    printHint.className = 'ribbon-hint';
    printHint.dataset.label = 'editor.printHint';
    layout.append(printHint);

    // Presentation actions bypass document-command wrappers and remain available through the read-view footer.
    const navigation = view;
    this.outlineToggle = document.createElement('button');
    this.outlineToggle.type = 'button';
    this.outlineToggle.className = 'outline-toggle ribbon-command';
    this.outlineToggle.append(createRibbonIcon('editor.outline.toggle'));
    const outlineLabel = document.createElement('span');
    outlineLabel.className = 'ribbon-label';
    outlineLabel.dataset.label = 'editor.outline.toggle';
    this.outlineToggle.append(outlineLabel);
    this.outlineToggle.dataset.title = 'editor.outline.toggle';
    this.outlineToggle.setAttribute('aria-controls', 'document-outline');
    this.outlineToggle.addEventListener('click', () => this.outlineControls.toggle());
    navigation.append(this.outlineToggle);
    this.findPanel = document.createElement('div');
    this.findPanel.id = 'ribbon-find';
    this.findPanel.className = 'utility-panel ribbon-utility-popover';
    this.findPanel.hidden = true;
    const findHeading = document.createElement('h2');
    findHeading.dataset.label = 'editor.findReplace';
    this.findPanel.append(findHeading);
    this.query = this.input(this.findPanel, 'editor.find', 256);
    this.replacement = this.input(this.findPanel, 'editor.replaceWith', 4096);
    const caseLabel = document.createElement('label');
    caseLabel.className = 'check-label';
    this.caseSensitive = document.createElement('input');
    this.caseSensitive.type = 'checkbox';
    const caseText = document.createElement('span');
    caseText.dataset.label = 'editor.matchCase';
    caseLabel.append(this.caseSensitive, caseText);
    this.findPanel.append(caseLabel);
    const findActions = document.createElement('div');
    findActions.className = 'ribbon-utility-actions';
    this.findPanel.append(findActions);
    this.button(findActions, 'editor.findPrevious', undefined, () => this.findNext(-1));
    this.button(findActions, 'editor.findNext', undefined, () => this.findNext(1));
    this.button(findActions, 'editor.replace', undefined, () => this.replace(false));
    this.button(findActions, 'editor.replaceAll', undefined, () => this.replace(true));
    const findFooter = document.createElement('div');
    findFooter.className = 'ribbon-tool-footer';
    this.button(findFooter, 'editor.close', undefined, () => this.findPopover.close(true));
    this.matchStatus = document.createElement('span');
    this.matchStatus.className = 'utility-status';
    this.matchStatus.setAttribute('role', 'status');
    this.findPanel.append(this.matchStatus);
    this.findPanel.append(findFooter);
    this.findPopover = new RibbonPopover(this.findPanel, {
      width: 430,
      label: () => translate('editor.findReplace'),
      scrollRegion: document.getElementById('paper-scroll') ?? undefined,
      isAvailable: () => editor.isEditable,
    });
    this.query.addEventListener('input', () => this.updateMatches());
    this.caseSensitive.addEventListener('change', () => this.updateMatches());
    this.query.addEventListener('keydown', (event) => {
      if (
        event.key === 'Enter' &&
        !event.isComposing &&
        !event.altKey &&
        !event.ctrlKey &&
        !event.metaKey
      ) {
        event.preventDefault();
        this.findNext(event.shiftKey ? -1 : 1);
      }
    });

    this.linkPanel = document.createElement('div');
    this.linkPanel.id = 'ribbon-link';
    this.linkPanel.className = 'utility-panel ribbon-utility-popover';
    this.linkPanel.hidden = true;
    const linkHeading = document.createElement('h2');
    linkHeading.dataset.label = 'editor.link';
    this.linkPanel.append(linkHeading);
    this.link = this.input(this.linkPanel, 'editor.linkUrl', 2048);
    const linkActions = document.createElement('div');
    linkActions.className = 'ribbon-utility-actions';
    this.linkPanel.append(linkActions);
    this.button(linkActions, 'editor.applyLink', undefined, () => {
      const value = this.link.value.trim();
      if (!isSafeLink(value)) {
        this.linkStatus.textContent = translate('editor.invalidLink');
        return;
      }
      if (!applyRibbonLink(editor, value)) {
        this.linkStatus.textContent = translate('editor.linkUnavailable');
        return;
      }
      this.linkStatus.textContent = '';
      this.linkPopover.close(false);
      editor.commands.focus();
    });
    this.button(linkActions, 'editor.removeLink', undefined, () => {
      if (!removeRibbonLink(editor)) {
        this.linkStatus.textContent = translate('editor.linkUnavailable');
        return;
      }
      this.linkStatus.textContent = '';
      this.linkPopover.close(false);
      editor.commands.focus();
    });
    const linkFooter = document.createElement('div');
    linkFooter.className = 'ribbon-tool-footer';
    this.button(linkFooter, 'editor.close', undefined, () => this.linkPopover.close(true));
    this.linkStatus = document.createElement('span');
    this.linkStatus.setAttribute('role', 'status');
    this.linkPanel.append(this.linkStatus);
    this.linkPanel.append(linkFooter);
    this.linkPopover = new RibbonPopover(this.linkPanel, {
      width: 430,
      label: () => translate('editor.link'),
      isAvailable: () => editor.isEditable,
    });
    this.insertTools = new RibbonInsertTools(root, editor, translate);
    this.pageLayoutTools = new PageLayoutTools(root, editor, translate);
    this.textTools = new RibbonTextTools(root, editor, translate);
    this.richTools = new RichObjectTools(root, editor, translate, {
      equation: (payload, replaceSelected) => insertRichEquation(editor, payload, replaceSelected),
      drawing: (payload, replaceSelected) => insertRichDrawing(editor, payload, replaceSelected),
      textBox: (payload, replaceSelected) => insertRichTextBox(editor, payload, replaceSelected),
    });
    root.addEventListener('keydown', (event) => {
      if (event.key === 'Escape' && !event.isComposing) {
        if (this.richTools.isOpen) {
          this.richTools.close(true);
          event.preventDefault();
          return;
        }
        if (this.textTools.isOpen) {
          this.textTools.close(true);
          event.preventDefault();
          return;
        }
        if (this.pageLayoutTools.isOpen) {
          this.pageLayoutTools.close(true);
          event.preventDefault();
          return;
        }
        if (this.insertTools.isOpen) {
          this.insertTools.close(true);
          event.preventDefault();
          return;
        }
        if (this.findPopover.isOpen || this.linkPopover.isOpen) {
          this.findPopover.close(true);
          this.linkPopover.close(true);
          event.preventDefault();
        }
      }
    });
    document.addEventListener('keydown', (event) => {
      if (event.key === 'Escape' && !event.isComposing && this.pendingFindFrame !== null) {
        this.cancelPendingFind();
        event.preventDefault();
        return;
      }
      if (
        !event.defaultPrevented &&
        !event.isComposing &&
        !event.altKey &&
        editor.isEditable &&
        (event.ctrlKey || event.metaKey) &&
        (event.key.toLowerCase() === 'f' || event.key.toLowerCase() === 'h')
      ) {
        event.preventDefault();
        this.openFind(event.key.toLowerCase() === 'h');
      }
    });
    this.selectTab(0);
    this.refreshLanguage();
  }

  /** Clear utility inputs only when native code selects/clears a document, never on a same-note transaction. */
  resetContext(): void {
    this.cancelPendingFind();
    this.pageLayoutTools.close(false);
    this.richTools.close(false);
    this.textTools.close(false);
    this.insertTools.close(false);
    this.findPopover.close(false);
    this.linkPopover.close(false);
    this.query.value = '';
    this.replacement.value = '';
    this.link.value = '';
    this.caseSensitive.checked = false;
    this.matchStatus.textContent = '';
    this.linkStatus.textContent = '';
  }

  /** Keep toolbar fields synchronized with selection while native saving can temporarily make the editor read-only. */
  refresh(): void {
    this.root.hidden = !this.editor.isEditable;
    if (!this.editor.isEditable) {
      this.cancelPendingFind();
      this.richTools.close(false);
      this.textTools.close(false);
      this.insertTools.close(false);
      this.pageLayoutTools.close(false);
      this.findPopover.close(false);
      this.linkPopover.close(false);
    }
    const tableVisible = this.editor.isActive('table');
    this.tabs[4]!.hidden = !tableVisible;
    if (!tableVisible && this.selectedTab === 4) {
      const focused = document.activeElement;
      const restoreTabFocus =
        focused === this.tabs[4] || (focused instanceof Node && this.panels[4]!.contains(focused));
      this.selectTab(1);
      if (restoreTabFocus && this.editor.isEditable) this.tabs[1]!.focus();
    }
    this.color
      .closest('label')
      ?.style.setProperty(
        '--swatch-color',
        String(this.editor.getAttributes('textStyle').color ?? '#223340'),
      );
    this.highlight
      .closest('label')
      ?.style.setProperty(
        '--swatch-color',
        String(this.editor.getAttributes('textStyle').backgroundColor ?? '#fff1a8'),
      );
    this.outlineToggle.disabled = !this.outlineControls.available();
    this.outlineToggle.setAttribute('aria-expanded', String(this.outlineControls.isOpen()));
    this.outlineToggle.setAttribute('aria-pressed', String(this.outlineControls.isOpen()));
    for (const { element, active, available } of this.buttons) {
      element.disabled = !this.editor.isEditable || (available ? !available() : false);
      if (active) element.setAttribute('aria-pressed', String(active()));
    }
    const text = this.editor.getAttributes('textStyle');
    this.family.value = String(text.fontFamily ?? 'Segoe UI');
    this.size.value = String(text.fontSize ?? 12);
    this.color.value = String(text.color ?? '#223340');
    this.highlight.value = String(text.backgroundColor ?? '#fff1a8');
    this.heading.value = this.editor.isActive('heading')
      ? String(this.editor.getAttributes('heading').level)
      : 'paragraph';
    this.spacing.value = String(
      this.editor.getAttributes(this.editor.isActive('heading') ? 'heading' : 'paragraph')
        .lineHeight ?? 1.5,
    );
    const page = getDocumentPageLayout(this.editor.state.doc.attrs);
    const preset = pageLayoutPresets.find(
      (paper) =>
        (paper.widthUm === page.widthUm && paper.heightUm === page.heightUm) ||
        (paper.heightUm === page.widthUm && paper.widthUm === page.heightUm),
    );
    this.format.value = preset && ['a4', 'letter'].includes(preset.key) ? preset.key : 'custom';
    this.orientation.value = page.widthUm > page.heightUm ? 'landscape' : 'portrait';
    const margins = [page.marginTopUm, page.marginRightUm, page.marginBottomUm, page.marginLeftUm];
    this.margins.value =
      margins.every((value) => value === margins[0]) && [15000, 20000, 25000].includes(margins[0]!)
        ? String(margins[0]! / 1000)
        : 'custom';
    if (this.findPopover.isOpen) this.updateMatches();
    this.findPopover.refresh();
    this.linkPopover.refresh();
    this.richTools.refresh();
  }

  /** Translate control labels without resetting typed searches, selections or document content. */
  refreshLanguage(): void {
    for (const surface of [this.root, this.findPanel, this.linkPanel]) {
      for (const element of surface.querySelectorAll<HTMLElement>('[data-label]'))
        element.textContent = this.translate(element.dataset.label!);
      for (const element of surface.querySelectorAll<HTMLElement>('[data-title]')) {
        const label = this.translate(element.dataset.title!);
        element.title = label;
        element.setAttribute('aria-label', label);
      }
      for (const element of surface.querySelectorAll<HTMLElement>('[data-aria-label]'))
        element.setAttribute('aria-label', this.translate(element.dataset.ariaLabel!));
    }
    this.root.setAttribute('aria-label', this.translate('editor.toolbarLabel'));
    this.linkStatus.textContent = '';
    this.insertTools.refreshLanguage();
    this.pageLayoutTools.refreshLanguage();
    this.textTools.refreshLanguage();
    this.richTools.refreshLanguage();
    this.refresh();
  }

  /** Switch panels without changing a document selection or command history. */
  private selectTab(index: number): void {
    if (!this.tabs[index] || this.tabs[index]!.hidden) index = 0;
    if (index !== this.selectedTab) {
      this.cancelPendingFind();
      this.richTools.close(false);
      this.textTools.close(false);
      this.insertTools.close(false);
      this.pageLayoutTools.close(false);
      this.findPopover.close(false);
      this.linkPopover.close(false);
    }
    this.selectedTab = index;
    this.tabs.forEach((tab, current) => {
      tab.setAttribute('aria-selected', String(current === index));
      tab.tabIndex = current === index ? 0 : -1;
      this.panels[current]!.hidden = current !== index;
    });
  }

  /** Keep each command family in a named container with its own spacing and visible caption. */
  private group(parent: HTMLElement, key: string, variants = ''): HTMLElement {
    let groups = parent.querySelector<HTMLElement>(':scope > .ribbon-groups');
    if (!groups) {
      groups = document.createElement('div');
      groups.className = 'ribbon-groups';
      parent.append(groups);
    }
    const group = document.createElement('section');
    group.className = 'ribbon-group';
    for (const variant of variants.split(' ').filter(Boolean))
      group.classList.add(`ribbon-group--${variant}`);
    group.setAttribute('role', 'group');
    const body = document.createElement('div');
    body.className = 'ribbon-group-body';
    const caption = document.createElement('div');
    caption.className = 'ribbon-group-caption';
    caption.id = key.replaceAll('.', '-');
    caption.dataset.label = key;
    group.setAttribute('aria-labelledby', caption.id);
    group.append(body, caption);
    groups.append(group);
    return body;
  }

  /** Use two intentional rows rather than a stream of unrelated character controls. */
  private arrangeFont(parent: HTMLElement): void {
    this.heading.closest('label')!.hidden = true;
    const first = document.createElement('div');
    const second = document.createElement('div');
    first.className = second.className = 'ribbon-control-row';
    first.append(this.family.closest('label')!, this.size.closest('label')!);
    for (const key of ['fontGrow', 'fontShrink', 'clearFormatting', 'clearHighlight'])
      first.append(parent.querySelector(`[data-title="editor.${key}"]`)!);
    for (const key of ['bold', 'italic', 'underline', 'strike', 'subscript', 'superscript'])
      second.append(parent.querySelector(`[data-title="editor.${key}"]`)!);
    second.append(
      this.color.closest('label')!,
      this.highlight.closest('label')!,
      this.textToolsButton,
    );
    parent.append(first, second);
  }

  /** Separate alignment/spacing from lists/indentation while retaining every real command. */
  private arrangeParagraph(parent: HTMLElement): void {
    const first = document.createElement('div');
    const second = document.createElement('div');
    first.className = second.className = 'ribbon-control-row';
    for (const value of alignments)
      first.append(parent.querySelector(`[data-title="editor.align.${value}"]`)!);
    const spacing = this.spacing.closest('label')!;
    spacing.classList.add('ribbon-spacing-control');
    spacing.prepend(createRibbonIcon('editor.lineHeight'));
    first.append(spacing);
    for (const key of ['bullets', 'numbering', 'checklist', 'outdent', 'indent'])
      second.append(parent.querySelector(`[data-title="editor.${key}"]`)!);
    parent.append(first, second);
  }

  /** Give every icon a translated accessible name and every action a real implementation. */
  private button(
    parent: HTMLElement,
    key: string,
    glyph: string | undefined,
    action: () => unknown,
    active?: () => boolean,
    available?: () => boolean,
  ): HTMLButtonElement {
    const button = document.createElement('button');
    button.type = 'button';
    button.dataset.title = key;
    button.className = glyph ? 'ribbon-command ribbon-command--icon' : 'ribbon-command';
    if (parent.closest('.ribbon-group--large')) button.classList.add('ribbon-command--large');
    if (parent.closest('.ribbon-group--styles')) button.classList.add('ribbon-command--style');
    button.append(createRibbonIcon(key === 'editor.paragraph' ? 'editor.tab.text' : key));
    const label = document.createElement('span');
    label.className = 'ribbon-label';
    const shortLabels: Record<string, string> = {
      'editor.paragraph': 'editor.command.paragraph',
      'editor.image': 'editor.command.image',
      'editor.table': 'editor.command.table',
      'editor.diagram.process': 'editor.command.process',
      'editor.diagram.cycle': 'editor.command.cycle',
      'editor.diagram.hierarchy': 'editor.command.hierarchy',
      'editor.diagram.list': 'editor.command.list',
      'editor.template.carePlan': 'editor.command.carePlan',
      'editor.template.medicine': 'editor.command.medicine',
      'editor.template.laboratory': 'editor.command.laboratory',
      'editor.template.procedure': 'editor.command.procedure',
      'editor.template.case': 'editor.command.case',
    };
    label.dataset.label = shortLabels[key] ?? key;
    button.append(label);
    button.addEventListener('mousedown', (event) => event.preventDefault());
    button.addEventListener('click', () => {
      if (this.editor.isEditable) {
        action();
        this.refresh();
      }
    });
    parent.append(button);
    this.buttons.push({ element: button, active, available });
    return button;
  }

  /** Build compact labeled selectors without hardcoded translated content in command code. */
  private select(
    parent: HTMLElement,
    key: string,
    options: readonly (readonly [string, string])[],
    changed: (value: string) => unknown,
    literal = false,
  ): HTMLSelectElement {
    const label = document.createElement('label');
    label.className = 'select-label';
    const caption = document.createElement('span');
    caption.dataset.label = key;
    const select = document.createElement('select');
    select.dataset.title = key;
    for (const [value, text] of options) {
      const option = document.createElement('option');
      option.value = value;
      if (literal || !text.startsWith('editor.')) option.textContent = text;
      else option.dataset.label = text;
      select.append(option);
    }
    select.addEventListener('change', () => {
      if (this.editor.isEditable) changed(select.value);
    });
    label.append(caption, select);
    parent.append(label);
    return select;
  }

  /** Use an ordinary bounded color control instead of persisting free-form CSS. */
  private colorControl(
    parent: HTMLElement,
    key: string,
    value: string,
    changed: (value: string) => void,
  ): HTMLInputElement {
    const label = document.createElement('label');
    label.className = 'color-label';
    const caption = document.createElement('span');
    caption.dataset.label = key;
    label.append(createRibbonIcon(key));
    label.style.setProperty('--swatch-color', value);
    const input = document.createElement('input');
    input.type = 'color';
    input.value = value;
    input.dataset.title = key;
    input.addEventListener('input', () => {
      label.style.setProperty('--swatch-color', input.value);
      if (this.editor.isEditable) changed(input.value);
    });
    label.append(caption, input);
    parent.append(label);
    return input;
  }

  /** Create bounded search/link input without using native modal prompts. */
  private input(parent: HTMLElement, key: string, maximum: number): HTMLInputElement {
    const label = document.createElement('label');
    label.className = 'input-label';
    const caption = document.createElement('span');
    caption.dataset.label = key;
    const input = document.createElement('input');
    input.type = 'text';
    input.maxLength = maximum;
    input.dataset.title = key;
    label.append(caption, input);
    parent.append(label);
    return input;
  }

  /** Apply paragraph attributes to the selected blocks while retaining marks and text. */
  private setParagraph(attributes: Record<string, unknown>): void {
    this.editor
      .chain()
      .focus()
      .updateAttributes('paragraph', attributes)
      .updateAttributes('heading', attributes)
      .run();
  }
  /** Persist a validated physical print setting in the same undoable transaction as other document edits. */
  private setDocument(key: string, value: string | number): void {
    if (
      this.editor.state.doc.attrs.documentFormatVersion === 2 ||
      this.editor.state.doc.attrs.documentFormatVersion === 3
    ) {
      const current = getDocumentPageLayout(this.editor.state.doc.attrs);
      let next = { ...current };
      if (key === 'pageFormat') {
        const preset = pageLayoutPresets.find((paper) => paper.key === value);
        if (!preset) return;
        const landscape = current.widthUm > current.heightUm;
        next.widthUm = landscape ? preset.heightUm : preset.widthUm;
        next.heightUm = landscape ? preset.widthUm : preset.heightUm;
      } else if (key === 'pageOrientation') {
        const landscape = value === 'landscape';
        if (landscape !== current.widthUm > current.heightUm)
          [next.widthUm, next.heightUm] = [current.heightUm, current.widthUm];
      } else if (key === 'pageMarginMm') {
        next = {
          ...next,
          marginTopUm: Number(value) * 1000,
          marginRightUm: Number(value) * 1000,
          marginBottomUm: Number(value) * 1000,
          marginLeftUm: Number(value) * 1000,
        };
      } else return;
      const unchanged = Object.entries(next).every(
        ([key, value]) => value === current[key as keyof DocumentPageLayout],
      );
      if (unchanged) this.refresh();
      else if (applyPageLayout(this.editor, next)) this.editor.commands.focus();
      else {
        this.refresh();
        this.openPageLayout(next, true);
      }
      return;
    }
    this.editor
      .chain()
      .focus()
      .command(({ tr }) => {
        tr.setDocAttribute(key, value);
        return true;
      })
      .run();
  }
  /** Return to typing only after a real font or future-typing mark change. */
  private resizeFont(direction: -1 | 1): void {
    if (resizeRibbonFont(this.editor, direction)) this.editor.commands.focus();
  }

  /** Open a validated new object or the actual selected compatible target, without an editor focus command. */
  private openRichTool(tool: RichObjectTool, trigger: HTMLButtonElement, initial?: unknown): void {
    this.cancelPendingFind();
    this.findPopover.close(false);
    this.linkPopover.close(false);
    this.textTools.close(false);
    this.insertTools.close(false);
    this.pageLayoutTools.close(false);
    this.richTools.open(tool, trigger, initial);
  }

  /** Keep a visual-only format snapshot in memory; no system clipboard or note identity is copied. */
  private openTextTools(last = false): void {
    this.richTools.close(false);
    this.cancelPendingFind();
    this.findPopover.close(false);
    this.linkPopover.close(false);
    this.insertTools.close(false);
    this.pageLayoutTools.close(false);
    this.textTools.open(this.textToolsButton, last);
  }

  /** Open one insertion surface without resetting the retained document selection. */
  private openPageLayout(proposedLayout?: DocumentPageLayout, rejected = false): void {
    this.cancelPendingFind();
    this.findPopover.close(false);
    this.linkPopover.close(false);
    this.richTools.close(false);
    this.textTools.close(false);
    this.insertTools.close(false);
    this.pageLayoutTools.open(this.pageLayoutButton, proposedLayout, rejected);
  }

  /** Open one insertion surface without resetting the retained document selection. */
  private openInsertTool(
    tool: 'table' | 'symbols' | 'date' | 'cover',
    trigger: HTMLButtonElement,
  ): void {
    this.cancelPendingFind();
    this.findPopover.close(false);
    this.linkPopover.close(false);
    this.richTools.close(false);
    this.textTools.close(false);
    this.pageLayoutTools.close(false);
    this.insertTools.open(tool, trigger);
  }

  /** Keep a link form near its command while preserving the document selection and invalid input. */
  private openLink(): void {
    this.cancelPendingFind();
    if (this.linkPopover.isOpen) {
      this.linkPopover.close(true);
      return;
    }
    this.richTools.close(false);
    this.textTools.close(false);
    this.insertTools.close(false);
    this.pageLayoutTools.close(false);
    this.findPopover.close(false);
    this.link.value = String(this.editor.getAttributes('link').href ?? '');
    this.linkStatus.textContent = '';
    this.linkPopover.open(this.linkButton, this.link);
  }

  /** Cancel a queued utility opening before a context change, another tool or an outside pointer. */
  private cancelPendingFind(): void {
    if (this.pendingFindFrame !== null) window.cancelAnimationFrame(this.pendingFindFrame);
    this.pendingFindFrame = null;
    document.removeEventListener('pointerdown', this.cancelFindPointer, true);
  }

  /** Expose the anchor first; pending toolbar scroll events precede the next animation frame. */
  private openFind(replace = false): void {
    this.cancelPendingFind();
    this.richTools.close(false);
    this.textTools.close(false);
    this.insertTools.close(false);
    this.pageLayoutTools.close(false);
    this.linkPopover.close(false);
    this.findPopover.close(false);
    this.selectTab(0);
    this.findButton.scrollIntoView({ behavior: 'instant', block: 'nearest', inline: 'nearest' });
    this.pendingFindFrame = window.requestAnimationFrame(() => {
      this.cancelPendingFind();
      if (this.editor.isDestroyed || !this.editor.isEditable || this.selectedTab !== 0) return;
      this.updateMatches();
      const target = replace ? this.replacement : this.query;
      if (this.findPopover.open(this.findButton, target)) target.select();
    });
    document.addEventListener('pointerdown', this.cancelFindPointer, true);
  }
  /** Show the bounded literal-match count, never silently implying every match was scanned beyond the cap. */
  private updateMatches(): void {
    const count = findTextMatches(
      this.editor.state.doc,
      this.query.value,
      this.caseSensitive.checked,
    ).length;
    this.matchStatus.textContent = this.translate(
      count >= 1000 ? 'editor.matchesLimited' : 'editor.matches',
      count,
    );
  }
  /** Navigate without focusing the editor, so repeated Enter remains in the search control. */
  private findNext(direction: 1 | -1): void {
    const transaction = createFindNavigationTransaction(
      this.editor.state,
      this.query.value,
      this.caseSensitive.checked,
      direction,
    );
    if (transaction) {
      this.editor.view.dispatch(transaction);
      const viewport = this.root.ownerDocument.getElementById('paper-scroll');
      if (viewport) scrollFindSelection(this.editor.view, viewport);
    }
    this.updateMatches();
  }
  /** Preserve utility-control focus; explicit panel closure alone returns focus to the editor. */
  private replace(all: boolean): void {
    if (!this.editor.isEditable) return;
    const transaction = createFindReplacementTransaction(
      this.editor.state,
      this.query.value,
      this.caseSensitive.checked,
      this.replacement.value,
      all,
    );
    if (transaction) {
      this.editor.view.dispatch(transaction);
      const viewport = this.root.ownerDocument.getElementById('paper-scroll');
      if (viewport) scrollFindSelection(this.editor.view, viewport);
    }
    this.updateMatches();
  }
}
