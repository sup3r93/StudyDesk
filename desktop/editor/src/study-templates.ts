import type { JSONContent } from '@tiptap/core';

export type Translate = (key: string, ...values: unknown[]) => string;
export const templateNames = [
  'question',
  'definition',
  'example',
  'warning',
  'carePlan',
  'medicine',
  'laboratory',
  'procedure',
  'case',
] as const;
export type TemplateName = (typeof templateNames)[number];

/** Create an ordinary paragraph without adding a pretend answer or clinical fact. */
function paragraph(text?: string): JSONContent {
  return { type: 'paragraph', ...(text ? { content: [{ type: 'text', text }] } : {}) };
}

/** Create a labeled two-column worksheet; every value cell starts empty. */
function worksheet(title: string, fields: string[], translate: Translate): JSONContent[] {
  return [
    { type: 'heading', attrs: { level: 2 }, content: [{ type: 'text', text: title }] },
    {
      type: 'table',
      content: [
        {
          type: 'tableRow',
          content: ['editor.field', 'editor.notes'].map((key) => ({
            type: 'tableHeader',
            content: [paragraph(translate(key))],
          })),
        },
        ...fields.map((key) => ({
          type: 'tableRow',
          content: [
            { type: 'tableCell', content: [paragraph(translate(key))] },
            { type: 'tableCell', content: [paragraph()] },
          ],
        })),
      ],
    },
    paragraph(),
  ];
}

/** Insert user-fillable study structures only; templates supply no medical recommendations, doses or reference ranges. */
export function buildStudyTemplate(name: TemplateName, translate: Translate): JSONContent[] {
  if (name === 'definition' || name === 'example' || name === 'warning') {
    return [
      {
        type: 'studyCallout',
        attrs: { tone: name },
        content: [paragraph(translate(`editor.template.${name}`)), paragraph()],
      },
      paragraph(),
    ];
  }
  if (name === 'question') {
    return [{ type: 'questionAnswer', attrs: { question: '', answer: '' } }, paragraph()];
  }
  if (name === 'procedure') {
    return [
      {
        type: 'heading',
        attrs: { level: 2 },
        content: [{ type: 'text', text: translate('editor.template.procedure') }],
      },
      {
        type: 'taskList',
        content: ['preparation', 'execution', 'documentation'].map((key) => ({
          type: 'taskItem',
          attrs: { checked: false },
          content: [paragraph(translate(`editor.${key}`)), paragraph()],
        })),
      },
      paragraph(),
    ];
  }
  const fields: Record<'carePlan' | 'medicine' | 'laboratory' | 'case', string[]> = {
    carePlan: ['assessment', 'problem', 'goal', 'actions', 'evaluation'],
    medicine: [
      'activeIngredient',
      'class',
      'mechanism',
      'dose',
      'route',
      'effects',
      'contraindications',
      'references',
    ],
    laboratory: ['test', 'result', 'unit', 'referenceRange', 'observations', 'references'],
    case: ['context', 'observations', 'assessment', 'goal', 'actions', 'evaluation', 'references'],
  };
  return worksheet(
    translate(`editor.template.${name}`),
    fields[name].map((field) => `editor.${field}`),
    translate,
  );
}
