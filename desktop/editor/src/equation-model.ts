/** This standalone model is not a document node or a renderer and evaluates no mathematical expression. */
export const equationLimits = Object.freeze({
  maximumSourceBytes: 2048,
  maximumNodes: 256,
  maximumDepth: 12,
  maximumIdentifierLength: 32,
  maximumNumberLength: 64,
  maximumSerializedBytes: 32768,
  maximumTextBytes: 16384,
});
export const equationSymbols = Object.freeze({
  alpha: 'α',
  beta: 'β',
  gamma: 'γ',
  delta: 'δ',
  epsilon: 'ε',
  zeta: 'ζ',
  eta: 'η',
  theta: 'θ',
  iota: 'ι',
  kappa: 'κ',
  lambda: 'λ',
  mu: 'μ',
  nu: 'ν',
  xi: 'ξ',
  omicron: 'ο',
  pi: 'π',
  rho: 'ρ',
  sigma: 'σ',
  tau: 'τ',
  upsilon: 'υ',
  phi: 'φ',
  chi: 'χ',
  psi: 'ψ',
  omega: 'ω',
  Alpha: 'Α',
  Beta: 'Β',
  Gamma: 'Γ',
  Delta: 'Δ',
  Epsilon: 'Ε',
  Zeta: 'Ζ',
  Eta: 'Η',
  Theta: 'Θ',
  Iota: 'Ι',
  Kappa: 'Κ',
  Lambda: 'Λ',
  Mu: 'Μ',
  Nu: 'Ν',
  Xi: 'Ξ',
  Omicron: 'Ο',
  Pi: 'Π',
  Rho: 'Ρ',
  Sigma: 'Σ',
  Tau: 'Τ',
  Upsilon: 'Υ',
  Phi: 'Φ',
  Chi: 'Χ',
  Psi: 'Ψ',
  Omega: 'Ω',
  sum: '∑',
  integral: '∫',
});
export const equationFunctions = Object.freeze(['sin', 'cos', 'tan', 'log', 'ln', 'exp'] as const);
export type EquationSymbol = keyof typeof equationSymbols;
export type EquationFunction = (typeof equationFunctions)[number];
export type EquationOperator = '+' | '-' | '*' | '/' | '=' | '!=' | '<' | '<=' | '>' | '>=';
export type EquationExpression =
  | Readonly<{ kind: 'number'; value: string }>
  | Readonly<{ kind: 'identifier'; value: string }>
  | Readonly<{ kind: 'symbol'; name: EquationSymbol }>
  | Readonly<{ kind: 'unary'; operator: '+' | '-'; operand: EquationExpression }>
  | Readonly<{
      kind: 'binary';
      operator: EquationOperator;
      left: EquationExpression;
      right: EquationExpression;
    }>
  | Readonly<{ kind: 'group'; delimiter: 'parentheses' | 'braces'; expression: EquationExpression }>
  | Readonly<{ kind: 'fraction'; numerator: EquationExpression; denominator: EquationExpression }>
  | Readonly<{ kind: 'root'; radicand: EquationExpression }>
  | Readonly<{
      kind: 'script';
      base: EquationExpression;
      subscript?: EquationExpression;
      superscript?: EquationExpression;
    }>
  | Readonly<{ kind: 'factorial'; operand: EquationExpression }>
  | Readonly<{ kind: 'call'; name: EquationFunction; argument: EquationExpression }>;
export interface Equation {
  readonly formatVersion: 1;
  readonly source: string;
  readonly expression: EquationExpression;
}
export type EquationErrorCode =
  | 'equation_source_invalid'
  | 'equation_syntax'
  | 'equation_limit'
  | 'equation_ast_invalid'
  | 'equation_source_mismatch';

/** Offsets count UTF-16 code units in the preserved source, matching browser text-input selections. */
export class EquationError extends Error {
  readonly code: EquationErrorCode;
  readonly offset: number | null;
  constructor(code: EquationErrorCode, offset: number | null = null) {
    super(
      {
        equation_source_invalid: 'Invalid equation source.',
        equation_syntax: 'Unsupported equation syntax.',
        equation_limit: 'The equation exceeds a resource limit.',
        equation_ast_invalid: 'Invalid equation structure.',
        equation_source_mismatch: 'The equation structure does not match its source.',
      }[code],
    );
    this.name = 'EquationError';
    this.code = code;
    this.offset = offset;
  }
}
const operators: readonly string[] = ['+', '-', '*', '/', '=', '!=', '<', '<=', '>', '>='];
const comparisons = ['=', '!=', '<', '<=', '>', '>='];
const characterSymbols = new Map<string, EquationSymbol>(
  Object.entries(equationSymbols).map(([name, glyph]) => [glyph, name as EquationSymbol]),
);
const operatorAliases: Readonly<Record<string, string>> = {
  '−': '-',
  '×': '*',
  '·': '*',
  '÷': '/',
  '≠': '!=',
  '≤': '<=',
  '≥': '>=',
};

/** Parse the declared small language; preserve all source spelling and whitespace without silently repairing it. */
export function parseEquation(source: string): Equation {
  sourceCheck(source);
  return Object.freeze({ formatVersion: 1, source, expression: new Parser(source).parse() });
}

/** Validate an untrusted JSON tree and its exact relationship with the original source without mutating either. */
export function validateEquation(value: unknown): asserts value is Equation {
  readEquation(value);
}

/** Serialize known fields in a deterministic order, retaining the original editing source verbatim. */
export function serializeEquation(value: unknown): string {
  return bounded(JSON.stringify(readEquation(value)), equationLimits.maximumSerializedBytes);
}
export function equationToSource(value: unknown): string {
  return readEquation(value).source;
}

/** Return an unambiguous inert search/export projection, never HTML, MathML or executable code. */
export function equationToText(value: unknown): string {
  return bounded(textOf(readEquation(value).expression), equationLimits.maximumTextBytes);
}

function sourceCheck(value: unknown): asserts value is string {
  if (typeof value !== 'string') throw new EquationError('equation_source_invalid');
  if (value.length > equationLimits.maximumSourceBytes) throw new EquationError('equation_limit');
  for (let index = 0; index < value.length; index++) {
    const code = value.charCodeAt(index);
    if (code >= 0xd800 && code <= 0xdbff) {
      const next = value.charCodeAt(++index);
      if (!(next >= 0xdc00 && next <= 0xdfff))
        throw new EquationError('equation_source_invalid', index - 1);
    } else if (code >= 0xdc00 && code <= 0xdfff)
      throw new EquationError('equation_source_invalid', index);
  }
  if (new TextEncoder().encode(value).length > equationLimits.maximumSourceBytes)
    throw new EquationError('equation_limit');
}
function bounded(value: string, maximum: number): string {
  if (new TextEncoder().encode(value).length > maximum) throw new EquationError('equation_limit');
  return value;
}
function record(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === 'object' && !Array.isArray(value);
}
function fields(
  value: unknown,
  required: readonly string[],
  optional: readonly string[] = [],
): asserts value is Record<string, unknown> {
  if (
    !record(value) ||
    required.some((key) => !Object.hasOwn(value, key)) ||
    Object.keys(value).some((key) => !required.includes(key) && !optional.includes(key))
  )
    throw new EquationError('equation_ast_invalid');
}
function literal(value: unknown, expression: RegExp, maximum: number): value is string {
  return (
    typeof value === 'string' && value.length <= maximum && expression.exec(value)?.[0] === value
  );
}

function readEquation(value: unknown): Equation {
  fields(value, ['formatVersion', 'source', 'expression']);
  if (value.formatVersion !== 1) throw new EquationError('equation_ast_invalid');
  sourceCheck(value.source);
  let count = 0;
  const ancestors = new Set<object>();
  function visit(raw: unknown, depth: number): EquationExpression {
    if (depth > equationLimits.maximumDepth || ++count > equationLimits.maximumNodes)
      throw new EquationError('equation_limit');
    if (!record(raw) || ancestors.has(raw)) throw new EquationError('equation_ast_invalid');
    ancestors.add(raw);
    const child = (next: unknown) => visit(next, depth + 1);
    let node: EquationExpression;
    switch (raw.kind) {
      case 'number':
      case 'identifier': {
        fields(raw, ['kind', 'value']);
        if (
          !literal(
            raw.value,
            raw.kind === 'number' ? /^[0-9]+(?:\.[0-9]+)?$/u : /^[A-Za-z][A-Za-z0-9]*$/u,
            raw.kind === 'number'
              ? equationLimits.maximumNumberLength
              : equationLimits.maximumIdentifierLength,
          )
        )
          throw new EquationError('equation_ast_invalid');
        node = { kind: raw.kind, value: raw.value };
        break;
      }
      case 'symbol':
        fields(raw, ['kind', 'name']);
        if (typeof raw.name !== 'string' || !Object.hasOwn(equationSymbols, raw.name))
          throw new EquationError('equation_ast_invalid');
        node = { kind: 'symbol', name: raw.name as EquationSymbol };
        break;
      case 'unary':
        fields(raw, ['kind', 'operator', 'operand']);
        if (raw.operator !== '+' && raw.operator !== '-')
          throw new EquationError('equation_ast_invalid');
        node = { kind: 'unary', operator: raw.operator, operand: child(raw.operand) };
        break;
      case 'binary':
        fields(raw, ['kind', 'operator', 'left', 'right']);
        if (typeof raw.operator !== 'string' || !operators.includes(raw.operator))
          throw new EquationError('equation_ast_invalid');
        node = {
          kind: 'binary',
          operator: raw.operator as EquationOperator,
          left: child(raw.left),
          right: child(raw.right),
        };
        break;
      case 'group':
        fields(raw, ['kind', 'delimiter', 'expression']);
        if (raw.delimiter !== 'parentheses' && raw.delimiter !== 'braces')
          throw new EquationError('equation_ast_invalid');
        node = { kind: 'group', delimiter: raw.delimiter, expression: child(raw.expression) };
        break;
      case 'fraction':
        fields(raw, ['kind', 'numerator', 'denominator']);
        node = {
          kind: 'fraction',
          numerator: child(raw.numerator),
          denominator: child(raw.denominator),
        };
        break;
      case 'root':
        fields(raw, ['kind', 'radicand']);
        node = { kind: 'root', radicand: child(raw.radicand) };
        break;
      case 'script': {
        fields(raw, ['kind', 'base'], ['subscript', 'superscript']);
        if (!Object.hasOwn(raw, 'subscript') && !Object.hasOwn(raw, 'superscript'))
          throw new EquationError('equation_ast_invalid');
        node = {
          kind: 'script',
          base: child(raw.base),
          ...(Object.hasOwn(raw, 'subscript') ? { subscript: child(raw.subscript) } : {}),
          ...(Object.hasOwn(raw, 'superscript') ? { superscript: child(raw.superscript) } : {}),
        };
        break;
      }
      case 'factorial':
        fields(raw, ['kind', 'operand']);
        node = { kind: 'factorial', operand: child(raw.operand) };
        break;
      case 'call':
        fields(raw, ['kind', 'name', 'argument']);
        if (!equationFunctions.includes(raw.name as EquationFunction))
          throw new EquationError('equation_ast_invalid');
        node = { kind: 'call', name: raw.name as EquationFunction, argument: child(raw.argument) };
        break;
      default:
        throw new EquationError('equation_ast_invalid');
    }
    ancestors.delete(raw);
    return Object.freeze(node);
  }
  const expression = visit(value.expression, 1);
  const parsed = new Parser(value.source).parse();
  if (JSON.stringify(parsed) !== JSON.stringify(expression))
    throw new EquationError('equation_source_mismatch');
  return Object.freeze({ formatVersion: 1, source: value.source, expression });
}

type Token = {
  kind: 'number' | 'identifier' | 'symbol' | 'command' | 'operator' | 'punctuation' | 'end';
  value: string;
  offset: number;
};
class Parser {
  private index = 0;
  private token: Token;
  private nodes = 0;
  private nesting = 0;
  private readonly depths = new WeakMap<object, number>();
  private readonly source: string;
  constructor(source: string) {
    this.source = source;
    this.token = this.scan();
  }
  parse(): EquationExpression {
    const expression = this.comparison();
    if (this.token.kind !== 'end') this.fail();
    return expression;
  }
  private current(): string {
    return this.token.value;
  }
  private fail(): never {
    throw new EquationError('equation_syntax', this.token.offset);
  }
  private advance(): Token {
    const previous = this.token;
    this.token = this.scan();
    return previous;
  }
  private make<T extends EquationExpression>(
    node: T,
    children: readonly EquationExpression[] = [],
  ): T {
    const depth = 1 + Math.max(0, ...children.map((child) => this.depths.get(child)!));
    if (++this.nodes > equationLimits.maximumNodes || depth > equationLimits.maximumDepth)
      throw new EquationError('equation_limit', this.token.offset);
    this.depths.set(node, depth);
    return Object.freeze(node);
  }
  private nested(read: () => EquationExpression): EquationExpression {
    if (++this.nesting > equationLimits.maximumDepth)
      throw new EquationError('equation_limit', this.token.offset);
    const result = read();
    this.nesting--;
    return result;
  }
  private comparison(): EquationExpression {
    const left = this.sum();
    if (!comparisons.includes(this.current())) return left;
    const operator = this.advance().value as EquationOperator,
      right = this.sum();
    if (comparisons.includes(this.current())) this.fail();
    return this.make({ kind: 'binary', operator, left, right }, [left, right]);
  }
  private sum(): EquationExpression {
    let left = this.product();
    while (this.current() === '+' || this.current() === '-') {
      const operator = this.advance().value as '+' | '-',
        right = this.product();
      left = this.make({ kind: 'binary', operator, left, right }, [left, right]);
    }
    return left;
  }
  private product(): EquationExpression {
    let left = this.unary();
    while (this.current() === '*' || this.current() === '/') {
      const operator = this.advance().value as '*' | '/',
        right = this.unary();
      left = this.make({ kind: 'binary', operator, left, right }, [left, right]);
    }
    return left;
  }
  private unary(): EquationExpression {
    if (this.current() !== '+' && this.current() !== '-') return this.script();
    const operator = this.advance().value as '+' | '-',
      operand = this.nested(() => this.unary());
    return this.make({ kind: 'unary', operator, operand }, [operand]);
  }
  private script(): EquationExpression {
    const base = this.factorial();
    let subscript: EquationExpression | undefined, superscript: EquationExpression | undefined;
    while (this.current() === '^' || this.current() === '_') {
      const operator = this.advance().value;
      if ((operator === '^' && superscript) || (operator === '_' && subscript)) this.fail();
      const argument = this.current() === '{' ? this.argument() : this.factorial();
      if (operator === '^') superscript = argument;
      else subscript = argument;
    }
    if (!subscript && !superscript) return base;
    return this.make(
      {
        kind: 'script',
        base,
        ...(subscript ? { subscript } : {}),
        ...(superscript ? { superscript } : {}),
      },
      [base, ...(subscript ? [subscript] : []), ...(superscript ? [superscript] : [])],
    );
  }
  private factorial(): EquationExpression {
    const operand = this.primary();
    if (this.current() !== '!') return operand;
    this.advance();
    if (this.current() === '!') this.fail();
    return this.make({ kind: 'factorial', operand }, [operand]);
  }
  private argument(): EquationExpression {
    if (this.current() !== '{') this.fail();
    this.advance();
    const result = this.nested(() => this.comparison());
    if (this.current() !== '}') this.fail();
    this.advance();
    return result;
  }
  private primary(): EquationExpression {
    const token = this.advance();
    if (token.kind === 'number') return this.make({ kind: 'number', value: token.value });
    if (token.kind === 'symbol')
      return this.make({ kind: 'symbol', name: token.value as EquationSymbol });
    if (
      (token.kind === 'identifier' || token.kind === 'command') &&
      equationFunctions.includes(token.value as EquationFunction)
    ) {
      let argument: EquationExpression;
      if (this.current() === '{') argument = this.argument();
      else {
        if (this.current() !== '(') this.fail();
        this.advance();
        argument = this.nested(() => this.comparison());
        if (this.current() !== ')') this.fail();
        this.advance();
      }
      return this.make({ kind: 'call', name: token.value as EquationFunction, argument }, [
        argument,
      ]);
    }
    if (token.kind === 'identifier') return this.make({ kind: 'identifier', value: token.value });
    if (token.kind === 'command') {
      if (token.value === 'frac') {
        const numerator = this.argument(),
          denominator = this.argument();
        return this.make({ kind: 'fraction', numerator, denominator }, [numerator, denominator]);
      }
      if (token.value === 'sqrt') {
        const radicand = this.argument();
        return this.make({ kind: 'root', radicand }, [radicand]);
      }
      throw new EquationError('equation_syntax', token.offset);
    }
    if (token.value === '(' || token.value === '{') {
      const expression = this.nested(() => this.comparison());
      if (this.current() !== (token.value === '(' ? ')' : '}')) this.fail();
      this.advance();
      return this.make(
        { kind: 'group', delimiter: token.value === '(' ? 'parentheses' : 'braces', expression },
        [expression],
      );
    }
    throw new EquationError('equation_syntax', token.offset);
  }
  private scan(): Token {
    while (/[ \t\r\n]/u.test(this.source[this.index] ?? '') && this.index < this.source.length)
      this.index++;
    const offset = this.index;
    if (offset >= this.source.length) return { kind: 'end', value: '', offset };
    const character = this.source[this.index++]!;
    if (/[0-9]/u.test(character)) {
      while (/[0-9]/u.test(this.source[this.index] ?? '')) this.index++;
      if (this.source[this.index] === '.') {
        this.index++;
        if (!/[0-9]/u.test(this.source[this.index] ?? ''))
          throw new EquationError('equation_syntax', this.index);
        while (/[0-9]/u.test(this.source[this.index] ?? '')) this.index++;
      }
      const value = this.source.slice(offset, this.index);
      if (value.length > equationLimits.maximumNumberLength)
        throw new EquationError('equation_limit', offset);
      return { kind: 'number', value, offset };
    }
    if (character === '\\' || /[A-Za-z]/u.test(character)) {
      while (
        (character === '\\' ? /[A-Za-z]/u : /[A-Za-z0-9]/u).test(this.source[this.index] ?? '')
      )
        this.index++;
      const value = this.source.slice(offset + (character === '\\' ? 1 : 0), this.index);
      if (value.length > equationLimits.maximumIdentifierLength)
        throw new EquationError('equation_limit', offset);
      if (character !== '\\') return { kind: 'identifier', value, offset };
      const name = value === 'int' ? 'integral' : value;
      if (Object.hasOwn(equationSymbols, name)) return { kind: 'symbol', value: name, offset };
      return { kind: 'command', value, offset };
    }
    const symbol = characterSymbols.get(character);
    if (symbol) return { kind: 'symbol', value: symbol, offset };
    if (Object.hasOwn(operatorAliases, character))
      return { kind: 'operator', value: operatorAliases[character]!, offset };
    if (['!', '<', '>'].includes(character) && this.source[this.index] === '=') {
      this.index++;
      return { kind: 'operator', value: character + '=', offset };
    }
    if ('+-*/=<>'.includes(character)) return { kind: 'operator', value: character, offset };
    if ('(){}^_!'.includes(character)) return { kind: 'punctuation', value: character, offset };
    throw new EquationError('equation_syntax', offset);
  }
}

function textOf(node: EquationExpression): string {
  switch (node.kind) {
    case 'number':
    case 'identifier':
      return node.value;
    case 'symbol':
      return equationSymbols[node.name];
    case 'unary':
      return `(${node.operator}${textOf(node.operand)})`;
    case 'binary':
      return `(${textOf(node.left)} ${node.operator} ${textOf(node.right)})`;
    case 'group':
      return node.delimiter === 'parentheses'
        ? `(${textOf(node.expression)})`
        : `{${textOf(node.expression)}}`;
    case 'fraction':
      return `(${textOf(node.numerator)})/(${textOf(node.denominator)})`;
    case 'root':
      return `sqrt(${textOf(node.radicand)})`;
    case 'script':
      return `(${textOf(node.base)})${node.subscript ? `_{${textOf(node.subscript)}}` : ''}${node.superscript ? `^{${textOf(node.superscript)}}` : ''}`;
    case 'factorial':
      return `(${textOf(node.operand)})!`;
    case 'call':
      return `${node.name}(${textOf(node.argument)})`;
  }
}
