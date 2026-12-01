# Offline DOCX export / Esportazione DOCX offline

## English

`DocxExporter.Export(PageDto, DocumentExportOptions?, CancellationToken)` returns an immutable
`BinaryDocumentExportResult` with `.docx`, the standard non-macro MIME type, sorted warning codes,
and `GetBytes()` returning an independent copy. It performs no file, network, storage, process or UI
operation. Native integration is implemented separately by the desktop host; this component owns no
UI.

The DOCX exporter shares the existing strict editor-schema reader, URI checks, study-data validation
and privacy preparation with Markdown/HTML. `IncludeSources` defaults to true; sensitive source
notes require **`IncludeSourceNotes = true`**, and study progress requires
**`IncludeProgress = true`** in all three exporters. Excluded nonempty sections produce warnings.
User content is never translated; generated labels accept only `it` or `en`.

The package contains six fixed OPC parts: content types, package relationships, main document,
document relationships, styles and numbering. XML is written using `XmlWriter`; ZIP uses BCL
`ZipArchive`. There are no macro, OLE, remote-template, external-target, script, field-instruction
or media parts. HTTP(S) links remain validated readable text; consumers may independently
auto-detect plain URLs. Internal note links remain inert GUID references. No external resource is
fetched.

Headings, basic inline marks and allowlisted fonts/colors/sizes, paragraphs, alignment/line spacing,
ordinary and nested lists, code, quotes, simple rectangular tables with column spans, separators and
page breaks have WordprocessingML representations. Checklists use visible `[x]`/`[ ]` text. Tables
with row spans, inconsistent column totals or more than 100 columns become explicit row/cell text
retaining spans and all cell contents. Question/answer blocks always include both parts; diagrams
include node labels/IDs and explicit relationships. Image bytes are not embedded: validated PNG/JPEG
inputs become a localized omission notice plus saved alternative text/title/dimensions. Image
validation retains the existing bounded MIME/base64/signature contract; it is not a raster decoder.

Input JSON is limited to 1 MiB, tree depth 48 and 10,000 nodes. Study data retains its existing 64
KiB limit. Both the **combined uncompressed XML** and the final ZIP are independently bounded to 8
MiB. Cancellation is checked during parsing, traversal, text serialization and package writes.
Invalid UTF-16 is refused by the shared parser; otherwise valid Unicode that XML 1.0 cannot
represent is refused with `unsupported_xml_character`. Nothing is silently replaced or truncated.
Source records and their raw JSON are never modified.

Common warnings remain in use. New codes are `docx_layout_simplified` (always), `docx_links_inert`,
`docx_images_omitted`, `question_answer_layout_simplified`, and the shared privacy warning
`source_notes_omitted`. Existing mapped errors remain unchanged, with the XML-specific addition
above. Warnings are a required caller review surface, not a promise of complete fidelity.

This is a readable exchange document, **not a native backup**, a round-trip importer or a guarantee
of Word pagination. ZIP/XML tests establish package structure and preserved text; Word/LibreOffice
rendering and assistive-technology behavior have not been interactively qualified. No Office SDK or
converter is installed or invoked.

Primary format references consulted:
[ECMA-376](https://ecma-international.org/publications-and-standards/standards/ecma-376/) (Part 2
OPC, 5th edition 2021),
[Microsoft package structure](https://learn.microsoft.com/en-us/office/open-xml/general/how-to-create-a-package),
[WordprocessingML structure](https://learn.microsoft.com/en-us/office/open-xml/word/structure-of-a-wordprocessingml-document),
[tables](https://learn.microsoft.com/en-us/office/open-xml/word/how-to-insert-a-table-into-a-word-processing-document),
[numbering instances](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.numberinginstance?view=openxml-3.0.1).
These describe the format; this implementation uses only BCL rather than the SDK shown in some
examples.

## Italiano

`DocxExporter.Export(PageDto, DocumentExportOptions?, CancellationToken)` restituisce un
`BinaryDocumentExportResult` immutabile con `.docx`, MIME standard senza macro, codici di avviso
ordinati e `GetBytes()` che restituisce una copia indipendente. Non esegue operazioni su file, rete,
archivio, processi o interfaccia. Il collegamento nativo è implementato separatamente nell'host
desktop; questo componente non possiede UI.

DOCX condivide con Markdown/HTML il parser rigoroso dello schema editor, i controlli URI, la
validazione dei dati di studio e la preparazione per la privacy. `IncludeSources` vale true per
default; le note sensibili delle fonti richiedono **`IncludeSourceNotes = true`**, il progresso
richiede **`IncludeProgress = true`** in tutti e tre gli exporter. Le sezioni non vuote escluse
producono avvisi. Il contenuto utente non viene tradotto; le etichette generate ammettono soltanto
`it` o `en`.

Il pacchetto contiene sei parti OPC fisse: tipi di contenuto, relazioni del pacchetto, documento
principale, relazioni del documento, stili e numerazione. XML usa `XmlWriter`; ZIP usa `ZipArchive`
della BCL. Non sono presenti macro, OLE, template remoti, destinazioni esterne, script, istruzioni
di campo o parti multimediali. I collegamenti HTTP(S) restano testo leggibile validato; il programma
che apre il documento potrebbe riconoscere autonomamente URL testuali. I rimandi interni alle note
restano riferimenti GUID inerti. Nessuna risorsa esterna viene caricata.

Sono rappresentati con WordprocessingML titoli, stili di testo di base e font/colori/dimensioni
ammessi, paragrafi, allineamento/interlinea, liste anche annidate, codice, citazioni, tabelle
rettangolari semplici con estensioni orizzontali, separatori e interruzioni di pagina. Le checklist
usano testo visibile `[x]`/`[ ]`. Tabelle con estensioni verticali, numero di colonne incoerente o
oltre 100 colonne diventano testo esplicito per riga/cella, conservando estensioni e contenuti.
Domande e risposte sono sempre entrambe presenti; i diagrammi riportano etichette/ID dei nodi e
relazioni esplicite. Le immagini non sono incorporate: gli input PNG/JPEG validati producono un
avviso localizzato con testo alternativo/titolo/dimensioni salvati. Resta il contratto esistente di
validazione limitata MIME/base64/firma: non è un decoder raster.

JSON è limitato a 1 MiB, profondità 48 e 10.000 nodi. I dati di studio conservano il limite di 64
KiB. La **somma delle parti XML non compresse** e il ZIP finale sono limitati separatamente a 8 MiB.
La cancellazione viene verificata durante parsing, visita, serializzazione del testo e scrittura del
pacchetto. UTF-16 invalido viene rifiutato dal parser condiviso; Unicode altrimenti valido ma non
rappresentabile in XML 1.0 viene rifiutato con `unsupported_xml_character`. Nessuna sostituzione o
troncamento silenzioso. I record sorgente e i relativi JSON originali restano invariati.

Restano gli avvisi comuni. I nuovi codici sono `docx_layout_simplified` (sempre),
`docx_links_inert`, `docx_images_omitted`, `question_answer_layout_simplified` e l'avviso privacy
condiviso `source_notes_omitted`. Gli errori mappabili esistenti restano invariati con l'aggiunta
XML sopra descritta. Gli avvisi devono essere sottoposti alla revisione del chiamante e non
promettono fedeltà completa.

È un documento leggibile di scambio, **non un backup nativo**, un importatore di ritorno o una
garanzia di paginazione Word. I test ZIP/XML verificano struttura e conservazione del testo; resa
Word/LibreOffice e tecnologie assistive non sono state qualificate in modo interattivo. Nessun SDK
Office o convertitore viene installato o avviato.

Riferimenti primari consultati:
[ECMA-376](https://ecma-international.org/publications-and-standards/standards/ecma-376/) (Parte 2
OPC, quinta edizione 2021),
[struttura del pacchetto Microsoft](https://learn.microsoft.com/en-us/office/open-xml/general/how-to-create-a-package),
[struttura WordprocessingML](https://learn.microsoft.com/en-us/office/open-xml/word/structure-of-a-wordprocessingml-document),
[tabelle](https://learn.microsoft.com/en-us/office/open-xml/word/how-to-insert-a-table-into-a-word-processing-document),
[istanze di numerazione](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.numberinginstance?view=openxml-3.0.1).
Descrivono il formato; questa implementazione usa soltanto BCL invece dell'SDK mostrato in alcuni
esempi.
