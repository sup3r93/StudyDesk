import assert from 'node:assert/strict';
import test from 'node:test';
import {
  EquationError,
  equationFunctions,
  equationLimits,
  equationSymbols,
  equationToSource,
  equationToText,
  parseEquation,
  serializeEquation,
  validateEquation,
} from '../src/equation-model.ts';
import type { EquationErrorCode, EquationExpression } from '../src/equation-model.ts';
const identifier = (value: string): EquationExpression => ({ kind: 'identifier', value });
const number = (value: string): EquationExpression => ({ kind: 'number', value });
function rejected(action: () => unknown, code?: EquationErrorCode): EquationError {
  let captured: EquationError | undefined;
  assert.throws(action, (error) => {
    assert.ok(error instanceof EquationError);
    if (code) assert.equal(error.code, code);
    assert.ok(error.offset === null || (Number.isSafeInteger(error.offset) && error.offset >= 0));
    captured = error;
    return true;
  });
  return captured!;
}
function allFrozen(value: unknown): void {
  if (!value || typeof value !== 'object') return;
  assert.ok(Object.isFrozen(value));
  for (const child of Object.values(value)) allFrozen(child);
}
function nodes(value: EquationExpression): number {
  return (
    1 +
    Object.values(value)
      .filter((child) => child && typeof child === 'object')
      .reduce((count, child) => count + nodes(child as EquationExpression), 0)
  );
}

test('arithmetic, comparison and unary precedence preserve distinct grouped meanings without evaluating', () => {
  assert.deepEqual(parseEquation('a+b*c=4').expression, {
    kind: 'binary',
    operator: '=',
    left: {
      kind: 'binary',
      operator: '+',
      left: identifier('a'),
      right: { kind: 'binary', operator: '*', left: identifier('b'), right: identifier('c') },
    },
    right: number('4'),
  });
  assert.deepEqual(parseEquation('-x^2').expression, {
    kind: 'unary',
    operator: '-',
    operand: { kind: 'script', base: identifier('x'), superscript: number('2') },
  });
  const left = parseEquation('a-b-c').expression;
  assert.equal(left.kind, 'binary');
  if (left.kind === 'binary') assert.equal(left.left.kind, 'binary');
  assert.notDeepEqual(parseEquation('a-b-c').expression, parseEquation('a-(b-c)').expression);
  rejected(() => parseEquation('a<b<c'), 'equation_syntax');
});

test('original whitespace, literal number spelling and both explicit group delimiters reopen exactly', () => {
  const source = ' \t{(a + 02.50)}\r\n';
  const parsed = parseEquation(source);
  assert.equal(parsed.expression.kind, 'group');
  assert.equal(equationToSource(parsed), source);
  assert.ok(serializeEquation(parsed).includes('02.50'));
  const reopened = JSON.parse(serializeEquation(parsed));
  validateEquation(reopened);
  assert.deepEqual(reopened, parsed);
  assert.equal(equationToSource(reopened), source);
});

test('fractions, square roots and two scripts form the declared typed structures and inert text projection', () => {
  const parsed = parseEquation('\\frac{a+b}{\\sqrt{x_1^2}}');
  assert.deepEqual(parsed.expression, {
    kind: 'fraction',
    numerator: { kind: 'binary', operator: '+', left: identifier('a'), right: identifier('b') },
    denominator: {
      kind: 'root',
      radicand: {
        kind: 'script',
        base: identifier('x'),
        subscript: number('1'),
        superscript: number('2'),
      },
    },
  });
  assert.equal(equationToText(parsed), '((a + b))/(sqrt((x)_{1}^{2}))');
  for (const source of ['x^2^3', 'x_1_2', 'x^-2', '\\frac{a}', '\\frac{}{b}', '\\sqrt[3]{x}'])
    rejected(() => parseEquation(source), 'equation_syntax');
  assert.equal(parseEquation('x^{-2}').expression.kind, 'script');
});

test('every Greek and large-operator name has a literal Unicode counterpart while source aliases stay exact', () => {
  assert.equal(Object.keys(equationSymbols).length, 50);
  for (const [name, glyph] of Object.entries(equationSymbols)) {
    const source = '\\' + (name === 'integral' ? 'int' : name);
    const command = parseEquation(source),
      literal = parseEquation(glyph);
    assert.deepEqual(command.expression, literal.expression);
    assert.equal(equationToText(command), glyph);
    assert.equal(equationToSource(command), source);
    assert.equal(equationToSource(literal), glyph);
  }
  assert.deepEqual(parseEquation('a≤b').expression, parseEquation('a<=b').expression);
  assert.deepEqual(parseEquation('a×b').expression, parseEquation('a*b').expression);
});

test('summation and integral limits are explicit scripts, not executable binders or implicit multiplication', () => {
  const sum = parseEquation('\\sum_{i=1}^{n}*\\frac{1}{i}');
  const integral = parseEquation('\\int_0^1*x^2');
  assert.ok(equationToText(sum).includes('∑'));
  assert.ok(equationToText(sum).includes('(i = 1)'));
  assert.ok(equationToText(integral).includes('∫'));
  rejected(() => parseEquation('\\int_0^1 x'), 'equation_syntax');
  rejected(() => parseEquation('2x'), 'equation_syntax');
  rejected(() => parseEquation('(a)(b)'), 'equation_syntax');
});

test('factorial binds before scripts and repeated ungrouped factorial is rejected instead of reinterpreted', () => {
  assert.deepEqual(parseEquation('x^2!').expression, {
    kind: 'script',
    base: identifier('x'),
    superscript: { kind: 'factorial', operand: number('2') },
  });
  const grouped = parseEquation('(x^2)!').expression;
  assert.equal(grouped.kind, 'factorial');
  if (grouped.kind === 'factorial') assert.equal(grouped.operand.kind, 'group');
  const base = parseEquation('x!^2').expression;
  assert.equal(base.kind, 'script');
  if (base.kind === 'script') assert.equal(base.base.kind, 'factorial');
  rejected(() => parseEquation('x!!'), 'equation_syntax');
  assert.equal(parseEquation('(x!)!').expression.kind, 'factorial');
  assert.equal(parseEquation('x!=y').expression.kind, 'binary');
});

test('only the six named functions accept one explicit grouped argument, including a Taylor example', () => {
  for (const name of equationFunctions) {
    assert.deepEqual(parseEquation(`${name}(x)`).expression, {
      kind: 'call',
      name,
      argument: identifier('x'),
    });
    assert.deepEqual(
      parseEquation(`\\${name}{x}`).expression,
      parseEquation(`${name}(x)`).expression,
    );
    assert.equal(equationToText(parseEquation(`${name}(x)`)), `${name}(x)`);
  }
  const taylor = parseEquation('sin(x)=x-\\frac{x^3}{3!}+\\frac{x^5}{5!}');
  validateEquation(JSON.parse(serializeEquation(taylor)));
  assert.ok(equationToText(taylor).includes('(3)!'));
  for (const source of ['sin()', 'sin(a,b)', 'sin x', 'f(x)', 'eval(x)', '\\unknown{x}'])
    rejected(() => parseEquation(source), 'equation_syntax');
});

test('deterministic JSON ordering does not freeze or rewrite untrusted input and parsed snapshots are deeply immutable', () => {
  const parsed = parseEquation('x_1^2+sin(α)');
  allFrozen(parsed);
  const input = JSON.parse(serializeEquation(parsed));
  const reordered = {
    expression: input.expression,
    source: input.source,
    formatVersion: input.formatVersion,
  };
  const before = JSON.stringify(reordered);
  validateEquation(reordered);
  assert.equal(Object.isFrozen(reordered), false);
  assert.equal(Object.isFrozen(reordered.expression), false);
  assert.equal(JSON.stringify(reordered), before);
  assert.equal(serializeEquation(reordered), serializeEquation(parsed));
});

test('untrusted future fields, unsupported variants and malformed scalar attributes reject explicitly', () => {
  const basic = parseEquation('x');
  for (const value of [
    null,
    [],
    { ...basic, formatVersion: 2 },
    { ...basic, html: '<b>x</b>' },
    { ...basic, expression: { kind: 'future', value: 'x' } },
    { ...basic, expression: { kind: 'identifier', value: 'x', onclick: 'alert(1)' } },
    { ...basic, expression: { kind: 'number', value: 'NaN' } },
    { ...basic, expression: { kind: 'symbol', name: 'url' } },
    {
      ...basic,
      expression: { kind: 'binary', operator: '**', left: identifier('x'), right: number('2') },
    },
    { ...basic, expression: { kind: 'call', name: 'eval', argument: identifier('x') } },
    { ...basic, expression: { kind: 'script', base: identifier('x') } },
    { ...basic, expression: { kind: 'script', base: identifier('x'), superscript: null } },
  ])
    rejected(() => validateEquation(value), 'equation_ast_invalid');
});

test('a well-shaped AST must still match its preserved source, including literal spelling and grouping', () => {
  const parsed = parseEquation('a+02.0');
  rejected(() => validateEquation({ ...parsed, source: 'a+2.0' }), 'equation_source_mismatch');
  rejected(() => validateEquation({ ...parsed, source: '(a+02.0)' }), 'equation_source_mismatch');
  rejected(
    () =>
      validateEquation({
        ...parsed,
        expression: { kind: 'binary', operator: '-', left: identifier('a'), right: number('02.0') },
      }),
    'equation_source_mismatch',
  );
  validateEquation({ ...parsed, source: ' \na + 02.0\t' });
});

test('markup, URLs and active-command payloads fail without echoing or executing their source', () => {
  for (const source of [
    '<script>alert(1)</script>',
    '<img src=x onerror=alert(1)>',
    '\\href{https://example.invalid}{x}',
    '\\input{file}',
    'javascript:alert(1)',
    'window.alert(1)',
    'x=`payload`',
    'x="<iframe>"',
  ]) {
    const error = rejected(() => parseEquation(source), 'equation_syntax');
    assert.equal(error.message.includes(source), false);
    assert.equal(error.message.includes('example.invalid'), false);
  }
  assert.equal(equationToText(parseEquation('a<script')), '(a < script)');
});

test('isolated surrogates reject while supported Greek scalar input stays exact and unsupported scalars are not replaced', () => {
  for (const source of ['\ud800', '\udc00', 'a+\ud800x', '\ud800\ud800'])
    rejected(() => parseEquation(source), 'equation_source_invalid');
  assert.equal(equationToSource(parseEquation('α+Ω')), 'α+Ω');
  for (const source of ['😀', 'a\u00a0+b', 'é', 'a\u0301'])
    rejected(() => parseEquation(source), 'equation_syntax');
});

test('source bounds are UTF8 bytes, preserve exact whitespace at the boundary, and reject larger source before parsing', () => {
  const ascii = 'a' + ' '.repeat(equationLimits.maximumSourceBytes - 1);
  assert.equal(equationToSource(parseEquation(ascii)), ascii);
  rejected(() => parseEquation(ascii + ' '), 'equation_limit');
  const greek = 'α' + ' '.repeat(equationLimits.maximumSourceBytes - 2);
  assert.equal(Buffer.byteLength(greek, 'utf8'), 2048);
  assert.equal(equationToSource(parseEquation(greek)), greek);
  rejected(() => parseEquation(greek + ' '), 'equation_limit');
  rejected(() => parseEquation(123 as unknown as string), 'equation_source_invalid');
});

test('AST depth and parser nesting are bounded for explicit groups, signs and function roots', () => {
  for (const wrap of [
    (value: string) => `(${value})`,
    (value: string) => '-' + value,
    (value: string) => `\\sqrt{${value}}`,
  ]) {
    let source = 'x';
    for (let index = 0; index < 11; index++) source = wrap(source);
    validateEquation(parseEquation(source));
    rejected(() => parseEquation(wrap(source)), 'equation_limit');
  }
});

test('the exact node boundary accepts 256 tree nodes and rejects 257 without large source or recursive overflow', () => {
  const fractionTree = (depth: number): string =>
    depth === 0 ? '1' : `\\frac{${fractionTree(depth - 1)}}{${fractionTree(depth - 1)}}`;
  const balanced = fractionTree(7);
  const parsed = parseEquation(`\\sqrt{${balanced}}`);
  assert.equal(nodes(parsed.expression), 256);
  assert.ok(Buffer.byteLength(parsed.source, 'utf8') <= 2048);
  validateEquation(JSON.parse(serializeEquation(parsed)));
  assert.ok(Buffer.byteLength(equationToText(parsed), 'utf8') <= equationLimits.maximumTextBytes);
  rejected(() => parseEquation(`\\sqrt{${parsed.source}}`), 'equation_limit');
  rejected(
    () =>
      validateEquation({ ...parsed, expression: { kind: 'root', radicand: parsed.expression } }),
    'equation_limit',
  );
});

test('cyclic, array and overly deep supplied AST graphs reject without modifying the caller graph', () => {
  const cyclic: Record<string, unknown> = { kind: 'group', delimiter: 'parentheses' };
  cyclic.expression = cyclic;
  rejected(
    () => validateEquation({ formatVersion: 1, source: 'x', expression: cyclic }),
    'equation_ast_invalid',
  );
  assert.equal(cyclic.expression, cyclic);
  rejected(
    () => validateEquation({ formatVersion: 1, source: 'x', expression: [] }),
    'equation_ast_invalid',
  );
  let expression: EquationExpression = identifier('x');
  for (let index = 0; index < 12; index++) expression = { kind: 'root', radicand: expression };
  rejected(() => validateEquation({ formatVersion: 1, source: 'x', expression }), 'equation_limit');
});

test('identifier and number spellings have independent bounds and symbolic domain errors are not evaluated', () => {
  validateEquation(parseEquation('a'.repeat(32)));
  rejected(() => parseEquation('a'.repeat(33)), 'equation_limit');
  validateEquation(parseEquation('1'.repeat(64)));
  rejected(() => parseEquation('1'.repeat(65)), 'equation_limit');
  for (const source of ['1.', '.5', '1e-3'])
    rejected(() => parseEquation(source), 'equation_syntax');
  assert.equal(equationToSource(parseEquation('000.50')), '000.50');
  assert.equal(equationToText(parseEquation('\\frac{1}{0}')), '(1)/(0)');
  assert.equal(equationToText(parseEquation('\\sqrt{-1}')), 'sqrt((-1))');
});
