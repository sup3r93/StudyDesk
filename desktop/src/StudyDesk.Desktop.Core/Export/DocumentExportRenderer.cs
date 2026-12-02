using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Core.Export;

/// <summary>Renders only validated semantic nodes; all generated markup and CSS come from this implementation.</summary>
internal sealed class DocumentExportRenderer(bool html, ExportLabels labels, HashSet<string> warnings, CancellationToken cancellationToken)
{
    private readonly Dictionary<string, string> styleClasses = new(StringComparer.Ordinal);
    private const string BaseCss = "body{font-family:'Segoe UI',Arial,sans-serif;color:#172033;background:#fff;line-height:1.5;max-width:72rem;margin:auto;padding:2rem;overflow-wrap:anywhere}p,h1,h2,h3{white-space:pre-wrap}a{color:#174ca0}pre{white-space:pre-wrap;background:#f0f3f7;padding:1rem}code{font-family:Consolas,monospace}table{border-collapse:collapse;width:100%}td,th{border:1px solid #64748b;padding:.5rem;vertical-align:top}img{max-width:100%;height:auto}blockquote,aside{border-left:.25rem solid #64748b;margin-left:0;padding-left:1rem}.plain{white-space:pre-wrap}.note-reference{border-bottom:1px dotted #64748b}.page-break{margin:1rem 0;border-top:1px dashed #64748b}@media print{.page-break{break-before:page}}";

    internal string Render(PageDto page, ExportNode document, PageStudyDataDto? study, DocumentExportOptions options)
    {
        ExportBuffer body = new();
        body.Append(html ? "<h1>" + E(page.Title) + "</h1>\n" : "# " + M(page.Title) + "\n\n");
        if (page.IsTrashed) { body.Append(html ? "<p>" + E(labels["trashed"]) + "</p>\n" : M(labels["trashed"]) + "\n\n"); }
        body.Append(Node(document));
        if (study is not null) { Metadata(body, study, options); }
        if (!html) { return body.ToString(); }
        ExportBuffer cssBuffer = new();
        cssBuffer.Append(BaseCss);
        if (document.Layout is DocumentPageLayout layout) { cssBuffer.Append(PageCss(layout)); }
        foreach ((string declaration, string name) in styleClasses) { cssBuffer.Append("." + name + "{" + declaration + "}"); }
        string css = cssBuffer.ToString();
        string hash = Convert.ToBase64String(SHA256.HashData(ExportText.StrictUtf8.GetBytes(css)));
        string csp = "default-src 'none'; script-src 'none'; style-src 'sha256-" + hash
            + "'; img-src data:; font-src 'none'; connect-src 'none'; object-src 'none'; frame-src 'none'; base-uri 'none'; form-action 'none'";
        ExportBuffer complete = new();
        complete.Append("<!doctype html>\n<html lang=\"" + options.Language + "\"><head><meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\""
            + E(csp) + "\"><meta name=\"referrer\" content=\"no-referrer\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>"
            + E(page.Title) + "</title><style>" + css + "</style></head><body><main>\n");
        complete.Append(body.ToString());
        complete.Append("</main></body></html>\n");
        return complete.ToString();
    }

    private static string PageCss(DocumentPageLayout layout)
    {
        static string Mm(int value) => (value / 1000m).ToString("0.###", CultureInfo.InvariantCulture) + "mm";
        string size = Mm(layout.WidthUm) + " " + Mm(layout.HeightUm);
        string margins = Mm(layout.MarginTopUm) + " " + Mm(layout.MarginRightUm) + " " + Mm(layout.MarginBottomUm) + " " + Mm(layout.MarginLeftUm);
        return "@page{size:" + size + ";margin:" + margins + "}body{box-sizing:border-box;max-width:none;width:" + Mm(layout.WidthUm)
            + ";padding:" + margins + "}@media print{body{width:auto;margin:0;padding:0}}";
    }

    private string Node(ExportNode node)
    {
        cancellationToken.ThrowIfCancellationRequested();
        JsonElement a = node.Attributes;
        string children = node.Type is "doc" or "paragraph" or "heading" or "blockquote" or "listItem" or "taskItem" or "tableRow" or "tableCell" or "tableHeader" or "studyCallout" or "textBox"
            ? Children(node) : string.Empty;
        switch (node.Type)
        {
            case "doc":
                if (a.ValueKind == JsonValueKind.Object && a.EnumerateObject().Any()) { warnings.Add("print_layout_simplified"); }
                return children;
            case "text":
                if (!html && (node.Text.Contains('\n') || node.Text.Contains('\r') || node.Text.Contains('\t')
                    || node.Text != node.Text.Trim() || node.Text.Contains("  ", StringComparison.Ordinal))) { warnings.Add("markdown_whitespace_simplified"); }
                return Marked(html ? E(node.Text) : M(node.Text), node);
            case "hardBreak":
                if (!html && node.Marks.Count != 0) { warnings.Add("line_break_marks_simplified"); }
                return html ? Marked("<br>", node) : "  \n";
            case "paragraph": return html ? "<p" + ParagraphStyle(a) + ">" + children + "</p>\n" : ParagraphMarkdown(node, children);
            case "heading":
                int level = DocumentExportReader.Number(a, "level", 1);
                return html ? "<h" + I(level) + ParagraphStyle(a) + ">" + children + "</h" + I(level) + ">\n"
                    : ParagraphMarkdown(node, new string('#', level) + " " + children);
            case "blockquote": return html ? "<blockquote>\n" + children + "</blockquote>\n" : Prefix(children.TrimEnd('\n'), "> ") + "\n\n";
            case "bulletList":
            case "orderedList":
            case "taskList": return List(node);
            case "listItem":
            case "taskItem": return html ? "<li>" + (node.Type == "taskItem" ? (DocumentExportReader.Checked(a) ? "[x] " : "[ ] ") : "") + children + "</li>\n" : children;
            case "horizontalRule": return html ? "<hr>\n" : "---\n\n";
            case "pageBreak":
                warnings.Add("print_layout_simplified");
                return html ? "<div class=\"page-break\" role=\"separator\" aria-label=\"" + E(labels["pageBreak"]) + "\">" + E(labels["pageBreak"]) + "</div>\n"
                    : "[" + M(labels["pageBreak"]) + "]\n\n";
            case "codeBlock":
                string code = string.Concat(node.Children.Select(child => child.Text));
                string language = DocumentExportReader.OptionalText(a, "language");
                if (html) { return (language.Length == 0 ? "" : "<p>" + E(labels["code"]) + ": " + E(language) + "</p>\n") + "<pre><code>" + E(code) + "</code></pre>\n"; }
                string fence = new('`', Math.Max(3, LongestRun(code, '`') + 1));
                return fence + language + "\n" + code + (code.EndsWith('\n') ? "" : "\n") + fence + "\n\n";
            case "image": return Image(a);
            case "table": return Table(node);
            case "tableRow": return "<tr>" + children + "</tr>\n";
            case "tableCell":
            case "tableHeader":
                if (DocumentExportReader.Has(a, "colwidth")) { warnings.Add("table_column_widths_simplified"); }
                string tag = node.Type == "tableHeader" ? "th" : "td";
                return "<" + tag + " colspan=\"" + I(DocumentExportReader.Number(a, "colspan", 1)) + "\" rowspan=\"" + I(DocumentExportReader.Number(a, "rowspan", 1))
                    + "\"" + ParagraphStyle(a) + ">" + children + "</" + tag + ">";
            case "studyCallout":
                string tone = labels[DocumentExportReader.OptionalText(a, "tone", "definition")];
                return html ? "<aside><h2>" + E(tone) + "</h2>" + children + "</aside>\n" : "> **" + M(tone) + "**\n" + Prefix(children.TrimEnd('\n'), "> ") + "\n\n";
            case "questionAnswer":
                string question = DocumentExportReader.Text(a, "question"), answer = DocumentExportReader.Text(a, "answer");
                return html ? "<section><h2>" + E(labels["question"]) + "</h2><p class=\"plain\">" + E(question) + "</p><h2>" + E(labels["answer"])
                    + "</h2><p class=\"plain\">" + E(answer) + "</p></section>\n" : "**" + M(labels["question"]) + "**\n\n" + M(question) + "\n\n**" + M(labels["answer"]) + "**\n\n" + M(answer) + "\n\n";
            case "guidedDiagram": return Diagram(a);
            case "equation": return Equation(node.Equation!);
            case "drawing": return Drawing(node.Drawing!);
            case "textBox": return TextBox(node.TextBox!, children);
            default: throw new DocumentExportException("unsupported_schema");
        }
    }

    private string Children(ExportNode node)
    {
        ExportBuffer result = new();
        foreach (ExportNode child in node.Children) { result.Append(Node(child)); }
        return result.ToString();
    }

    private string ParagraphMarkdown(ExportNode node, string text)
    {
        if (DocumentExportReader.Has(node.Attributes, "textAlign") || DocumentExportReader.Has(node.Attributes, "lineHeight")) { warnings.Add("text_style_simplified"); }
        return text + "\n\n";
    }

    private string Marked(string text, ExportNode node)
    {
        foreach (ExportMark mark in node.Marks.Reverse())
        {
            cancellationToken.ThrowIfCancellationRequested();
            JsonElement a = mark.Attributes;
            switch (mark.Type)
            {
                case "bold": text = html ? "<strong>" + text + "</strong>" : "**" + text + "**"; break;
                case "italic": text = html ? "<em>" + text + "</em>" : "*" + text + "*"; break;
                case "strike": text = html ? "<s>" + text + "</s>" : "~~" + text + "~~"; break;
                case "underline":
                    if (html) { text = "<u>" + text + "</u>"; } else { warnings.Add("text_style_simplified"); }
                    break;
                case "subscript":
                case "superscript":
                    if (html) { string tag = mark.Type == "subscript" ? "sub" : "sup"; text = "<" + tag + ">" + text + "</" + tag + ">"; }
                    else { warnings.Add("text_style_simplified"); text = "[" + M(labels[mark.Type]) + ": " + text + "]"; }
                    break;
                case "code":
                    if (html) { text = "<code>" + text + "</code>"; }
                    else
                    {
                        string delimiter = new('`', LongestRun(node.Text, '`') + 1);
                        bool padded = node.Text.StartsWith('`') || node.Text.EndsWith('`');
                        if (node.Text.Any(char.IsWhiteSpace)) { warnings.Add("markdown_code_whitespace_normalized"); }
                        text = delimiter + (padded ? " " : "") + node.Text + (padded ? " " : "") + delimiter;
                    }
                    break;
                case "textStyle":
                    if (html) { string css = TextStyle(a); if (css.Length != 0) { text = "<span" + Style(css) + ">" + text + "</span>"; } }
                    else if (a.ValueKind == JsonValueKind.Object && a.EnumerateObject().Any(property => property.Value.ValueKind != JsonValueKind.Null)) { warnings.Add("text_style_simplified"); }
                    break;
                case "noteLink":
                    warnings.Add("internal_links_inert");
                    string reference = labels["noteReference"] + ": " + DocumentExportReader.Text(a, "pageId");
                    text = html ? "<span class=\"note-reference\">" + text + " (" + E(reference) + ")</span>" : text + " (" + M(reference) + ")";
                    break;
                case "link":
                    string uri = DocumentExportReader.SafeUri(DocumentExportReader.Text(a, "href"));
                    string title = DocumentExportReader.OptionalText(a, "title");
                    if (DocumentExportReader.Has(a, "target") || DocumentExportReader.Has(a, "rel") || DocumentExportReader.Has(a, "class")) { warnings.Add("link_presentation_simplified"); }
                    text = html ? "<a href=\"" + E(uri) + "\" rel=\"noreferrer noopener\"" + (title.Length == 0 ? "" : " title=\"" + E(title) + "\"") + ">" + text + "</a>"
                        : "[" + text + "](" + MarkdownUri(uri) + ")" + (title.Length == 0 ? "" : " (" + M(labels["title"]) + ": " + M(title) + ")");
                    break;
            }
        }
        return text;
    }

    private string List(ExportNode node)
    {
        bool ordered = node.Type == "orderedList";
        int start = DocumentExportReader.Number(node.Attributes, "start", 1);
        string type = DocumentExportReader.OptionalText(node.Attributes, "type", "1");
        if (html) { return (ordered ? "<ol start=\"" + I(start) + "\" type=\"" + E(type) + "\">\n" : "<ul>\n") + Children(node) + (ordered ? "</ol>\n" : "</ul>\n"); }
        if (ordered && type != "1") { warnings.Add("list_style_simplified"); }
        ExportBuffer result = new();
        int index = start;
        foreach (ExportNode item in node.Children)
        {
            string prefix = ordered ? I(index++) + ". " : item.Type == "taskItem" ? (DocumentExportReader.Checked(item.Attributes) ? "- [x] " : "- [ ] ") : "- ";
            string content = Children(item).TrimEnd('\n');
            result.Append(prefix + content.Replace("\n", "\n" + new string(' ', prefix.Length), StringComparison.Ordinal) + "\n");
        }
        result.Append("\n");
        return result.ToString();
    }

    private string Image(JsonElement attrs)
    {
        string source = DocumentExportReader.Text(attrs, "src"), alt = DocumentExportReader.OptionalText(attrs, "alt"), title = DocumentExportReader.OptionalText(attrs, "title");
        if (DocumentExportReader.Has(attrs, "width") || DocumentExportReader.Has(attrs, "height")) { warnings.Add("image_dimensions_simplified"); }
        if (html) { return "<figure><img src=\"" + E(source) + "\" alt=\"" + E(alt) + "\"" + (title.Length == 0 ? "" : " title=\"" + E(title) + "\"") + ">" + (title.Length == 0 ? "" : "<figcaption>" + E(title) + "</figcaption>") + "</figure>\n"; }
        warnings.Add("markdown_data_images");
        return "![" + M(alt) + "](" + source + ")" + (title.Length == 0 ? "" : "\n\n" + M(title)) + "\n\n";
    }

    private string Table(ExportNode node)
    {
        if (html) { return "<table><tbody>\n" + Children(node) + "</tbody></table>\n"; }
        warnings.Add("table_layout_simplified");
        ExportBuffer result = new();
        int rowIndex = 0;
        foreach (ExportNode row in node.Children)
        {
            result.Append("**" + M(labels["row"]) + " " + I(++rowIndex) + "**\n\n");
            int cellIndex = 0;
            foreach (ExportNode cell in row.Children)
            {
                string span = I(DocumentExportReader.Number(cell.Attributes, "colspan", 1)) + " × " + I(DocumentExportReader.Number(cell.Attributes, "rowspan", 1));
                result.Append("- **" + M(labels["cell"]) + " " + I(++cellIndex) + (cell.Type == "tableHeader" ? " (" + M(labels["header"]) + ")" : "")
                    + "** (" + M(labels["span"]) + ": " + span + ")\n" + Prefix(Children(cell).TrimEnd('\n'), "  ") + "\n\n");
            }
        }
        return result.ToString();
    }

    private string Diagram(JsonElement attrs)
    {
        warnings.Add("diagram_layout_simplified");
        string kind = DocumentExportReader.Text(attrs, "kind");
        JsonElement[] elements = attrs.GetProperty("elements").EnumerateArray().ToArray();
        ExportBuffer result = new();
        result.Append(html ? "<section><h2>" + E(labels["diagram"] + ": " + labels[kind]) + "</h2><ol>" : "**" + M(labels["diagram"] + ": " + labels[kind]) + "**\n\n");
        foreach (JsonElement element in elements)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string text = labels["node"] + " " + DocumentExportReader.Text(element, "id") + ": " + DocumentExportReader.Text(element, "label");
            result.Append(html ? "<li>" + E(text) + "</li>" : "- " + M(text) + "\n");
        }
        result.Append(html ? "</ol><h3>" + E(labels["relations"]) + "</h3><ul>" : "\n**" + M(labels["relations"]) + "**\n\n");
        List<string> edges = [];
        if (kind == "hierarchy")
        {
            foreach (JsonElement element in elements)
            {
                if (element.GetProperty("parentId").ValueKind == JsonValueKind.String) { edges.Add(DocumentExportReader.Text(element, "parentId") + " → " + DocumentExportReader.Text(element, "id")); }
            }
        }
        else if (kind is "process" or "cycle")
        {
            for (int index = 0; index + 1 < elements.Length; index++) { edges.Add(DocumentExportReader.Text(elements[index], "id") + " → " + DocumentExportReader.Text(elements[index + 1], "id")); }
            if (kind == "cycle") { edges.Add(DocumentExportReader.Text(elements[^1], "id") + " → " + DocumentExportReader.Text(elements[0], "id")); }
        }
        if (edges.Count == 0) { edges.Add(labels["none"]); }
        foreach (string edge in edges) { result.Append(html ? "<li>" + E(edge) + "</li>" : "- " + M(edge) + "\n"); }
        result.Append(html ? "</ul></section>\n" : "\n");
        return result.ToString();
    }


    private string Equation(EquationData value)
    {
        warnings.Add("equation_layout_simplified");
        string source = EquationDataContract.ToSource(value), text = EquationDataContract.ToText(value);
        if (!html) { return "**" + M(labels["equation"]) + "**\n\n" + M(labels["equationSimplified"]) + "\n\n" + LiteralBlock(source) + M(labels["equationText"]) + "\n\n" + LiteralBlock(text); }
        return "<figure><p>" + E(labels["equationSimplified"]) + "</p><math xmlns=\"http://www.w3.org/1998/Math/MathML\" display=\"block\"><semantics>" + MathMarkup(value.Expression)
            + "<annotation encoding=\"text/plain\">" + LiteralHtml(source) + "</annotation></semantics></math><figcaption class=\"plain\">" + E(labels["equation"] + ": " + text)
            + "</figcaption><p>" + E(labels["equationSource"]) + "</p><pre><code>" + LiteralHtml(source) + "</code></pre></figure>\n";
    }

    private static string MathMarkup(EquationExpression value)
    {
        static string Tag(string name, string body) => "<" + name + ">" + body + "</" + name + ">";
        static string Operator(string text) => Tag("mo", E(text));
        static string Symbol(string name) => EquationDataContract.ToText(EquationDataContract.Parse("\\" + name));
        return value switch
        {
            EquationNumber n => Tag("mn", E(n.Value)),
            EquationIdentifier n => Tag("mi", E(n.Value)),
            EquationSymbol n => Tag("mi", E(Symbol(n.Name))),
            EquationUnary n => Tag("mrow", Operator(n.Operator) + MathMarkup(n.Operand)),
            EquationBinary n => Tag("mrow", MathMarkup(n.Left) + Operator(n.Operator) + MathMarkup(n.Right)),
            EquationGroup n => Tag("mrow", Operator(n.Delimiter == "parentheses" ? "(" : "{") + MathMarkup(n.Expression) + Operator(n.Delimiter == "parentheses" ? ")" : "}")),
            EquationFraction n => Tag("mfrac", MathMarkup(n.Numerator) + MathMarkup(n.Denominator)),
            EquationRoot n => Tag("msqrt", MathMarkup(n.Radicand)),
            EquationScript n when n.Subscript is not null && n.Superscript is not null => Tag("msubsup", MathMarkup(n.Base) + MathMarkup(n.Subscript) + MathMarkup(n.Superscript)),
            EquationScript n when n.Subscript is not null => Tag("msub", MathMarkup(n.Base) + MathMarkup(n.Subscript)),
            EquationScript n => Tag("msup", MathMarkup(n.Base) + MathMarkup(n.Superscript!)),
            EquationFactorial n => Tag("mrow", MathMarkup(n.Operand) + Operator("!")),
            EquationCall n => Tag("mrow", Tag("mi", E(n.Name)) + Operator("(") + MathMarkup(n.Argument) + Operator(")")),
            _ => throw new DocumentExportException("unsupported_schema"),
        };
    }

    private string Drawing(DrawingData value)
    {
        warnings.Add("drawing_layout_simplified");
        string kind = labels[value.Kind.ToString().ToLowerInvariant()];
        if (!html) { return "**" + M(kind) + "**\n\n" + M(labels["drawingSimplified"]) + "\n\n" + LiteralBlock(value.Text); }
        int inset = (value.Paint.StrokeWidthUm + 1) / 2;
        int width = value.WidthUm, height = value.HeightUm, endX = width - inset, endY = height - inset, middleX = width / 2, middleY = height / 2;
        string paint = Paint(value.Paint);
        string primitives = value.Kind switch
        {
            DrawingKind.Rectangle => "<rect x=\"" + I(inset) + "\" y=\"" + I(inset) + "\" width=\"" + I(width - 2 * inset) + "\" height=\"" + I(height - 2 * inset) + "\"" + paint + "/>",
            DrawingKind.Ellipse => "<ellipse cx=\"" + I(inset + (width - 2 * inset) / 2) + "\" cy=\"" + I(inset + (height - 2 * inset) / 2) + "\" rx=\"" + I((width - 2 * inset) / 2) + "\" ry=\"" + I((height - 2 * inset) / 2) + "\"" + paint + "/>",
            DrawingKind.Triangle => "<polygon points=\"" + I(middleX) + "," + I(inset) + " " + I(endX) + "," + I(endY) + " " + I(inset) + "," + I(endY) + "\"" + paint + "/>",
            _ => Line(),
        };
        string css = "max-width:100%;width:" + Mm(width) + ";margin-left:" + (value.Alignment == DrawingAlignment.Left ? "0" : "auto") + ";margin-right:" + (value.Alignment == DrawingAlignment.Right ? "0" : "auto") + ";";
        return "<figure" + Style(css) + "><svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 " + I(width) + " " + I(height) + "\" width=\"" + Mm(width)
            + "\" height=\"" + Mm(height) + "\" role=\"img\" aria-label=\"" + E(kind) + "\"" + Style("max-width:100%;height:auto;") + ">" + primitives + "</svg><figcaption class=\"plain\">" + LiteralHtml(kind + ": " + value.Text) + "</figcaption><p>" + E(labels["drawingSimplified"]) + "</p></figure>\n";
        string Line()
        {
            bool arrow = value.Kind == DrawingKind.Arrow;
            int head = System.Math.Min(15000, (width - 2 * inset) / 3), half = System.Math.Min(10000, (height - 2 * inset) / 3), shaftEnd = arrow ? endX - head : endX;
            string line = "<line x1=\"" + I(inset) + "\" y1=\"" + I(middleY) + "\" x2=\"" + I(shaftEnd) + "\" y2=\"" + I(middleY) + "\"" + Paint(value.Paint, arrow ? "butt" : "round") + "/>";
            return !arrow ? line : line + "<polygon points=\"" + I(endX) + "," + I(middleY) + " " + I(shaftEnd) + "," + I(middleY - half) + " " + I(shaftEnd) + "," + I(middleY + half) + "\"" + Paint(new DrawingPaint(0, value.Paint.StrokeColor, value.Paint.StrokeColor)) + "/>";
        }
    }

    private string TextBox(TextBoxLayout value, string children)
    {
        warnings.Add("text_box_layout_simplified");
        if (!html) { return "**" + M(labels["textBox"]) + "**\n\n" + M(labels["textBoxSimplified"]) + "\n\n" + children + "\n"; }
        int padding = value.PaddingUm + value.Paint.StrokeWidthUm % 2;
        string css = "box-sizing:border-box;max-width:100%;width:" + Mm(value.WidthUm) + ";min-height:" + Mm(value.MinHeightUm) + ";border:" + Mm(value.Paint.StrokeWidthUm) + " solid " + value.Paint.StrokeColor
            + ";background:" + (value.Paint.FillColor ?? "transparent") + ";padding:" + Mm(padding) + ";margin-left:" + (value.Alignment == DrawingAlignment.Left ? "0" : "auto") + ";margin-right:" + (value.Alignment == DrawingAlignment.Right ? "0" : "auto") + ";";
        return "<section" + Style(css) + "><p>" + E(labels["textBoxSimplified"]) + "</p>" + children + "</section>\n";
    }
    private static string LiteralHtml(string value) => E(value).Replace("\r", "&#13;", StringComparison.Ordinal);
    private static string Mm(int value) => (value / 1000m).ToString("0.###", CultureInfo.InvariantCulture) + "mm";
    private static string Paint(DrawingPaint value, string cap = "round") => " stroke-width=\"" + I(value.StrokeWidthUm) + "\" stroke=\"" + E(value.StrokeColor) + "\" fill=\"" + E(value.FillColor ?? "none") + "\" stroke-linecap=\"" + cap + "\" stroke-linejoin=\"round\"";
    private static string LiteralBlock(string value)
    {
        string fence = new('`', System.Math.Max(3, LongestRun(value, '`') + 1));
        return fence + "\n" + value + (value.EndsWith('\n') ? "" : "\n") + fence + "\n\n";
    }

    private void Metadata(ExportBuffer output, PageStudyDataDto study, DocumentExportOptions options)
    {
        if (options.IncludeSources && study.Sources.Count != 0)
        {
            output.Append(html ? "<section><h2>" + E(labels["sources"]) + "</h2>" : "## " + M(labels["sources"]) + "\n\n");
            foreach (PageSourceDto source in study.Sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                output.Append(html ? "<article><h3>" + E(source.Title) + "</h3><dl>" : "### " + M(source.Title) + "\n\n");
                Field(output, "id", source.Id.ToString("D")); Field(output, "kind", labels[source.Kind]); Field(output, "title", source.Title);
                Field(output, "authors", source.Authors); Field(output, "publisher", source.Publisher);
                Field(output, "year", source.PublicationYear?.ToString(CultureInfo.InvariantCulture) ?? "");
                Field(output, "url", source.Url, isUrl: source.Url.Length != 0); Field(output, "doi", source.Doi); Field(output, "pages", source.Pages);
                Field(output, "accessed", source.AccessedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? ""); if (options.IncludeSourceNotes) { Field(output, "notes", source.Notes); }
                output.Append(html ? "</dl></article>" : "\n");
            }
            output.Append(html ? "</section>\n" : "\n");
        }
        if (options.IncludeProgress)
        {
            output.Append(html ? "<section><h2>" + E(labels["progress"]) + "</h2><dl>" : "## " + M(labels["progress"]) + "\n\n");
            Field(output, "status", labels[study.Progress.Status]); Field(output, "percent", I(study.Progress.Percent) + "%");
            Field(output, "nextReview", study.Progress.NextReviewDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "");
            Field(output, "lastReview", study.Progress.LastReviewedAt?.ToString("O", CultureInfo.InvariantCulture) ?? "");
            output.Append(html ? "</dl></section>\n" : "\n");
        }
    }

    private void Field(ExportBuffer output, string key, string value, bool isUrl = false)
    {
        if (value.Length == 0) { return; }
        string rendered = html ? E(value) : M(value);
        if (isUrl)
        {
            string uri = DocumentExportReader.SafeUri(value);
            rendered = html ? "<a href=\"" + E(uri) + "\" rel=\"noreferrer noopener\">" + E(value) + "</a>" : "[" + M(value) + "](" + MarkdownUri(uri) + ")";
        }
        output.Append(html ? "<dt>" + E(labels[key]) + "</dt><dd class=\"plain\">" + rendered + "</dd>" : "- **" + M(labels[key]) + ":** " + rendered + "\n");
    }

    private string ParagraphStyle(JsonElement attrs)
    {
        string css = "";
        string align = DocumentExportReader.OptionalText(attrs, "textAlign", DocumentExportReader.OptionalText(attrs, "align"));
        if (align.Length != 0) { css += "text-align:" + align + ";"; }
        if (DocumentExportReader.Has(attrs, "lineHeight")) { css += "line-height:" + attrs.GetProperty("lineHeight").GetDouble().ToString(CultureInfo.InvariantCulture) + ";"; }
        return Style(css);
    }
    private string Style(string css)
    {
        if (css.Length == 0) { return ""; }
        if (!styleClasses.TryGetValue(css, out string? name)) { name = "s" + I(styleClasses.Count); styleClasses.Add(css, name); }
        return " class=\"" + name + "\"";
    }
    private static string TextStyle(JsonElement attrs)
    {
        string css = "";
        foreach (string name in new[] { "color", "backgroundColor", "fontFamily", "fontSize" })
        {
            if (!DocumentExportReader.Has(attrs, name)) { continue; }
            css += name switch
            {
                "color" => "color:" + DocumentExportReader.Text(attrs, name) + ";",
                "backgroundColor" => "background-color:" + DocumentExportReader.Text(attrs, name) + ";",
                "fontFamily" => "font-family:'" + DocumentExportReader.Text(attrs, name) + "';",
                _ => "font-size:" + I(DocumentExportReader.Number(attrs, name, 12)) + "pt;",
            };
        }
        return css;
    }
    private static string E(string value) => WebUtility.HtmlEncode(value);
    private static string M(string value)
    {
        StringBuilder result = new();
        foreach (Rune rune in value.EnumerateRunes())
        {
            if (!rune.IsAscii) { result.Append(rune.ToString()); continue; }
            char character = (char)rune.Value;
            switch (character)
            {
                case '<': result.Append("&lt;"); break;
                case '>': result.Append("&gt;"); break;
                case '&': result.Append("&amp;"); break;
                case '\\':
                case '`':
                case '*':
                case '_':
                case '{':
                case '}':
                case '[':
                case ']':
                case '(':
                case ')':
                case '#':
                case '+':
                case '-':
                case '.':
                case '!':
                case '|': result.Append('\\').Append(character); break;
                default: result.Append(character); break;
            }
        }
        string escaped = result.ToString();
        if (ExportText.StrictUtf8.GetByteCount(escaped) > ExportText.MaximumOutputBytes) { throw new DocumentExportException("limit_exceeded"); }
        return escaped;
    }
    private static string MarkdownUri(string uri) => uri.Replace("(", "%28", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal);
    private static string Prefix(string text, string prefix) => prefix + text.Replace("\n", "\n" + prefix, StringComparison.Ordinal);
    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static int LongestRun(string text, char target)
    {
        int longest = 0, current = 0;
        foreach (char value in text) { current = value == target ? current + 1 : 0; longest = Math.Max(current, longest); }
        return longest;
    }
}
