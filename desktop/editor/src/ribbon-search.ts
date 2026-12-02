import { TextSelection } from '@tiptap/pm/state';
import type { EditorState, Transaction } from '@tiptap/pm/state';
import { findTextMatches } from './document-model';

/** Select a bounded literal match without requesting DOM focus or creating a document/history change. */
export function createFindNavigationTransaction(
  state: EditorState,
  query: string,
  matchCase: boolean,
  direction: 1 | -1,
): Transaction | null {
  const matches = findTextMatches(state.doc, query, matchCase);
  const selection = state.selection;
  const match =
    direction > 0
      ? (matches.find((item) => item.from >= selection.to) ?? matches[0])
      : (matches
          .slice()
          .reverse()
          .find((item) => item.to <= selection.from) ?? matches.at(-1));
  return match
    ? state.tr
        .setSelection(TextSelection.create(state.doc, match.from, match.to))
        .setMeta('addToHistory', false)
        .scrollIntoView()
    : null;
}

/** Replace one selected match or the bounded match set in a single transaction, preserving the caller's focused control. */
export function createFindReplacementTransaction(
  state: EditorState,
  query: string,
  matchCase: boolean,
  replacement: string,
  all: boolean,
): Transaction | null {
  const matches = findTextMatches(state.doc, query, matchCase);
  const selected = matches.find(
    (item) => item.from === state.selection.from && item.to === state.selection.to,
  );
  const targets = all ? matches : selected ? [selected] : [];
  if (!targets.length) return createFindNavigationTransaction(state, query, matchCase, 1);
  const transaction = state.tr;
  for (const target of targets.slice().reverse())
    transaction.insertText(replacement, target.from, target.to);
  return transaction.scrollIntoView();
}
