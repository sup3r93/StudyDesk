import { Node } from '@tiptap/core';
import type { Editor, JSONContent } from '@tiptap/core';
import type { DOMOutputSpec } from '@tiptap/pm/model';
import { registerStudyNodeView, requireExactFields, validatePlainText } from './study-node-views';
import type { StudyTranslate } from './study-node-views';

export interface QuestionAnswerData {
  question: string;
  answer: string;
}

/** Keep question/answer fields bounded, plain and independent from the ephemeral disclosure state. */
export function validateQuestionAnswer(value: unknown): asserts value is QuestionAnswerData {
  requireExactFields(value, ['question', 'answer']);
  validatePlainText(value.question, 1000, true);
  validatePlainText(value.answer, 8000, true);
}

/** Own only transient presentation state: toggling never requires an editor, a transaction or stored metadata. */
export class AnswerDisclosure {
  private revealed = false;
  /** Toggle a read-view answer without changing its stored text. */
  toggle(): void {
    this.revealed = !this.revealed;
  }
  /** Start a newly loaded note with its answers hidden. */
  reset(): void {
    this.revealed = false;
  }
  /** Show all text in edit mode and otherwise respect the local read-view selection. */
  isVisible(editable: boolean): boolean {
    return editable || this.revealed;
  }
}

/** Save a hand-written field through the normal guarded, undoable document transaction. */
export function updateQuestionAnswer(
  editor: Editor,
  position: number,
  field: 'question' | 'answer',
  value: string,
): boolean {
  if (!editor.extensionManager || !editor.isEditable) return false;
  const node = editor.state.doc.nodeAt(position);
  if (node?.type.name !== 'questionAnswer') return false;
  const data: QuestionAnswerData = {
    question: node.attrs.question,
    answer: node.attrs.answer,
    [field]: value,
  };
  try {
    validateQuestionAnswer(data);
  } catch {
    return false;
  }
  if (node.attrs[field] === value) return false;
  const before = editor.state.doc;
  editor.view.dispatch(editor.state.tr.setNodeMarkup(position, undefined, data));
  return !editor.state.doc.eq(before);
}

/** Serialize inert static text; disclosure is intentionally absent from both JSON and printable output. */
export function questionAnswerOutput(
  data: QuestionAnswerData,
  translate: StudyTranslate,
): DOMOutputSpec {
  validateQuestionAnswer(data);
  return [
    'section',
    {
      class: 'question-answer',
      'data-question-answer': 'true',
      'data-question': data.question,
      'data-answer': data.answer,
    },
    [
      'div',
      { class: 'question-answer-question' },
      data.question || translate('editor.qa.emptyQuestion'),
    ],
    ['div', { class: 'question-answer-answer' }, data.answer || translate('editor.qa.emptyAnswer')],
  ];
}

/** Reject marker-only pasted sections so an atomic node cannot silently discard their inner content. */
export function readQuestionAnswerElement(
  element: Pick<Element, 'getAttribute'>,
): QuestionAnswerData | false {
  const question = element.getAttribute('data-question');
  const answer = element.getAttribute('data-answer');
  if (
    element.getAttribute('data-question-answer') !== 'true' ||
    question === null ||
    answer === null ||
    question.length > 2000 ||
    answer.length > 16000
  )
    return false;
  try {
    const data = { question, answer };
    validateQuestionAnswer(data);
    return data;
  } catch {
    return false;
  }
}

/** Store hand-written prompts as one semantic node, with a DOM-only answer toggle in reading mode. */
export const QuestionAnswer = Node.create<{ translate: StudyTranslate }>({
  name: 'questionAnswer',
  group: 'block',
  atom: true,
  draggable: false,
  addOptions() {
    return { translate: (key) => key };
  },
  addAttributes() {
    return { question: { default: '' }, answer: { default: '' } };
  },
  parseHTML() {
    return [
      {
        tag: 'section[data-question-answer]',
        getAttrs: (element) => readQuestionAnswerElement(element as HTMLElement),
      },
    ];
  },
  renderHTML({ node }) {
    return questionAnswerOutput(node.attrs as QuestionAnswerData, this.options.translate);
  },
  addNodeView() {
    return ({ node, editor, getPos }) => {
      const translate = this.options.translate;
      const disclosure = new AnswerDisclosure();
      const dom = document.createElement('section');
      dom.className = 'question-answer';
      dom.contentEditable = 'false';
      const question = document.createElement('div');
      question.className = 'question-answer-question';
      const answer = document.createElement('div');
      answer.className = 'question-answer-answer';
      answer.id = 'qa-answer-' + crypto.randomUUID();
      const toggle = document.createElement('button');
      toggle.type = 'button';
      toggle.className = 'question-answer-toggle';
      toggle.setAttribute('aria-controls', answer.id);
      const controls = document.createElement('div');
      controls.className = 'question-answer-controls';
      const inputs: {
        field: 'question' | 'answer';
        caption: HTMLElement;
        input: HTMLTextAreaElement;
      }[] = [];
      for (const field of ['question', 'answer'] as const) {
        const label = document.createElement('label');
        const caption = document.createElement('span');
        const input = document.createElement('textarea');
        input.rows = field === 'question' ? 2 : 4;
        input.maxLength = field === 'question' ? 2000 : 16000;
        label.append(caption, input);
        controls.append(label);
        inputs.push({ field, caption, input });
        input.addEventListener('input', () => {
          const position = getPos();
          if (typeof position === 'number')
            updateQuestionAnswer(editor, position, field, input.value);
          refresh();
        });
      }
      const hint = document.createElement('p');
      hint.className = 'study-node-hint';
      controls.append(hint);
      dom.append(question, toggle, answer, controls);
      let wasEditable = editor.isEditable;
      toggle.addEventListener('click', () => {
        disclosure.toggle();
        refresh();
      });
      /** Only presentation is refreshed: showing an answer has no document/history/sequence effect. */
      const refresh = (reset = false) => {
        const data = node.attrs as QuestionAnswerData;
        validateQuestionAnswer(data);
        const editable = editor.isEditable;
        if (reset || (wasEditable && !editable)) disclosure.reset();
        wasEditable = editable;
        question.textContent = data.question || translate('editor.qa.emptyQuestion');
        answer.textContent = data.answer || translate('editor.qa.emptyAnswer');
        answer.hidden = !disclosure.isVisible(editable);
        toggle.hidden = editable;
        controls.hidden = !editable;
        toggle.textContent = translate(
          disclosure.isVisible(false) ? 'editor.qa.hideAnswer' : 'editor.qa.showAnswer',
        );
        toggle.setAttribute('aria-expanded', String(disclosure.isVisible(false)));
        for (const { field, caption, input } of inputs) {
          caption.textContent = translate(`editor.${field}`);
          input.setAttribute('aria-label', translate(`editor.${field}`));
          if (input.value !== data[field]) input.value = data[field];
          input.disabled = !editable;
        }
        hint.textContent = translate('editor.qa.printHint');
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
          !!(event.target as Element | null)?.closest(
            '.question-answer-controls, .question-answer-toggle',
          ),
        ignoreMutation: () => true,
        destroy: unregister,
      };
    };
  },
});

/** Include hand-written question and answer text in document statistics without exposing UI labels as content. */
export function questionAnswerText(node: JSONContent): string {
  return node.type === 'questionAnswer' ? `${node.attrs!.question} ${node.attrs!.answer}` : '';
}
