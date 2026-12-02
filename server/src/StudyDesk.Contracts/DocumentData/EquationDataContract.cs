using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace StudyDesk.Contracts;

/// <summary>Pairs the exact editing source with its inert, independently checked expression tree.</summary>
public sealed record EquationData(int FormatVersion, string Source, EquationExpression Expression);
/// <summary>Base of the closed expression grammar; no expression is evaluated.</summary>
public abstract record EquationExpression
{
    private protected EquationExpression() { }
}
/// <summary>An unsigned decimal spelling, retained without numerical conversion.</summary>
public sealed record EquationNumber(string Value) : EquationExpression;
/// <summary>An ASCII identifier.</summary>
public sealed record EquationIdentifier(string Value) : EquationExpression;
/// <summary>A whitelisted symbolic name.</summary>
public sealed record EquationSymbol(string Name) : EquationExpression;
/// <summary>A unary sign.</summary>
public sealed record EquationUnary(string Operator, EquationExpression Operand) : EquationExpression;
/// <summary>An explicit binary operation.</summary>
public sealed record EquationBinary(string Operator, EquationExpression Left, EquationExpression Right) : EquationExpression;
/// <summary>An explicit source group.</summary>
public sealed record EquationGroup(string Delimiter, EquationExpression Expression) : EquationExpression;
/// <summary>A symbolic fraction, including a potentially zero denominator.</summary>
public sealed record EquationFraction(EquationExpression Numerator, EquationExpression Denominator) : EquationExpression;
/// <summary>A symbolic square root.</summary>
public sealed record EquationRoot(EquationExpression Radicand) : EquationExpression;
/// <summary>A base with one or both scripts.</summary>
public sealed record EquationScript(EquationExpression Base, EquationExpression? Subscript, EquationExpression? Superscript) : EquationExpression;
/// <summary>A single factorial suffix.</summary>
public sealed record EquationFactorial(EquationExpression Operand) : EquationExpression;
/// <summary>A whitelisted symbolic function call.</summary>
public sealed record EquationCall(string Name, EquationExpression Argument) : EquationExpression;

/// <summary>Standalone future-object codec. It registers no document node, capability, renderer or executable language.</summary>
public static class EquationDataContract
{
    /// <summary>Maximum UTF-8 bytes in the exact source.</summary>
    public const int MaximumSourceBytes = 2048;
    /// <summary>Maximum tree occurrences.</summary>
    public const int MaximumNodes = 256;
    /// <summary>Maximum tree depth, counting a leaf as one.</summary>
    public const int MaximumDepth = 12;
    /// <summary>Maximum UTF-8 bytes in deterministic serialized data.</summary>
    public const int MaximumSerializedBytes = 32768;
    /// <summary>Maximum UTF-8 bytes in the plain-text projection.</summary>
    public const int MaximumTextBytes = 16384;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Dictionary<string, string> Symbols = new(StringComparer.Ordinal)
    {
        ["alpha"] = "α",
        ["beta"] = "β",
        ["gamma"] = "γ",
        ["delta"] = "δ",
        ["epsilon"] = "ε",
        ["zeta"] = "ζ",
        ["eta"] = "η",
        ["theta"] = "θ",
        ["iota"] = "ι",
        ["kappa"] = "κ",
        ["lambda"] = "λ",
        ["mu"] = "μ",
        ["nu"] = "ν",
        ["xi"] = "ξ",
        ["omicron"] = "ο",
        ["pi"] = "π",
        ["rho"] = "ρ",
        ["sigma"] = "σ",
        ["tau"] = "τ",
        ["upsilon"] = "υ",
        ["phi"] = "φ",
        ["chi"] = "χ",
        ["psi"] = "ψ",
        ["omega"] = "ω",
        ["Alpha"] = "Α",
        ["Beta"] = "Β",
        ["Gamma"] = "Γ",
        ["Delta"] = "Δ",
        ["Epsilon"] = "Ε",
        ["Zeta"] = "Ζ",
        ["Eta"] = "Η",
        ["Theta"] = "Θ",
        ["Iota"] = "Ι",
        ["Kappa"] = "Κ",
        ["Lambda"] = "Λ",
        ["Mu"] = "Μ",
        ["Nu"] = "Ν",
        ["Xi"] = "Ξ",
        ["Omicron"] = "Ο",
        ["Pi"] = "Π",
        ["Rho"] = "Ρ",
        ["Sigma"] = "Σ",
        ["Tau"] = "Τ",
        ["Upsilon"] = "Υ",
        ["Phi"] = "Φ",
        ["Chi"] = "Χ",
        ["Psi"] = "Ψ",
        ["Omega"] = "Ω",
        ["sum"] = "∑",
        ["integral"] = "∫",
    };

    /// <summary>Parses only the closed symbolic grammar, preserving the original source verbatim.</summary>
    public static EquationData Parse(string source)
    {
        SourceCheck(source);
        return new EquationData(1, source, new Parser(source).Parse());
    }

    /// <summary>Reads bounded raw JSON and rejects duplicate or differently cased fields.</summary>
    public static EquationData Read(string json)
    {
        CheckBytes(json, MaximumSerializedBytes);
        try
        {
            using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
            return Read(document.RootElement);
        }
        catch (JsonException) { throw Invalid(); }
    }

    /// <summary>Reads an already materialized JSON envelope and checks source/tree consistency without normalizing the source.</summary>
    public static EquationData Read(JsonElement value)
    {
        try
        {
            Fields(value, "formatVersion|source|expression");
            JsonElement version = value.GetProperty("formatVersion");
            if (version.ValueKind != JsonValueKind.Number || !version.TryGetDouble(out double number) || number != 1) { throw Invalid(); }
            string source = Text(value.GetProperty("source"));
            SourceCheck(source);
            int count = 0;
            EquationExpression expression = ReadNode(value.GetProperty("expression"), 1, ref count);
            if (expression != new Parser(source).Parse()) { throw Invalid(); }
            return new EquationData(1, source, expression);
        }
        catch (InvalidOperationException) { throw Invalid(); }
    }

    /// <summary>Checks an untrusted JSON envelope without changing it.</summary>
    public static void Validate(JsonElement value) => _ = Read(value);

    /// <summary>Serializes known fields deterministically; the mathematical source is never reconstructed from the tree.</summary>
    public static string Serialize(EquationData value)
    {
        if (value is null || value.FormatVersion != 1) { throw Invalid(); }
        SourceCheck(value.Source);
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", value.FormatVersion);
            writer.WriteString("source", value.Source);
            writer.WritePropertyName("expression");
            int count = 0;
            WriteNode(writer, value.Expression, 1, ref count);
            writer.WriteEndObject();
        }
        if (stream.Length > MaximumSerializedBytes) { throw Invalid(); }
        string json = Utf8.GetString(stream.ToArray());
        _ = Read(json);
        return json;
    }

    /// <summary>Returns the exact source of a validated typed value.</summary>
    public static string ToSource(EquationData value) => Read(Serialize(value)).Source;

    /// <summary>Produces unambiguous literal text, never HTML, MathML or executable code.</summary>
    public static string ToText(EquationData value)
    {
        string result = TextOf(Read(Serialize(value)).Expression);
        CheckBytes(result, MaximumTextBytes);
        return result;
    }

    private static EquationExpression ReadNode(JsonElement value, int depth, ref int count)
    {
        if (depth > MaximumDepth || ++count > MaximumNodes || value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("kind", out JsonElement kind)) { throw Invalid(); }
        switch (Text(kind))
        {
            case "number":
            case "identifier":
                Fields(value, "kind|value");
                string literal = Text(value.GetProperty("value"));
                if (Text(kind) == "number")
                {
                    if (literal.Length is < 1 or > 64 || !NumberLiteral(literal)) { throw Invalid(); }
                    return new EquationNumber(literal);
                }
                if (literal.Length is < 1 or > 32 || !Letter(literal[0]) || !literal.All(c => Letter(c) || Digit(c))) { throw Invalid(); }
                return new EquationIdentifier(literal);
            case "symbol":
                Fields(value, "kind|name");
                string symbol = Text(value.GetProperty("name"));
                if (!Symbols.ContainsKey(symbol)) { throw Invalid(); }
                return new EquationSymbol(symbol);
            case "unary":
                Fields(value, "kind|operator|operand");
                string sign = Text(value.GetProperty("operator"));
                if (sign is not ("+" or "-")) { throw Invalid(); }
                return new EquationUnary(sign, ReadNode(value.GetProperty("operand"), depth + 1, ref count));
            case "binary":
                Fields(value, "kind|operator|left|right");
                string op = Text(value.GetProperty("operator"));
                if (op is not ("+" or "-" or "*" or "/" or "=" or "!=" or "<" or "<=" or ">" or ">=")) { throw Invalid(); }
                return new EquationBinary(op, ReadNode(value.GetProperty("left"), depth + 1, ref count), ReadNode(value.GetProperty("right"), depth + 1, ref count));
            case "group":
                Fields(value, "kind|delimiter|expression");
                string delimiter = Text(value.GetProperty("delimiter"));
                if (delimiter is not ("parentheses" or "braces")) { throw Invalid(); }
                return new EquationGroup(delimiter, ReadNode(value.GetProperty("expression"), depth + 1, ref count));
            case "fraction":
                Fields(value, "kind|numerator|denominator");
                return new EquationFraction(ReadNode(value.GetProperty("numerator"), depth + 1, ref count), ReadNode(value.GetProperty("denominator"), depth + 1, ref count));
            case "root":
                Fields(value, "kind|radicand");
                return new EquationRoot(ReadNode(value.GetProperty("radicand"), depth + 1, ref count));
            case "script":
                Fields(value, "kind|base", "subscript|superscript");
                bool sub = value.TryGetProperty("subscript", out JsonElement subscript), sup = value.TryGetProperty("superscript", out JsonElement superscript);
                if (!sub && !sup) { throw Invalid(); }
                return new EquationScript(ReadNode(value.GetProperty("base"), depth + 1, ref count), sub ? ReadNode(subscript, depth + 1, ref count) : null, sup ? ReadNode(superscript, depth + 1, ref count) : null);
            case "factorial":
                Fields(value, "kind|operand");
                return new EquationFactorial(ReadNode(value.GetProperty("operand"), depth + 1, ref count));
            case "call":
                Fields(value, "kind|name|argument");
                string function = Text(value.GetProperty("name"));
                if (!Function(function)) { throw Invalid(); }
                return new EquationCall(function, ReadNode(value.GetProperty("argument"), depth + 1, ref count));
            default: throw Invalid();
        }
    }

    private static void WriteNode(Utf8JsonWriter writer, EquationExpression value, int depth, ref int count)
    {
        if (value is null || depth > MaximumDepth || ++count > MaximumNodes) { throw Invalid(); }
        writer.WriteStartObject();
        switch (value)
        {
            case EquationNumber node: CheckBytes(node.Value, 64); writer.WriteString("kind", "number"); writer.WriteString("value", node.Value); break;
            case EquationIdentifier node: CheckBytes(node.Value, 32); writer.WriteString("kind", "identifier"); writer.WriteString("value", node.Value); break;
            case EquationSymbol node: CheckBytes(node.Name, 32); writer.WriteString("kind", "symbol"); writer.WriteString("name", node.Name); break;
            case EquationUnary node:
                CheckBytes(node.Operator, 1); writer.WriteString("kind", "unary"); writer.WriteString("operator", node.Operator);
                writer.WritePropertyName("operand"); WriteNode(writer, node.Operand, depth + 1, ref count); break;
            case EquationBinary node:
                CheckBytes(node.Operator, 2); writer.WriteString("kind", "binary"); writer.WriteString("operator", node.Operator);
                writer.WritePropertyName("left"); WriteNode(writer, node.Left, depth + 1, ref count);
                writer.WritePropertyName("right"); WriteNode(writer, node.Right, depth + 1, ref count); break;
            case EquationGroup node:
                CheckBytes(node.Delimiter, 11); writer.WriteString("kind", "group"); writer.WriteString("delimiter", node.Delimiter);
                writer.WritePropertyName("expression"); WriteNode(writer, node.Expression, depth + 1, ref count); break;
            case EquationFraction node:
                writer.WriteString("kind", "fraction");
                writer.WritePropertyName("numerator"); WriteNode(writer, node.Numerator, depth + 1, ref count);
                writer.WritePropertyName("denominator"); WriteNode(writer, node.Denominator, depth + 1, ref count); break;
            case EquationRoot node:
                writer.WriteString("kind", "root"); writer.WritePropertyName("radicand"); WriteNode(writer, node.Radicand, depth + 1, ref count); break;
            case EquationScript node:
                writer.WriteString("kind", "script"); writer.WritePropertyName("base"); WriteNode(writer, node.Base, depth + 1, ref count);
                if (node.Subscript is not null) { writer.WritePropertyName("subscript"); WriteNode(writer, node.Subscript, depth + 1, ref count); }
                if (node.Superscript is not null) { writer.WritePropertyName("superscript"); WriteNode(writer, node.Superscript, depth + 1, ref count); }
                break;
            case EquationFactorial node:
                writer.WriteString("kind", "factorial"); writer.WritePropertyName("operand"); WriteNode(writer, node.Operand, depth + 1, ref count); break;
            case EquationCall node:
                CheckBytes(node.Name, 3); writer.WriteString("kind", "call"); writer.WriteString("name", node.Name); writer.WritePropertyName("argument"); WriteNode(writer, node.Argument, depth + 1, ref count); break;
            default: throw Invalid();
        }
        writer.WriteEndObject();
    }

    private static string TextOf(EquationExpression value) => value switch
    {
        EquationNumber n => n.Value,
        EquationIdentifier n => n.Value,
        EquationSymbol n => Symbols[n.Name],
        EquationUnary n => "(" + n.Operator + TextOf(n.Operand) + ")",
        EquationBinary n => "(" + TextOf(n.Left) + " " + n.Operator + " " + TextOf(n.Right) + ")",
        EquationGroup n => n.Delimiter == "parentheses" ? "(" + TextOf(n.Expression) + ")" : "{" + TextOf(n.Expression) + "}",
        EquationFraction n => "(" + TextOf(n.Numerator) + ")/(" + TextOf(n.Denominator) + ")",
        EquationRoot n => "sqrt(" + TextOf(n.Radicand) + ")",
        EquationScript n => "(" + TextOf(n.Base) + ")" + (n.Subscript is null ? "" : "_{" + TextOf(n.Subscript) + "}") + (n.Superscript is null ? "" : "^{" + TextOf(n.Superscript) + "}"),
        EquationFactorial n => "(" + TextOf(n.Operand) + ")!",
        EquationCall n => n.Name + "(" + TextOf(n.Argument) + ")",
        _ => throw Invalid(),
    };
    private static void Fields(JsonElement value, string required, string optional = "")
    {
        if (value.ValueKind != JsonValueKind.Object) { throw Invalid(); }
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (property.Name.Length == 0 || property.Name.Contains('|') || !names.Add(property.Name) || !("|" + required + "|" + optional + "|").Contains("|" + property.Name + "|", StringComparison.Ordinal)) { throw Invalid(); }
        }
        foreach (string name in required.Split('|')) { if (!names.Contains(name)) { throw Invalid(); } }
    }
    private static string Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Invalid();
    private static void SourceCheck(string source) => CheckBytes(source, MaximumSourceBytes);
    private static void CheckBytes(string value, int maximum)
    {
        if (value is null || value.Length > maximum) { throw Invalid(); }
        try { if (Utf8.GetByteCount(value) > maximum) { throw Invalid(); } }
        catch (EncoderFallbackException) { throw Invalid(); }
    }
    private static bool Digit(char c) => c is >= '0' and <= '9';
    private static bool Letter(char c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
    private static bool NumberLiteral(string value)
    {
        int dot = value.IndexOf('.', StringComparison.Ordinal);
        return dot == -1 ? value.All(Digit) : dot > 0 && dot < value.Length - 1 && value.AsSpan(0, dot).IndexOfAnyExceptInRange('0', '9') < 0 && value.AsSpan(dot + 1).IndexOfAnyExceptInRange('0', '9') < 0;
    }
    private static bool Function(string value) => value is "sin" or "cos" or "tan" or "log" or "ln" or "exp";
    private static InvalidDataException Invalid() => new("The equation data is malformed or unsupported.");
    private enum TokenKind { End, Number, Identifier, Symbol, Command, Operator, Punctuation }
    private readonly record struct Token(TokenKind Kind, string Value);

    private sealed class Parser
    {
        private readonly string source;
        private readonly Dictionary<EquationExpression, int> depths = new(ReferenceEqualityComparer.Instance);
        private int index, nodes, nesting;
        private Token token;
        internal Parser(string source) { this.source = source; token = Scan(); }
        internal EquationExpression Parse()
        {
            EquationExpression result = Comparison();
            if (token.Kind != TokenKind.End) { throw Invalid(); }
            return result;
        }
        private Token Advance() { Token previous = token; token = Scan(); return previous; }
        private EquationExpression Make(EquationExpression value, params EquationExpression[] children)
        {
            int depth = 1;
            foreach (EquationExpression child in children) { depth = Math.Max(depth, 1 + depths[child]); }
            if (++nodes > MaximumNodes || depth > MaximumDepth) { throw Invalid(); }
            depths.Add(value, depth); return value;
        }
        private EquationExpression Nested(Func<EquationExpression> read)
        {
            if (++nesting > MaximumDepth) { throw Invalid(); }
            EquationExpression result = read(); nesting--; return result;
        }
        private static bool ComparisonOperator(string value) => value is "=" or "!=" or "<" or "<=" or ">" or ">=";
        private EquationExpression Comparison()
        {
            EquationExpression left = Sum();
            if (!ComparisonOperator(token.Value)) { return left; }
            string op = Advance().Value; EquationExpression right = Sum();
            if (ComparisonOperator(token.Value)) { throw Invalid(); }
            return Make(new EquationBinary(op, left, right), left, right);
        }
        private EquationExpression Sum()
        {
            EquationExpression left = Product();
            while (token.Value is "+" or "-") { string op = Advance().Value; EquationExpression right = Product(); left = Make(new EquationBinary(op, left, right), left, right); }
            return left;
        }
        private EquationExpression Product()
        {
            EquationExpression left = Unary();
            while (token.Value is "*" or "/") { string op = Advance().Value; EquationExpression right = Unary(); left = Make(new EquationBinary(op, left, right), left, right); }
            return left;
        }
        private EquationExpression Unary()
        {
            if (token.Value is not ("+" or "-")) { return Script(); }
            string op = Advance().Value; EquationExpression operand = Nested(Unary);
            return Make(new EquationUnary(op, operand), operand);
        }
        private EquationExpression Script()
        {
            EquationExpression basis = Factorial(); EquationExpression? sub = null, sup = null;
            while (token.Value is "^" or "_")
            {
                string op = Advance().Value;
                if ((op == "^" && sup is not null) || (op == "_" && sub is not null)) { throw Invalid(); }
                EquationExpression argument = token.Value == "{" ? Argument() : Factorial();
                if (op == "^") { sup = argument; } else { sub = argument; }
            }
            if (sub is null && sup is null) { return basis; }
            return Make(new EquationScript(basis, sub, sup), new[] { basis, sub, sup }.OfType<EquationExpression>().ToArray());
        }
        private EquationExpression Factorial()
        {
            EquationExpression operand = Primary();
            if (token.Value != "!") { return operand; }
            Advance(); if (token.Value == "!") { throw Invalid(); }
            return Make(new EquationFactorial(operand), operand);
        }
        private EquationExpression Argument()
        {
            if (token.Value != "{") { throw Invalid(); }
            Advance(); EquationExpression result = Nested(Comparison);
            if (token.Value != "}") { throw Invalid(); }
            Advance(); return result;
        }
        private EquationExpression Primary()
        {
            Token current = Advance();
            if (current.Kind == TokenKind.Number) { return Make(new EquationNumber(current.Value)); }
            if (current.Kind == TokenKind.Symbol) { return Make(new EquationSymbol(current.Value)); }
            if ((current.Kind is TokenKind.Identifier or TokenKind.Command) && Function(current.Value))
            {
                EquationExpression argument;
                if (token.Value == "{") { argument = Argument(); }
                else
                {
                    if (token.Value != "(") { throw Invalid(); }
                    Advance(); argument = Nested(Comparison); if (token.Value != ")") { throw Invalid(); }
                    Advance();
                }
                return Make(new EquationCall(current.Value, argument), argument);
            }
            if (current.Kind == TokenKind.Identifier) { return Make(new EquationIdentifier(current.Value)); }
            if (current.Kind == TokenKind.Command)
            {
                if (current.Value == "frac") { EquationExpression numerator = Argument(), denominator = Argument(); return Make(new EquationFraction(numerator, denominator), numerator, denominator); }
                if (current.Value == "sqrt") { EquationExpression radicand = Argument(); return Make(new EquationRoot(radicand), radicand); }
                throw Invalid();
            }
            if (current.Value is "(" or "{")
            {
                EquationExpression expression = Nested(Comparison);
                if (token.Value != (current.Value == "(" ? ")" : "}")) { throw Invalid(); }
                Advance(); return Make(new EquationGroup(current.Value == "(" ? "parentheses" : "braces", expression), expression);
            }
            throw Invalid();
        }
        private Token Scan()
        {
            while (index < source.Length && source[index] is ' ' or '\t' or '\r' or '\n') { index++; }
            int offset = index;
            if (offset >= source.Length) { return new Token(TokenKind.End, ""); }
            char c = source[index++];
            if (Digit(c))
            {
                while (index < source.Length && Digit(source[index])) { index++; }
                if (index < source.Length && source[index] == '.')
                {
                    index++; if (index >= source.Length || !Digit(source[index])) { throw Invalid(); }
                    while (index < source.Length && Digit(source[index])) { index++; }
                }
                string literal = source[offset..index]; if (literal.Length > 64) { throw Invalid(); }
                return new Token(TokenKind.Number, literal);
            }
            if (c == '\\' || Letter(c))
            {
                while (index < source.Length && (Letter(source[index]) || (c != '\\' && Digit(source[index])))) { index++; }
                string value = source[(offset + (c == '\\' ? 1 : 0))..index]; if (value.Length > 32) { throw Invalid(); }
                if (c != '\\') { return new Token(TokenKind.Identifier, value); }
                string name = value == "int" ? "integral" : value;
                return Symbols.ContainsKey(name) ? new Token(TokenKind.Symbol, name) : new Token(TokenKind.Command, value);
            }
            foreach ((string name, string glyph) in Symbols) { if (glyph[0] == c) { return new Token(TokenKind.Symbol, name); } }
            string? alias = c switch { '−' => "-", '×' or '·' => "*", '÷' => "/", '≠' => "!=", '≤' => "<=", '≥' => ">=", _ => null };
            if (alias is not null) { return new Token(TokenKind.Operator, alias); }
            if (c is '!' or '<' or '>' && index < source.Length && source[index] == '=') { index++; return new Token(TokenKind.Operator, c + "="); }
            if ("+-*/=<>".Contains(c, StringComparison.Ordinal)) { return new Token(TokenKind.Operator, c.ToString()); }
            if ("(){}^_!".Contains(c, StringComparison.Ordinal)) { return new Token(TokenKind.Punctuation, c.ToString()); }
            throw Invalid();
        }
    }
}
