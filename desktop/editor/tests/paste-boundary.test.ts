import './register-typescript.ts';
import assert from 'node:assert/strict';
import test from 'node:test';
const { createDiagram, readDiagramElement } = await import('../src/guided-diagrams.ts');
const { readQuestionAnswerElement } = await import('../src/question-answer.ts');

/** Model only DOM attribute access; no browser, active markup or network is needed for parser boundaries. */
function attributes(values: Record<string, string>): Pick<Element, 'getAttribute'> {
  return { getAttribute: (name: string) => values[name] ?? null };
}

test('oversized pasted diagrams are rejected before JSON.parse is called', () => {
  const original = JSON.parse;
  let called = false;
  JSON.parse = (...args: Parameters<typeof JSON.parse>) => {
    called = true;
    return original(...args);
  };
  try {
    assert.equal(
      readDiagramElement(
        attributes({
          'data-guided-diagram': 'process',
          'data-elements': '[' + ' '.repeat(32768) + ']',
        }),
      ),
      false,
    );
    assert.equal(called, false);
  } finally {
    JSON.parse = original;
  }
});

test('valid bounded diagram markup retains its exact structured labels and identity', () => {
  const data = createDiagram('process');
  assert.deepEqual(
    readDiagramElement(
      attributes({
        'data-guided-diagram': data.kind,
        'data-elements': JSON.stringify(data.elements),
      }),
    ),
    data,
  );
  assert.equal(
    readDiagramElement(attributes({ 'data-guided-diagram': 'process', 'data-elements': '{' })),
    false,
  );
});

test('marker-only question markup is not consumed as an empty atomic study node', () => {
  assert.equal(readQuestionAnswerElement(attributes({ 'data-question-answer': 'true' })), false);
  assert.equal(
    readQuestionAnswerElement(
      attributes({ 'data-question-answer': 'true', 'data-question': 'Keep this question' }),
    ),
    false,
  );
  assert.equal(
    readQuestionAnswerElement(
      attributes({ 'data-question-answer': 'false', 'data-question': 'Q', 'data-answer': 'A' }),
    ),
    false,
  );
  assert.deepEqual(
    readQuestionAnswerElement(
      attributes({ 'data-question-answer': 'true', 'data-question': '', 'data-answer': '' }),
    ),
    { question: '', answer: '' },
  );
});

test('question markup retains plain text and refuses oversized fields before creating a node', () => {
  const value = { question: '<script>text only</script>', answer: 'Answer & explanation' };
  assert.deepEqual(
    readQuestionAnswerElement(
      attributes({
        'data-question-answer': 'true',
        'data-question': value.question,
        'data-answer': value.answer,
      }),
    ),
    value,
  );
  assert.equal(
    readQuestionAnswerElement(
      attributes({
        'data-question-answer': 'true',
        'data-question': 'x'.repeat(2001),
        'data-answer': '',
      }),
    ),
    false,
  );
});
