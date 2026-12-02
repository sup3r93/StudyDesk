using System.Globalization;
using System.Text.Json;
using System.Xml;
using StudyDesk.Contracts;
using static StudyDesk.Desktop.Core.Export.DocxPackage;

namespace StudyDesk.Desktop.Core.Export;

/// <summary>Projects validated semantic nodes into fixed WordprocessingML; user values are only written through XmlWriter.</summary>
internal sealed class DocxRenderer(ExportLabels labels, HashSet<string> warnings, CancellationToken cancellationToken)
{
    private readonly List<Numbering> numbering = [];
    private sealed record Numbering(int Id, int Start, string Format, int Indent);
    private readonly record struct BlockContext(int Indent = 0, bool Bold = false, string Align = "");

    internal byte[] Render(PageDto page, ExportNode document, PageStudyDataDto? study, DocumentExportOptions options)
    {
        DocxPackage package = new(cancellationToken);
        package.AddXml("word/document.xml", writer =>
        {
            Start(writer, "document"); Start(writer, "body");
            Paragraph(writer, page.Title, "Title");
            if (page.IsTrashed) { Paragraph(writer, labels["trashed"]); }
            foreach (ExportNode block in document.Children) { Block(writer, block, new BlockContext()); }
            if (study is not null) { Metadata(writer, study, options); }
            Section(writer, document.Attributes, document.Layout);
            writer.WriteEndElement(); writer.WriteEndElement();
        });
        package.AddXml("word/styles.xml", Styles);
        package.AddXml("word/numbering.xml", NumberingPart);
        return package.Finish();
    }

    private void Block(XmlWriter writer, ExportNode node, BlockContext context)
    {
        cancellationToken.ThrowIfCancellationRequested();
        switch (node.Type)
        {
            case "paragraph":
            case "heading":
                Start(writer, "p");
                ParagraphProperties(writer, node, context);
                foreach (ExportNode child in node.Children) { Inline(writer, child, context.Bold); }
                writer.WriteEndElement(); break;
            case "bulletList": case "orderedList": case "taskList": List(writer, node, context); break;
            case "blockquote":
                foreach (ExportNode child in node.Children) { Block(writer, child, context with { Indent = context.Indent + 360 }); }
                break;
            case "studyCallout":
                Paragraph(writer, labels[DocumentExportReader.OptionalText(node.Attributes, "tone", "definition")], "Heading3");
                foreach (ExportNode child in node.Children) { Block(writer, child, context with { Indent = context.Indent + 360 }); }
                break;
            case "codeBlock":
                string language = DocumentExportReader.OptionalText(node.Attributes, "language");
                if (language.Length != 0) { Paragraph(writer, labels["code"] + ": " + language); }
                Start(writer, "p"); Start(writer, "pPr"); Value(writer, "pStyle", "Code");
                Indent(writer, context.Indent); writer.WriteEndElement();
                foreach (ExportNode child in node.Children) { TextRun(writer, child.Text); }
                writer.WriteEndElement(); break;
            case "horizontalRule":
                Start(writer, "p"); Start(writer, "pPr"); Start(writer, "pBdr"); Start(writer, "bottom");
                Attribute(writer, "val", "single"); Attribute(writer, "sz", "6"); Attribute(writer, "space", "1");
                Attribute(writer, "color", "64748B"); writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement(); break;
            case "pageBreak":
                Start(writer, "p"); Start(writer, "r"); Start(writer, "br"); Attribute(writer, "type", "page");
                writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement(); break;
            case "table": Table(writer, node, context); break;
            case "image": Image(writer, node.Attributes); break;
            case "questionAnswer":
                warnings.Add("question_answer_layout_simplified");
                Paragraph(writer, labels["question"], "Heading3"); Paragraph(writer, DocumentExportReader.Text(node.Attributes, "question"));
                Paragraph(writer, labels["answer"], "Heading3"); Paragraph(writer, DocumentExportReader.Text(node.Attributes, "answer")); break;
            case "guidedDiagram": Diagram(writer, node.Attributes); break;
            case "equation": Equation(writer, node.Equation!); break;
            case "drawing":
                warnings.Add("drawing_layout_simplified");
                Paragraph(writer, labels[node.Drawing!.Kind.ToString().ToLowerInvariant()], "Heading3");
                Paragraph(writer, labels["drawingSimplified"]);
                Paragraph(writer, node.Drawing.Text); break;
            case "textBox":
                warnings.Add("text_box_layout_simplified");
                Paragraph(writer, labels["textBox"], "Heading3");
                Paragraph(writer, labels["textBoxSimplified"]);
                foreach (ExportNode child in node.Children) { Block(writer, child, context); }
                break;
            default: throw new DocumentExportException("unsupported_schema");
        }
    }


    private const string MathNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/math";
    private void Equation(XmlWriter writer, EquationData value)
    {
        warnings.Add("equation_layout_simplified");
        Paragraph(writer, labels["equation"], "Heading3");
        Paragraph(writer, labels["equationSimplified"]);
        Start(writer, "p"); MathStart(writer, "oMathPara"); MathStart(writer, "oMath");
        MathExpression(writer, value.Expression);
        writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement();
        Paragraph(writer, labels["equationText"] + ": " + EquationDataContract.ToText(value));
        Paragraph(writer, labels["equationSource"] + ": " + EquationDataContract.ToSource(value));
    }
    private void MathExpression(XmlWriter writer, EquationExpression expression)
    {
        cancellationToken.ThrowIfCancellationRequested();
        switch (expression)
        {
            case EquationNumber n: MathRun(writer, n.Value); break;
            case EquationIdentifier n: MathRun(writer, n.Value); break;
            case EquationSymbol n: MathRun(writer, EquationDataContract.ToText(EquationDataContract.Parse("\\" + n.Name))); break;
            case EquationUnary n: MathRun(writer, n.Operator); MathExpression(writer, n.Operand); break;
            case EquationBinary n: MathExpression(writer, n.Left); MathRun(writer, " " + n.Operator + " "); MathExpression(writer, n.Right); break;
            case EquationGroup n:
                MathRun(writer, n.Delimiter == "parentheses" ? "(" : "{"); MathExpression(writer, n.Expression); MathRun(writer, n.Delimiter == "parentheses" ? ")" : "}"); break;
            case EquationFraction n:
                MathStart(writer, "f"); MathChild(writer, "num", n.Numerator); MathChild(writer, "den", n.Denominator); writer.WriteEndElement(); break;
            case EquationRoot n:
                MathStart(writer, "rad"); MathStart(writer, "radPr"); MathStart(writer, "degHide");
                writer.WriteAttributeString("m", "val", MathNamespace, "1"); writer.WriteEndElement(); writer.WriteEndElement();
                MathStart(writer, "deg"); writer.WriteEndElement(); MathChild(writer, "e", n.Radicand); writer.WriteEndElement(); break;
            case EquationScript n:
                MathStart(writer, n.Subscript is not null ? n.Superscript is not null ? "sSubSup" : "sSub" : "sSup");
                MathChild(writer, "e", n.Base);
                if (n.Subscript is not null) { MathChild(writer, "sub", n.Subscript); }
                if (n.Superscript is not null) { MathChild(writer, "sup", n.Superscript); }
                writer.WriteEndElement(); break;
            case EquationFactorial n: MathExpression(writer, n.Operand); MathRun(writer, "!"); break;
            case EquationCall n: MathRun(writer, n.Name + "("); MathExpression(writer, n.Argument); MathRun(writer, ")"); break;
            default: throw new DocumentExportException("unsupported_schema");
        }
    }
    private void MathChild(XmlWriter writer, string name, EquationExpression value)
    {
        MathStart(writer, name); MathExpression(writer, value); writer.WriteEndElement();
    }
    private static void MathStart(XmlWriter writer, string name) => writer.WriteStartElement("m", name, MathNamespace);
    private static void MathRun(XmlWriter writer, string value)
    {
        MathStart(writer, "r"); MathStart(writer, "t"); writer.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
        writer.WriteString(value); writer.WriteEndElement(); writer.WriteEndElement();
    }

    private static void ParagraphProperties(XmlWriter writer, ExportNode node, BlockContext context, int? numberingId = null)
    {
        Start(writer, "pPr");
        if (node.Type == "heading") { Value(writer, "pStyle", "Heading" + Number(DocumentExportReader.Number(node.Attributes, "level", 1))); }
        if (numberingId.HasValue)
        {
            Start(writer, "numPr"); Value(writer, "ilvl", "0"); Value(writer, "numId", Number(numberingId.Value)); writer.WriteEndElement();
        }
        if (DocumentExportReader.Has(node.Attributes, "lineHeight"))
        {
            Start(writer, "spacing"); Attribute(writer, "line", Number((int)Math.Round(node.Attributes.GetProperty("lineHeight").GetDouble() * 240)));
            Attribute(writer, "lineRule", "auto"); writer.WriteEndElement();
        }
        Indent(writer, context.Indent);
        string align = DocumentExportReader.OptionalText(node.Attributes, "textAlign", context.Align ?? "");
        if (align.Length != 0) { Value(writer, "jc", align == "justify" ? "both" : align); }
        writer.WriteEndElement();
    }

    private static void Indent(XmlWriter writer, int indent)
    {
        if (indent == 0) { return; }
        Start(writer, "ind"); Attribute(writer, "left", Number(indent)); writer.WriteEndElement();
    }

    private void Inline(XmlWriter writer, ExportNode node, bool bold)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Start(writer, "r");
        RunProperties(writer, node.Marks, bold);
        if (node.Type == "hardBreak") { Start(writer, "br"); writer.WriteEndElement(); }
        else { TextContent(writer, node.Text); }
        writer.WriteEndElement();
        foreach (ExportMark mark in node.Marks)
        {
            if (mark.Type == "link")
            {
                warnings.Add("docx_links_inert");
                string uri = DocumentExportReader.SafeUri(DocumentExportReader.Text(mark.Attributes, "href"));
                string title = DocumentExportReader.OptionalText(mark.Attributes, "title");
                TextRun(writer, " (" + uri + (title.Length == 0 ? "" : "; " + labels["title"] + ": " + title) + ")");
                if (DocumentExportReader.Has(mark.Attributes, "target") || DocumentExportReader.Has(mark.Attributes, "rel")
                    || DocumentExportReader.Has(mark.Attributes, "class")) { warnings.Add("link_presentation_simplified"); }
            }
            else if (mark.Type == "noteLink")
            {
                warnings.Add("internal_links_inert");
                TextRun(writer, " (" + labels["noteReference"] + ": " + DocumentExportReader.Text(mark.Attributes, "pageId") + ")");
            }
        }
    }

    private static void RunProperties(XmlWriter writer, IReadOnlyList<ExportMark> marks, bool bold)
    {
        JsonElement style = marks.FirstOrDefault(mark => mark.Type == "textStyle")?.Attributes ?? default;
        bool HasMark(string type) => marks.Any(mark => mark.Type == type);
        Start(writer, "rPr");
        string font = HasMark("code") ? "Consolas" : DocumentExportReader.OptionalText(style, "fontFamily");
        if (font.Length != 0)
        {
            Start(writer, "rFonts"); Attribute(writer, "ascii", font); Attribute(writer, "hAnsi", font);
            Attribute(writer, "eastAsia", font); Attribute(writer, "cs", font); writer.WriteEndElement();
        }
        if (bold || HasMark("bold")) { Value(writer, "b", "1"); }
        if (HasMark("italic")) { Value(writer, "i", "1"); }
        if (HasMark("strike")) { Value(writer, "strike", "1"); }
        if (DocumentExportReader.Has(style, "color")) { Value(writer, "color", DocumentExportReader.Text(style, "color")[1..]); }
        if (DocumentExportReader.Has(style, "fontSize")) { Value(writer, "sz", Number(DocumentExportReader.Number(style, "fontSize", 12) * 2)); }
        if (HasMark("underline")) { Value(writer, "u", "single"); }
        if (DocumentExportReader.Has(style, "backgroundColor"))
        {
            Start(writer, "shd"); Attribute(writer, "val", "clear"); Attribute(writer, "color", "auto");
            Attribute(writer, "fill", DocumentExportReader.Text(style, "backgroundColor")[1..]); writer.WriteEndElement();
        }
        if (HasMark("subscript") || HasMark("superscript")) { Value(writer, "vertAlign", HasMark("subscript") ? "subscript" : "superscript"); }
        writer.WriteEndElement();
    }

    // WordprocessingML represents line breaks and tabs as elements. No text is interpreted as XML or a field instruction.
    private void TextContent(XmlWriter writer, string text)
    {
        XmlConvert.VerifyXmlChars(text);
        int start = 0;
        for (int index = 0; index < text.Length; index++)
        {
            if ((index & 1023) == 0) { cancellationToken.ThrowIfCancellationRequested(); }
            char character = text[index];
            if (character is not ('\n' or '\r' or '\t')) { continue; }
            WriteText(text[start..index]);
            Start(writer, character == '\t' ? "tab" : "br"); writer.WriteEndElement();
            if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n') { index++; }
            start = index + 1;
        }
        WriteText(text[start..]);
        void WriteText(string value)
        {
            if (value.Length == 0) { return; }
            Start(writer, "t"); writer.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
            writer.WriteString(value); writer.WriteEndElement();
        }
    }

    private void TextRun(XmlWriter writer, string text)
    {
        Start(writer, "r"); TextContent(writer, text); writer.WriteEndElement();
    }
    private void Paragraph(XmlWriter writer, string text, string? style = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Start(writer, "p");
        if (style is not null) { Start(writer, "pPr"); Value(writer, "pStyle", style); writer.WriteEndElement(); }
        TextRun(writer, text); writer.WriteEndElement();
    }

    private void List(XmlWriter writer, ExportNode node, BlockContext context)
    {
        bool task = node.Type == "taskList";
        int indent = context.Indent + 360;
        int? id = null;
        if (task) { warnings.Add("list_style_simplified"); }
        else
        {
            string type = DocumentExportReader.OptionalText(node.Attributes, "type", "1");
            string format = node.Type == "bulletList" ? "bullet" : type switch
            {
                "a" => "lowerLetter",
                "A" => "upperLetter",
                "i" => "lowerRoman",
                "I" => "upperRoman",
                _ => "decimal",
            };
            id = numbering.Count + 1;
            numbering.Add(new Numbering(id.Value, DocumentExportReader.Number(node.Attributes, "start", 1), format, indent));
        }
        foreach (ExportNode item in node.Children)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExportNode first = item.Children[0];
            Start(writer, "p"); ParagraphProperties(writer, first, context with { Indent = indent }, id);
            if (task) { TextRun(writer, DocumentExportReader.Checked(item.Attributes) ? "[x] " : "[ ] "); }
            foreach (ExportNode inline in first.Children) { Inline(writer, inline, context.Bold); }
            writer.WriteEndElement();
            foreach (ExportNode block in item.Children.Skip(1)) { Block(writer, block, context with { Indent = indent }); }
        }
    }

    private void Table(XmlWriter writer, ExportNode node, BlockContext context)
    {
        int width = node.Children[0].Children.Sum(cell => DocumentExportReader.Number(cell.Attributes, "colspan", 1));
        bool native = width <= 100 && node.Children.All(row => row.Children.Sum(cell => DocumentExportReader.Number(cell.Attributes, "colspan", 1)) == width
            && row.Children.All(cell => DocumentExportReader.Number(cell.Attributes, "rowspan", 1) == 1));
        if (!native) { ExplicitTable(writer, node, context); return; }
        Start(writer, "tbl"); Start(writer, "tblPr"); Start(writer, "tblW"); Attribute(writer, "w", "5000"); Attribute(writer, "type", "pct"); writer.WriteEndElement();
        Start(writer, "tblBorders");
        foreach (string edge in new[] { "top", "left", "bottom", "right", "insideH", "insideV" })
        {
            Start(writer, edge); Attribute(writer, "val", "single"); Attribute(writer, "sz", "4"); Attribute(writer, "color", "64748B"); writer.WriteEndElement();
        }
        writer.WriteEndElement(); writer.WriteEndElement();
        Start(writer, "tblGrid");
        for (int index = 0; index < width; index++) { Start(writer, "gridCol"); writer.WriteEndElement(); }
        writer.WriteEndElement();
        foreach (ExportNode row in node.Children)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Start(writer, "tr");
            if (row.Children.All(cell => cell.Type == "tableHeader"))
            {
                Start(writer, "trPr"); Value(writer, "tblHeader", "1"); writer.WriteEndElement();
            }
            foreach (ExportNode cell in row.Children)
            {
                TableWarnings(cell.Attributes);
                Start(writer, "tc"); Start(writer, "tcPr");
                Value(writer, "gridSpan", Number(DocumentExportReader.Number(cell.Attributes, "colspan", 1)));
                writer.WriteEndElement();
                BlockContext cellContext = context with { Bold = context.Bold || cell.Type == "tableHeader", Align = DocumentExportReader.OptionalText(cell.Attributes, "align") };
                foreach (ExportNode block in cell.Children) { Block(writer, block, cellContext); }
                // A final paragraph is required even when a cell ends in a nested table.
                Start(writer, "p"); writer.WriteEndElement(); writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    private void ExplicitTable(XmlWriter writer, ExportNode node, BlockContext context)
    {
        warnings.Add("table_layout_simplified");
        int rowIndex = 0;
        foreach (ExportNode row in node.Children)
        {
            Paragraph(writer, labels["row"] + " " + Number(++rowIndex), "Heading3");
            int cellIndex = 0;
            foreach (ExportNode cell in row.Children)
            {
                TableWarnings(cell.Attributes);
                string span = Number(DocumentExportReader.Number(cell.Attributes, "colspan", 1)) + " × " + Number(DocumentExportReader.Number(cell.Attributes, "rowspan", 1));
                Paragraph(writer, labels["cell"] + " " + Number(++cellIndex) + (cell.Type == "tableHeader" ? " (" + labels["header"] + ")" : "") + " (" + labels["span"] + ": " + span + ")");
                foreach (ExportNode block in cell.Children) { Block(writer, block, context with { Align = DocumentExportReader.OptionalText(cell.Attributes, "align") }); }
            }
        }
    }
    private void TableWarnings(JsonElement attributes)
    {
        if (DocumentExportReader.Has(attributes, "colwidth")) { warnings.Add("table_column_widths_simplified"); }
    }

    private void Image(XmlWriter writer, JsonElement attributes)
    {
        warnings.Add("docx_images_omitted");
        Paragraph(writer, labels["imageOmitted"]);
        foreach (string key in new[] { "alt", "title", "width", "height" })
        {
            if (!DocumentExportReader.Has(attributes, key)) { continue; }
            JsonElement value = attributes.GetProperty(key);
            string text = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
            if (text.Length != 0) { Paragraph(writer, labels[key] + ": " + text); }
        }
    }

    private void Diagram(XmlWriter writer, JsonElement attributes)
    {
        warnings.Add("diagram_layout_simplified");
        string kind = DocumentExportReader.Text(attributes, "kind");
        JsonElement[] elements = attributes.GetProperty("elements").EnumerateArray().ToArray();
        Paragraph(writer, labels["diagram"] + ": " + labels[kind], "Heading2");
        foreach (JsonElement element in elements)
        {
            Paragraph(writer, labels["node"] + " " + DocumentExportReader.Text(element, "id") + ": " + DocumentExportReader.Text(element, "label"));
        }
        Paragraph(writer, labels["relations"], "Heading3");
        List<string> edges = [];
        if (kind == "hierarchy")
        {
            foreach (JsonElement element in elements)
            {
                if (DocumentExportReader.Has(element, "parentId")) { edges.Add(DocumentExportReader.Text(element, "parentId") + " → " + DocumentExportReader.Text(element, "id")); }
            }
        }
        else if (kind is "process" or "cycle")
        {
            for (int index = 0; index + 1 < elements.Length; index++) { edges.Add(DocumentExportReader.Text(elements[index], "id") + " → " + DocumentExportReader.Text(elements[index + 1], "id")); }
            if (kind == "cycle") { edges.Add(DocumentExportReader.Text(elements[^1], "id") + " → " + DocumentExportReader.Text(elements[0], "id")); }
        }
        if (edges.Count == 0) { edges.Add(labels["none"]); }
        foreach (string edge in edges) { Paragraph(writer, edge); }
    }

    private void Metadata(XmlWriter writer, PageStudyDataDto study, DocumentExportOptions options)
    {
        if (options.IncludeSources && study.Sources.Count != 0)
        {
            Paragraph(writer, labels["sources"], "Heading1");
            foreach (PageSourceDto source in study.Sources)
            {
                Paragraph(writer, source.Title, "Heading2");
                Field("id", source.Id.ToString("D")); Field("kind", labels[source.Kind]); Field("title", source.Title);
                Field("authors", source.Authors); Field("publisher", source.Publisher);
                Field("year", source.PublicationYear?.ToString(CultureInfo.InvariantCulture) ?? "");
                if (source.Url.Length != 0) { DocumentExportReader.SafeUri(source.Url); }
                Field("url", source.Url); Field("doi", source.Doi); Field("pages", source.Pages);
                Field("accessed", source.AccessedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "");
                if (options.IncludeSourceNotes) { Field("notes", source.Notes); }
            }
        }
        if (options.IncludeProgress)
        {
            Paragraph(writer, labels["progress"], "Heading1"); Field("status", labels[study.Progress.Status]);
            Field("percent", Number(study.Progress.Percent) + "%");
            Field("nextReview", study.Progress.NextReviewDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "");
            Field("lastReview", study.Progress.LastReviewedAt?.ToString("O", CultureInfo.InvariantCulture) ?? "");
        }
        void Field(string key, string value) { if (value.Length != 0) { Paragraph(writer, labels[key] + ": " + value); } }
    }

    private static void Section(XmlWriter writer, JsonElement attributes, DocumentPageLayout? layout)
    {
        bool letter = DocumentExportReader.OptionalText(attributes, "pageFormat", "a4") == "letter";
        bool landscape = layout is null ? DocumentExportReader.OptionalText(attributes, "pageOrientation", "portrait") == "landscape"
            : layout.WidthUm > layout.HeightUm;
        int width = letter ? 12240 : 11906, height = letter ? 15840 : 16838;
        if (layout is null && landscape) { (width, height) = (height, width); }
        int margin = (int)Math.Round(DocumentExportReader.Number(attributes, "pageMarginMm", 20) * 1440 / 25.4);
        int top = margin, right = margin, bottom = margin, left = margin;
        if (layout is not null)
        {
            width = Twips(layout.WidthUm); height = Twips(layout.HeightUm);
            top = Twips(layout.MarginTopUm); right = Twips(layout.MarginRightUm);
            bottom = Twips(layout.MarginBottomUm); left = Twips(layout.MarginLeftUm);
        }
        Start(writer, "sectPr"); Start(writer, "pgSz"); Attribute(writer, "w", Number(width)); Attribute(writer, "h", Number(height));
        if (landscape) { Attribute(writer, "orient", "landscape"); }
        writer.WriteEndElement(); Start(writer, "pgMar");
        Attribute(writer, "top", Number(top)); Attribute(writer, "right", Number(right));
        Attribute(writer, "bottom", Number(bottom)); Attribute(writer, "left", Number(left));
        Attribute(writer, "header", "0"); Attribute(writer, "footer", "0"); Attribute(writer, "gutter", "0");
        writer.WriteEndElement(); writer.WriteEndElement();
    }

    private static int Twips(int micrometres) => checked((int)Math.Round(micrometres * (1440d / 25400d), MidpointRounding.AwayFromZero));

    private static void Styles(XmlWriter writer)
    {
        Start(writer, "styles");
        Style("Normal", null, 22, false);
        Style("Title", null, 36, true);
        for (int level = 1; level <= 3; level++) { Style("Heading" + Number(level), level - 1, 32 - level * 2, true); }
        Style("Code", null, 20, false);
        writer.WriteEndElement();
        void Style(string name, int? outline, int size, bool bold)
        {
            Start(writer, "style"); Attribute(writer, "type", "paragraph"); Attribute(writer, "styleId", name);
            if (name == "Normal") { Attribute(writer, "default", "1"); }
            Value(writer, "name", name);
            if (name != "Normal") { Value(writer, "basedOn", "Normal"); }
            Start(writer, "pPr");
            if (outline.HasValue) { Value(writer, "keepNext", "1"); }
            Start(writer, "spacing"); Attribute(writer, "after", "120"); writer.WriteEndElement();
            if (outline.HasValue) { Value(writer, "outlineLvl", Number(outline.Value)); }
            writer.WriteEndElement(); Start(writer, "rPr"); Start(writer, "rFonts");
            string font = name == "Code" ? "Consolas" : "Calibri";
            Attribute(writer, "ascii", font); Attribute(writer, "hAnsi", font); writer.WriteEndElement();
            if (bold) { Value(writer, "b", "1"); }
            Value(writer, "sz", Number(size)); writer.WriteEndElement(); writer.WriteEndElement();
        }
    }

    private void NumberingPart(XmlWriter writer)
    {
        Start(writer, "numbering");
        foreach (Numbering definition in numbering)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Start(writer, "abstractNum"); Attribute(writer, "abstractNumId", Number(definition.Id - 1));
            Value(writer, "multiLevelType", "singleLevel");
            Start(writer, "lvl"); Attribute(writer, "ilvl", "0"); Value(writer, "start", Number(definition.Start));
            Value(writer, "numFmt", definition.Format); Value(writer, "lvlText", definition.Format == "bullet" ? "•" : "%1.");
            Value(writer, "lvlJc", "left"); Start(writer, "pPr"); Start(writer, "tabs"); Start(writer, "tab");
            Attribute(writer, "val", "num"); Attribute(writer, "pos", Number(definition.Indent)); writer.WriteEndElement(); writer.WriteEndElement();
            Start(writer, "ind"); Attribute(writer, "left", Number(definition.Indent)); Attribute(writer, "hanging", "240");
            writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement();
        }
        foreach (Numbering definition in numbering)
        {
            Start(writer, "num"); Attribute(writer, "numId", Number(definition.Id)); Value(writer, "abstractNumId", Number(definition.Id - 1)); writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }
}
