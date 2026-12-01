import type { Node as ProseMirrorNode } from '@tiptap/pm/model';

export const maximumOutlineHeadings = 500;
export const maximumOutlineLabelScalars = 160;
export const maximumOutlineVisitedNodes = 50_000;
const maximumOutlineDepth = 48;
const maximumLabelInputUnits = 4096;

export interface OutlineIdentity {
  readonly pageId: string;
  readonly sessionId: string;
}

export interface OutlineHeading {
  /** Actual ProseMirror position immediately before this heading node. */
  readonly position: number;
  readonly level: 1 | 2 | 3;
  /** Literal display text, never HTML. Empty headings keep an empty label for the caller to localize. */
  readonly label: string;
  readonly labelTruncated: boolean;
  /** Closest preceding heading with a smaller level; skipped levels never create synthetic entries. */
  readonly parentPosition: number | null;
  readonly depth: number;
}

export interface DocumentOutlineSnapshot {
  readonly identity: Readonly<OutlineIdentity>;
  /** ProseMirror nodes are immutable by contract; this module never freezes or modifies the document. */
  readonly document: ProseMirrorNode;
  readonly headings: readonly Readonly<OutlineHeading>[];
  /** True means a further real heading was encountered; no unbounded total count is implied. */
  readonly limited: boolean;
  readonly maximumHeadings: typeof maximumOutlineHeadings;
}

export interface OutlineCurrentDocument extends OutlineIdentity {
  readonly document: ProseMirrorNode;
}

export interface OutlineNavigationTarget {
  readonly headingPosition: number;
  /** A valid text-selection position inside the still-current heading, including an empty heading. */
  readonly selectionPosition: number;
  readonly level: 1 | 2 | 3;
}

/** Reports a content-free coded rejection; aborted requests use the standard AbortError instead. */
export class DocumentOutlineError extends Error {
  readonly code: 'invalid_identity' | 'invalid_document' | 'document_limit';
  constructor(code: DocumentOutlineError['code']) {
    super('The document outline could not be calculated safely.');
    this.name = 'DocumentOutlineError';
    this.code = code;
  }
}

interface TraversalFrame {
  readonly node: ProseMirrorNode;
  readonly contentStart: number;
  readonly depth: number;
  nextChild: number;
  offset: number;
}

/**
 * Projects real production-schema headings into an immutable, bounded outline without a transaction,
 * serialization, persistent identifier, editor counter or history operation. Rebuild after docChanged.
 */
export function buildDocumentOutline(
  document: ProseMirrorNode,
  identity: OutlineIdentity,
  signal?: AbortSignal,
): DocumentOutlineSnapshot {
  checkAbort(signal);
  if (!validIdentity(identity)) throw new DocumentOutlineError('invalid_identity');
  if (!isDocument(document)) throw new DocumentOutlineError('invalid_document');
  const headingType = document.type.schema.nodes.heading;
  const headings: Readonly<OutlineHeading>[] = [];
  const ancestors: Readonly<OutlineHeading>[] = [];
  const frames: TraversalFrame[] = [
    { node: document, contentStart: 0, depth: 0, nextChild: 0, offset: 0 },
  ];
  let visited = 0;
  let limited = false;
  while (frames.length) {
    checkAbort(signal);
    const frame = frames[frames.length - 1]!;
    if (frame.nextChild >= frame.node.childCount) {
      frames.pop();
      continue;
    }
    if (++visited > maximumOutlineVisitedNodes) throw new DocumentOutlineError('document_limit');
    const node = frame.node.child(frame.nextChild++);
    const position = frame.contentStart + frame.offset;
    frame.offset += node.nodeSize;
    const depth = frame.depth + 1;
    if (depth > maximumOutlineDepth) throw new DocumentOutlineError('document_limit');
    if (headingType && node.type === headingType) {
      const level: unknown = node.attrs.level;
      if (!node.isTextblock || (level !== 1 && level !== 2 && level !== 3))
        throw new DocumentOutlineError('invalid_document');
      if (headings.length === maximumOutlineHeadings) {
        limited = true;
        break;
      }
      const text = headingLabel(node, signal);
      while (ancestors.length && ancestors[ancestors.length - 1]!.level >= level) ancestors.pop();
      const heading = Object.freeze({
        position,
        level,
        label: text.label,
        labelTruncated: text.truncated,
        parentPosition: ancestors[ancestors.length - 1]?.position ?? null,
        depth: ancestors.length,
      });
      headings.push(heading);
      ancestors.push(heading);
    }
    // Textblocks cannot contain heading blocks in the validated schema. Do not inspect code or attributes.
    if (!node.isLeaf && !node.isTextblock)
      frames.push({ node, contentStart: position + 1, depth, nextChild: 0, offset: 0 });
  }
  checkAbort(signal);
  return Object.freeze({
    identity: Object.freeze({ pageId: identity.pageId, sessionId: identity.sessionId }),
    document,
    headings: Object.freeze(headings),
    limited,
    maximumHeadings: maximumOutlineHeadings,
  });
}

/**
 * Refuses stale page/session/document references before proposing a selection-only navigation target.
 * It never dispatches, focuses, scrolls or constructs a transaction; the caller must recheck at use time.
 */
export function validateOutlineTarget(
  snapshot: DocumentOutlineSnapshot,
  headingPosition: number,
  current: OutlineCurrentDocument,
  signal?: AbortSignal,
): Readonly<OutlineNavigationTarget> | null {
  checkAbort(signal);
  if (
    !snapshot ||
    !validIdentity(snapshot.identity) ||
    !validIdentity(current) ||
    !isDocument(current.document) ||
    current.document !== snapshot.document ||
    current.pageId !== snapshot.identity.pageId ||
    current.sessionId !== snapshot.identity.sessionId ||
    !Number.isSafeInteger(headingPosition) ||
    headingPosition < 0 ||
    headingPosition >= current.document.content.size
  )
    return null;
  const entry = snapshot.headings.find((heading) => heading.position === headingPosition);
  if (!entry) return null;
  const node = current.document.nodeAt(headingPosition);
  if (
    !node ||
    node.type !== current.document.type.schema.nodes.heading ||
    !node.isTextblock ||
    node.attrs.level !== entry.level ||
    (entry.level !== 1 && entry.level !== 2 && entry.level !== 3)
  )
    return null;
  return Object.freeze({
    headingPosition,
    selectionPosition: headingPosition + 1,
    level: entry.level,
  });
}

function validIdentity(identity: OutlineIdentity | null | undefined): identity is OutlineIdentity {
  return (
    !!identity &&
    typeof identity.pageId === 'string' &&
    /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/.test(identity.pageId) &&
    identity.pageId !== '00000000-0000-0000-0000-000000000000' &&
    typeof identity.sessionId === 'string' &&
    /^[0-9a-f]{32}$/.test(identity.sessionId) &&
    identity.sessionId !== '00000000000000000000000000000000'
  );
}

function isDocument(document: ProseMirrorNode | null | undefined): document is ProseMirrorNode {
  return (
    !!document &&
    document.type?.name === 'doc' &&
    document.type.schema.topNodeType === document.type
  );
}

/** Read only bounded literal inline text; neither marks, attributes nor leaf-text callbacks supply labels. */
function headingLabel(
  node: ProseMirrorNode,
  signal?: AbortSignal,
): { label: string; truncated: boolean } {
  const characters: string[] = [];
  let pendingSpace = false;
  let scanned = 0;
  let truncated = false;
  let stop = false;
  for (let index = 0; index < node.childCount && !stop; index++) {
    checkAbort(signal);
    const child = node.child(index);
    const value = child.isText ? child.text! : ' ';
    if (!child.isText && child.type.name !== 'hardBreak') truncated = true;
    for (const character of value) {
      if ((scanned & 63) === 0) checkAbort(signal);
      if (scanned + character.length > maximumLabelInputUnits) {
        truncated = true;
        stop = true;
        break;
      }
      scanned += character.length;
      const point = character.codePointAt(0)!;
      if (point >= 0xd800 && point <= 0xdfff) throw new DocumentOutlineError('invalid_document');
      if (/\s/u.test(character)) {
        pendingSpace = characters.length !== 0;
        continue;
      }
      if (point < 32 || point === 127) throw new DocumentOutlineError('invalid_document');
      if (pendingSpace) {
        characters.push(' ');
        pendingSpace = false;
      }
      characters.push(character);
      if (characters.length > maximumOutlineLabelScalars) {
        truncated = true;
        stop = true;
        break;
      }
    }
  }
  return {
    label: truncated
      ? characters.slice(0, maximumOutlineLabelScalars - 1).join('') + '…'
      : characters.join(''),
    truncated,
  };
}

function checkAbort(signal?: AbortSignal): void {
  if (signal?.aborted) throw new DOMException('Outline calculation was aborted.', 'AbortError');
}
