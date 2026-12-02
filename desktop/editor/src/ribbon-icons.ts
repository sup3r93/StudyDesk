/** Original code-native ribbon artwork. Each icon is decorative; its control supplies the localized name. */
const iconPaths: Readonly<Record<string, readonly string[]>> = {
  'editor.equation.label': ['M3 12h18', 'm6 3 5 5m0-5-5 5', 'm8 16 3 5 3-5m-3 5-2 2'],
  'editor.richObject.drawing': [
    'M3 3h8v8H3z',
    'M21 10a4 4 0 1 1-8 0 4 4 0 0 1 8 0Z',
    'm10 14 6 8H4z',
  ],
  'editor.textBox.label': ['M3 4h18v16H3z', 'M7 8h10m-10 4h10m-10 4h6'],
  'editor.richObject.editSelected': [
    'M3 8V3h5m8 0h5v5M3 16v5h5m8 0h5v-5',
    'm8 16 1-4 8-8 3 3-8 8zM15 6l3 3',
  ],
  'editor.undo': ['M8 5 3 10l5 5', 'M3 10h10a7 7 0 0 1 7 7v2'],
  'editor.redo': ['m16 5 5 5-5 5', 'M21 10H11a7 7 0 0 0-7 7v2'],
  'editor.style': ['m5 18 5-13 5 13', 'M7 13h6', 'M17 7h4m-4 5h3m-3 5h4'],
  'editor.font': ['m4 20 7-16 7 16', 'M7 14h8', 'M2 20h5m8 0h6'],
  'editor.cover': ['M5 3h14v18H5z', 'M8 7h8m-8 3h8m-7 7h6'],
  'editor.cover.simple': ['M5 2h14v20H5z', 'M8 8h8m-8 3h8m-8 7h8'],
  'editor.cover.academic': ['M5 2h14v20H5z', 'M8 6h8m-8 3h8m-8 4h8m-8 3h6m-6 3h8'],
  'editor.fontGrow': ['m3 20 5-15 5 15M5 14h6', 'M19 4v8m-4-4h8'],
  'editor.fontShrink': ['m3 20 5-15 5 15M5 14h6', 'M15 8h8'],
  'editor.selectAll': ['M4 3h4m4 0h4m4 0v4m0 4v4m0 4h-4m-4 0H8m-4 0v-4m0-4V7', 'M8 8h8v8H8z'],
  'editor.symbols': ['M5 20h5v-4a7 7 0 1 1 4 0v4h5'],
  'editor.dateTime': ['M4 5h16v16H4zM8 3v4m8-4v4M4 10h16', 'M9 14h.1m5 0h.1m-5 4h.1'],
  'editor.table.insert': ['M3 4h18v16H3zM3 9h18M3 14h18M9 4v16M15 4v16'],
  'editor.insertDate': ['M4 5h16v16H4zM8 3v4m8-4v4M4 10h16', 'M9 14h6m-6 4h4'],
  'editor.insertDateTime': [
    'M3 5h15v6M7 3v4m7-4v4M3 10v10h6',
    'M21 17a6 6 0 1 1-12 0 6 6 0 0 1 12 0Zm-6-3v3l2 1',
  ],
  'editor.fontSize': ['M3 5h11M8.5 5v15M5 20h7', 'M18 5v15m-3-12 3-3 3 3m-6 9 3 3 3-3'],
  'editor.paragraph': ['M12 4H9a4 4 0 0 0 0 8h3', 'M12 4v16m5-16v16M9 4h11'],
  'editor.heading1': ['M4 5v14M12 5v14M4 12h8', 'm17 8 3-2v13m-3 0h6'],
  'editor.heading2': ['M3 5v14M11 5v14M3 12h8', 'M16 9a3 3 0 0 1 6 0c0 3-6 5-6 9h6'],
  'editor.heading3': ['M3 5v14M11 5v14M3 12h8', 'M16 7h3a3 3 0 0 1 0 6h-2m2 0a3 3 0 0 1 0 6h-3'],
  'editor.bold': ['M7 4v16h7a4 4 0 0 0 0-8H7', 'M7 4h6a4 4 0 0 1 0 8'],
  'editor.italic': ['M11 4h8M5 20h8M15 4 9 20'],
  'editor.underline': ['M6 4v8a6 6 0 0 0 12 0V4', 'M4 21h16'],
  'editor.strike': [
    'M17 6c-1-2-3-2-5-2-3 0-5 1-5 4 0 2 2 3 5 4s5 2 5 4c0 3-2 4-5 4-2 0-4-1-5-2',
    'M3 12h18',
  ],
  'editor.subscript': ['m4 6 9 12M13 6 4 18', 'M17 16a2 2 0 0 1 4 0c0 2-4 3-4 5h4'],
  'editor.superscript': ['m4 6 9 12M13 6 4 18', 'M17 5a2 2 0 0 1 4 0c0 2-4 3-4 5h4'],
  'editor.color': ['m6 16 6-12 6 12M8 12h8', 'M4 21h16'],
  'editor.highlight': ['m5 14 9-10 6 6-10 9H5z', 'm11 7 6 6M5 19l-2 2h11'],
  'editor.clearHighlight': ['m5 14 9-10 6 6-10 9H5z', 'm11 7 6 6M3 21h9', 'm17 17 4 4m0-4-4 4'],
  'editor.clearFormatting': ['M4 5h12M10 5v14M6 19h8', 'm16 15 5 6m0-6-5 6'],
  'editor.align.left': ['M4 5h16M4 10h11M4 15h16M4 20h11'],
  'editor.align.center': ['M3 5h18M7 10h10M3 15h18M7 20h10'],
  'editor.align.right': ['M4 5h16M9 10h11M4 15h16M9 20h11'],
  'editor.align.justify': ['M4 5h16M4 10h16M4 15h16M4 20h16'],
  'editor.lineHeight': ['M11 5h10M11 12h10M11 19h10', 'M5 4v16M2 7l3-3 3 3m-6 10 3 3 3-3'],
  'editor.bullets': ['M9 5h12M9 12h12M9 19h12', 'M3 5h.1M3 12h.1M3 19h.1'],
  'editor.numbering': [
    'M10 5h11M10 12h11M10 19h11',
    'm3 3 2-1v6M3 8h4M3 12c0-3 4-3 4 0 0 2-4 3-4 5h4M3 21h4',
  ],
  'editor.checklist': ['M10 6h11M10 12h11M10 18h11', 'm2 5 2 2 3-4m-5 8 2 2 3-4m-5 8 2 2 3-4'],
  'editor.outdent': ['M3 4h18M11 9h10M11 14h10M3 20h18', 'm7 8-4 4 4 4'],
  'editor.indent': ['M3 4h18M11 9h10M11 14h10M3 20h18', 'm3 8 4 4-4 4'],
  'editor.findReplace': ['M16 9a6 6 0 1 1-12 0 6 6 0 0 1 12 0Zm-2 5 6 6', 'M8 20h7m-2-2 2 2-2 2'],
  'editor.find': ['M17 10a7 7 0 1 1-14 0 7 7 0 0 1 14 0Zm-2 5 6 6'],
  'editor.findPrevious': ['M12 20V4m-6 6 6-6 6 6'],
  'editor.findNext': ['M12 4v16m-6-6 6 6 6-6'],
  'editor.replaceWith': ['M4 6h10m-3-3 3 3-3 3M20 18H10m3-3-3 3 3 3', 'M3 13v5h3M21 11V6h-3'],
  'editor.replace': ['M4 6h12m-3-3 3 3-3 3M20 18H8m3-3-3 3 3 3'],
  'editor.replaceAll': ['M4 4h12m-3-3 3 3-3 3M20 20H8m3-3-3 3 3 3', 'M4 10h16M4 14h16'],
  'editor.matchCase': ['m3 18 5-12 5 12M5 14h6', 'M21 12v6m0-3a3 3 0 1 0-6 0 3 3 0 0 0 6 0'],
  'editor.close': ['m6 6 12 12M18 6 6 18'],
  'editor.image': ['M3 4h18v16H3z', 'm3 17 5-5 4 4 3-3 6 6', 'M16 8h.1'],
  'editor.table': ['M3 4h18v16H3zM3 9h18M3 14h18M9 4v16M15 4v16'],
  'editor.link': ['m10 7 2-2a5 5 0 0 1 7 7l-2 2M14 17l-2 2a5 5 0 0 1-7-7l2-2', 'm8 16 8-8'],
  'editor.linkUrl': ['m10 7 2-2a5 5 0 0 1 7 7l-2 2M14 17l-2 2a5 5 0 0 1-7-7l2-2', 'm8 16 8-8'],
  'editor.applyLink': [
    'm9 7 2-2a5 5 0 0 1 7 7l-1 1M12 16l-1 1a5 5 0 0 1-7-7l2-2',
    'm7 13 6-6',
    'm15 19 2 2 5-6',
  ],
  'editor.removeLink': ['m10 7 2-2a5 5 0 0 1 7 7l-2 2M14 17l-2 2a5 5 0 0 1-7-7l2-2', 'm3 3 18 18'],
  'editor.quote': [
    'M10 6H4v7h6v-2H6v-1h4V6Zm0 7c0 4-2 6-6 6',
    'M20 6h-6v7h6v-2h-4v-1h4V6Zm0 7c0 4-2 6-6 6',
  ],
  'editor.horizontalRule': ['M3 12h18M6 5h12M6 19h12'],
  'editor.codeBlock': ['m8 7-5 5 5 5m8-10 5 5-5 5m-3-13-2 16'],
  'editor.pageBreak': ['M5 9V3h14v6M5 15v6h14v-6', 'M2 12h4m4 0h4m4 0h4'],
  'editor.table.rowBefore': ['M4 8h16v12H4zM4 14h16M10 8v12M15 8v12', 'M12 2v4m-2-2h4'],
  'editor.table.rowAfter': ['M4 4h16v12H4zM4 10h16M10 4v12M15 4v12', 'M12 18v4m-2-2h4'],
  'editor.table.deleteRow': ['M4 4h16v5H4zM4 15h16v5H4z', 'M7 12h10'],
  'editor.table.columnBefore': ['M8 4h12v16H8zM14 4v16M8 10h12M8 15h12', 'M2 12h4m-2-2v4'],
  'editor.table.columnAfter': ['M4 4h12v16H4zM10 4v16M4 10h12M4 15h12', 'M18 12h4m-2-2v4'],
  'editor.table.deleteColumn': ['M4 4h5v16H4zM15 4h5v16h-5z', 'M12 8v8'],
  'editor.table.headerRow': ['M4 5h16v14H4zM4 11h16M10 11v8M15 11v8', 'M7 8h10'],
  'editor.table.headerColumn': ['M4 5h16v14H4zM10 5v14M10 10h10M10 15h10', 'M7 8v8'],
  'editor.table.mergeCells': ['M3 5h18v14H3z', 'M3 12h5m-1-3 3 3-3 3M21 12h-5m1-3-3 3 3 3'],
  'editor.table.splitCell': ['M3 5h18v14H3zM12 5v14', 'M9 12H5m2-2-2 2 2 2m8-2h4m-2-2 2 2-2 2'],
  'editor.table.deleteTable': ['M3 4h14v14H3zM3 9h14M8 4v14M13 4v9', 'm15 15 6 6m0-6-6 6'],
  'editor.diagram.process': ['M2 8h5v8H2zM17 8h5v8h-5z', 'M9 12h6m-2-2 2 2-2 2'],
  'editor.diagram.cycle': [
    'M19 8a8 8 0 0 0-13-2L3 9m0-5v5h5',
    'M5 16a8 8 0 0 0 13 2l3-3m0 5v-5h-5',
  ],
  'editor.diagram.hierarchy': ['M9 3h6v5H9zM2 16h6v5H2zM16 16h6v5h-6z', 'M12 8v4M5 16v-4h14v4'],
  'editor.diagram.list': ['M4 3h16v4H4zM4 10h16v4H4zM4 17h16v4H4z'],
  'editor.template.question': ['M4 4h16v13H9l-5 4z', 'M9 8a3 3 0 0 1 6 0c0 2-3 2-3 4M12 14h.1'],
  'editor.template.definition': [
    'M12 6C8 3 5 3 2 4v15c3-1 6-1 10 2 4-3 7-3 10-2V4c-3-1-6-1-10 2v15',
    'M5 8h3m-3 4h3m8-4h3m-3 4h3',
  ],
  'editor.template.example': [
    'M9 17c0-3-4-4-4-8a7 7 0 0 1 14 0c0 4-4 5-4 8',
    'M9 18h6M10 21h4M12 10v5m-3-5 3 3 3-3',
  ],
  'editor.template.warning': ['m12 3 10 18H2z', 'M12 9v5m0 3h.1'],
  'editor.template.carePlan': ['M8 5H5v16h14V5h-3M8 3h8v4H8z', 'm8 12 2 2 3-4M8 18h7'],
  'editor.template.medicine': ['m5 9 4-4a7 7 0 0 1 10 10l-4 4A7 7 0 0 1 5 9Z', 'm7 7 10 10'],
  'editor.template.laboratory': ['M8 3h8M10 3v7L4 20v1h16v-1l-6-10V3', 'M7 16h10m-7 3h.1m3-5h.1'],
  'editor.template.procedure': [
    'M9 4h12M9 12h12M9 20h12',
    'M3 2h2v4H3zM3 10h2v4H3zM3 18h2v4H3zM4 6v4m0 4v4',
  ],
  'editor.template.case': [
    'M3 7h7l2-3h9v17H3z',
    'M15 11a2 2 0 1 1-4 0 2 2 0 0 1 4 0Zm-6 7c0-4 8-4 8 0',
  ],
  'editor.textTools': ['m2 20 5-15 5 15M4 14h6', 'm14 18 4-10 4 10m-6-4h4'],
  'editor.case.upper': ['m3 20 5-15 5 15M5 14h6', 'M19 18V4m-3 3 3-3 3 3'],
  'editor.case.lower': ['M12 10v10M12 15a5 5 0 1 0 0 .1', 'M19 4v14m-3-3 3 3 3-3'],
  'editor.case.sentence': ['m2 18 4-13 4 13M4 13h4', 'M13 18h.1M16 9h6m-6 4h6m-6 4h4'],
  'editor.case.title': ['M3 5h10M8 5v15', 'M16 11h6m-3 0v9'],
  'editor.case.toggle': ['m2 20 4-12 4 12M4 16h4', 'M14 5h8m-3-3 3 3-3 3M22 18h-8m3-3-3 3 3 3'],
  'editor.formatPainter.copy': ['M4 3h12v10H4zM4 7h12M16 9h4v7h-8v5', 'M9 10h2'],
  'editor.formatPainter.apply': ['M3 3h11v9H3zM14 8h4v6h-8v7', 'm15 19 2 2 5-6'],
  'editor.pageLayout.title': ['M4 3h16v18H4zM8 7h8v10H8z', 'M4 12h4m8 0h4'],
  'editor.paperSize': ['M6 3h12v18H6z', 'M9 7h6m-6 4h6m-6 4h4'],
  'editor.orientation': ['M3 9h10v13H3zM16 3h6v10h-6', 'M8 5a5 5 0 0 1 5-3m-2-1 2 1-1 2'],
  'editor.margins': ['M4 3h16v18H4zM8 7h8v10H8z'],
  'editor.viewZoom': ['M16 9a6 6 0 1 1-12 0 6 6 0 0 1 12 0Zm-2 5 6 6', 'M7 9h6m-3-3v6'],
  'editor.fitWidth': ['M3 5v14m18-14v14M3 12h18m-15-3-3 3 3 3m12-6 3 3-3 3'],
  'editor.outline.toggle': ['M3 5h3m-3 7h3m-3 7h3M10 5h11M10 12h8M10 19h11'],
  'editor.tab.text': ['m3 20 5-16 5 16M5 14h6', 'M16 7h5m-5 5h5m-5 5h5'],
  'editor.tab.insert': ['M4 4h16v16H4z', 'M12 8v8m-4-4h8'],
  'editor.tab.study': ['M12 6C8 3 5 3 2 4v15c3-1 6-1 10 2 4-3 7-3 10-2V4c-3-1-6-1-10 2v15'],
  'editor.tab.layout': ['M5 3h14v18H5z', 'M8 6h8v4H8zM8 13h3v5H8zM14 13h2m-2 3h2'],
  'editor.tab.table': ['M3 4h18v16H3zM3 9h18M3 14h18M9 4v16M15 4v16'],
};

const fallbackPaths = ['M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h6v6h-6z'];
const svgNamespace = 'http://www.w3.org/2000/svg';

/** Create inert SVG geometry only; unknown future commands receive a neutral control icon. */
export function createRibbonIcon(key: string): SVGSVGElement {
  const svg = document.createElementNS(svgNamespace, 'svg');
  svg.classList.add('ribbon-icon');
  svg.setAttribute('viewBox', '0 0 24 24');
  svg.setAttribute('width', '24');
  svg.setAttribute('height', '24');
  svg.setAttribute('fill', 'none');
  svg.setAttribute('stroke', 'currentColor');
  svg.setAttribute('stroke-width', '1.8');
  svg.setAttribute('stroke-linecap', 'round');
  svg.setAttribute('stroke-linejoin', 'round');
  svg.setAttribute('aria-hidden', 'true');
  svg.setAttribute('focusable', 'false');
  const paths = Object.hasOwn(iconPaths, key) ? iconPaths[key]! : fallbackPaths;
  for (const data of paths) {
    const path = document.createElementNS(svgNamespace, 'path');
    path.setAttribute('d', data);
    svg.append(path);
  }
  return svg;
}
