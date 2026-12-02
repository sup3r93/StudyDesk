# Editor feature program / Programma funzionale editor

## English

### Current rich-document candidate

The private candidate includes equations, five in-flow drawings and expandable text boxes. This is
one block of the requested program, prepared for review and a possible preview.19, not a published
release or a complete Word-equivalent editor.

On 2026-12-01 the owner requested all three groups discussed after the Word references: text,
insertion and page layout. The ZIP contains 26 images: four Italian/dark StudyDesk .12 ribbon crops
and 22 Word references. The four application crops confirm readable icons and separate named groups;
they do not prove keyboard behavior, table context, narrow overflow or printing. No owner image is
included in this repository. The detailed 85-item reference matrix and original image inventory
remain in the coordinator's private evidence directory.

This program remains open. A command is complete only with its model, persistence, rejection
handling, export/print treatment and real interface qualification. Buttons alone do not count.

| Area                      | Implemented draft and current checks                                                                                                                                                                              | Remaining work                                                                                                                                                                                   |
| ------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Text                      | Existing marks, fonts, alignment, lists, styles and find/replace; font grow/shrink, Select all, five case modes and visual format capture/application. Font commands preserve mixed runs and future typing marks. | Richer style definitions/gallery, paragraph indents/spacing, borders/shading and nonprinting marks.                                                                                              |
| Tables                    | Existing editing/merge/split; new keyboard-operable 8×6 quick grid, explicit 1–20 rows/columns and optional header.                                                                                               | Resizing and richer table styles, text conversion and drawing; spreadsheet objects are a separate integration.                                                                                   |
| Symbols and date          | 41 whitelisted literal Unicode symbols; shared IT/EN date formatter and ordinary editable date/date-time text.                                                                                                    | Rich symbol search and automatic updating date fields.                                                                                                                                           |
| Cover pages               | Two original editable simple/academic covers, prepended without replacing the body.                                                                                                                               | User template catalog, removal/update identity and section-specific first-page settings.                                                                                                         |
| Physical page             | Opt-in document format 2, 18 presets, custom dimensions and four independent margins. Legacy notes remain unchanged on load; different geometry opts into 2, retained rich insertion into 3.                      | Consumer/PDF visual qualification, mirror margins/gutter and dedicated margin galleries.                                                                                                         |
| Sections and columns      | Contract analysis completed; existing explicit page break retained.                                                                                                                                               | Section model, one/two/three and asymmetric columns, section breaks and line numbering/hyphenation.                                                                                              |
| Headers and footers       | Version/geometry foundation and preservation qualification prepared.                                                                                                                                              | Editable header/footer content, first/odd/even rules and page fields; faithful screen/PDF/DOCX output.                                                                                           |
| Shapes and text objects   | Existing guided diagrams plus candidate rectangle/ellipse/triangle/line/arrow, complete captions and expandable text boxes.                                                                                       | Live object qualification, free positioning/wrapping, WordArt/drop caps and richer galleries.                                                                                                    |
| Equations                 | Candidate closed typed grammar, controlled MathML with readable fallback and structural DOCX OMML; no evaluation.                                                                                                 | Real CEF/Word/print/accessibility qualification, richer syntax and consumer fidelity; no full LaTeX/Word claim.                                                                                  |
| Images and media          | Existing validated local PNG/JPEG insertion.                                                                                                                                                                      | Image sizing/cropping/layout, local icon/illustration galleries, charts and any remote-media integration.                                                                                        |
| Navigation and references | Existing internal note links, source metadata and heading outline.                                                                                                                                                | In-document bookmarks, cross references, comments, generated contents/index and command search.                                                                                                  |
| View                      | Existing read/edit modes, fit width, explicit zoom and heading outline.                                                                                                                                           | Rulers/grid, focus/continuous/web views, multiple pages, split/multiple windows and synchronized scroll.                                                                                         |
| External services         | No new external dependency or service is added by this phase.                                                                                                                                                     | Speech, grammar services, executable add-ins/macros, SharePoint and electronic signatures require their own contracts and dependency/privacy review. They are not emulated by unrelated buttons. |

### Versioned physical geometry

`doc.attrs.documentFormatVersion = 2` requires a closed `layout` with six finite integer values in
micrometers: `widthUm`, `heightUm`, `marginTopUm`, `marginRightUm`, `marginBottomUm`,
`marginLeftUm`. Dimensions are 50,000–600,000; margins are 0–100,000; each remaining content axis is
at least 20,000. The legacy format/orientation/uniform-margin attributes remain validated
compatibility data but are not authoritative in format 2. Absent version/layout means format 1;
null, explicit 1 and unsupported versions are not interpreted. Existing raw JSON is preserved until
a real edit. Identical geometry is a no-op, including for format 1.

Renderer, native validation and readable export must agree. New clients require the server
capability `rich-document-layout-v2` before sending format-2 content; positive/duplicate upsert,
trash and restore receipts must retain the proposed raw content, with bounded witnesses checked
before snapshot return/ack. An older server must leave local pending work intact. No production
server, real profile or database is upgraded by development tests.

The preventive Daybreak report is `01a23383-a9b3-7422-8c78-1cb2bf7711a6`. Synthetic preservation
qualification executed 41 storage/server assertions and 21 editor assertions before activation;
these are private probes, not additional repository test cases. The new schema/policy/export delta
passed consolidated tests and final static review (closure `01a233b0-5399-7db1-bc24-8ec53fb519dd`)
after correcting lifecycle receipt coverage. Real pagination, PDF and consumer DOCX layout remain
separate from structural tests. Native Chromium print-margin support is documented by
[Chrome for Developers](https://developer.chrome.com/blog/print-margins); that documentation does
not substitute for testing the packaged application.

### Explicit rich-object format 3

Format 3 requires the same closed six-field layout as format 2. A retained rich insertion promotes
content and version atomically in one Undo step; opening, locale/zoom, previews, rejected input and
no-op do not promote. Geometry edits retain version 3. Formats 1/2 reject rich nodes without
dropping unsupported raw content or silently normalizing it.

The inert grammar includes letters/numbers, arithmetic/comparisons, grouping, fractions, roots,
scripts, selected Greek/sum/integral symbols, postfix factorial and one-argument
sin/cos/tan/log/ln/exp. It has no implicit multiplication, evaluation, arbitrary calls, HTML, URL,
MathML or SVG stored from the user. Source and typed AST are validated together; the view generates
controlled MathML and plain-text fallback. This is not a complete LaTeX or Word equation language.

Rectangle, ellipse, triangle, line and arrow are original controlled SVG generated from validated
geometry/colors, in flow with complete captions. Text boxes keep ordinary structured content, may
contain equations/drawings and expand with the body; updating dimensions/appearance preserves all
children. Nested boxes, guided diagrams, question/answer and page breaks inside them are rejected.
No arbitrary SVG import, floating placement or surrounding text wrap is added. Insert/Update use one
localized key for text, title and accessible name; the actual DOM check remains a Runtime gate.

Strict raw UTF-8 is limited to 1 MiB. Only format 3 adds the aggregate 10,000 bound: document nodes
plus every equation AST occurrence. Document depth is 48; each equation allows 2,048 UTF-8 source
bytes, 256 AST nodes and depth 12. Drawing text allows 2,000 Unicode scalars. No new aggregate
rejection is imposed on supported format-1/2 legacy documents.

Format-3 synchronization requires both `rich-document-layout-v2` and `rich-document-objects-v3`.
Bounded raw witnesses cover lifecycle writes/receipts and snapshots before atomic import/ack. Only
the current saved page is checked before pending operations freeze; other queued intents are checked
before their POST and remain intact/unacknowledged if refused. No server is deployed, profile
activated or existing note automatically migrated. Native library search and the internal-link graph
interpret supported rich content; editor Find/Replace still does not select or replace
equation/drawing payload attributes.

Markdown retains textual meaning, HTML generates controlled MathML with readable fallback and
shapes, and DOCX writes structured OMML plus text/source for equations. DOCX drawings become
labelled full text, while text boxes keep their body with frame/layout warnings. Native JSON remains
the full-fidelity representation. Word/LibreOffice, pagination, print/PDF and assistive-technology
output are not qualified by XML/model tests.

Earlier inputs have 696 selected xUnit and 194 distinct Node cases, reported separately. New
Host/Runtime compilation succeeds with zero warnings/errors; no local Runtime is run. Daybreak
composition report `01a23730-befd-7560-bc2d-79b2305f99a9` has no concrete finding in its scope.
Eleven required rich Runtime flags await isolated Windows CI in draft PR #6. Previous .18 `2141ee0`
CI `46896954760` is green but contains no rich objects. True process restart, DOM/paste/focus,
high-DPI and live assistive-technology checks remain open, along with every unimplemented matrix
item.

## Italiano

### Candidata ricca attuale

La candidata privata comprende equazioni, cinque forme nel flusso e caselle espandibili: è un blocco
del programma da rivedere per una possibile preview.19, non un rilascio o un equivalente Word
completo.

Il 01/12/2026 il proprietario ha richiesto tutti e tre i gruppi discussi dopo i riferimenti Word:
testo, inserimento e impaginazione. Lo ZIP contiene 26 immagini: quattro ritagli della barra
StudyDesk .12 in italiano/scuro e 22 riferimenti Word. I quattro ritagli confermano icone e gruppi
titolati leggibili; non provano tastiera, contesto tabella, overflow stretto o stampa. Nessuna
immagine del proprietario è inclusa nel repository. Matrice dettagliata di 85 voci e inventario
immagini restano nelle evidenze private del coordinatore.

Il programma resta aperto. Una funzione comprende modello, salvataggio, rifiuti, trattamento di
export/stampa e verifica reale dell'interfaccia; la sola presenza del pulsante non la completa.

| Area                         | Bozza implementata e controlli attuali                                                                                                                                                                                                      | Lavoro ancora necessario                                                                                                                          |
| ---------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------- |
| Testo                        | Formattazione, font, allineamento, liste, stili e ricerca esistenti; aumenta/riduci carattere, Seleziona tutto, cinque modi maiuscole/minuscole e copia/applica formato visivo. Conservati tratti misti e formato della digitazione futura. | Stili più completi, rientri/spazi dei paragrafi, bordi/sfondo e caratteri non stampabili.                                                         |
| Tabelle                      | Modifica/unisci/dividi esistenti; nuova griglia rapida 8×6 da tastiera, 1–20 righe/colonne e intestazione facoltativa.                                                                                                                      | Ridimensionamento, stili, conversione testo e disegno; oggetti foglio di calcolo come integrazione separata.                                      |
| Simboli e data               | 41 simboli Unicode letterali; formatter IT/EN condiviso e data/data-ora come testo modificabile.                                                                                                                                            | Ricerca simboli e campi data automatici.                                                                                                          |
| Frontespizi                  | Due modelli originali modificabili, essenziale/universitario, inseriti senza sostituire il corpo.                                                                                                                                           | Catalogo personale, identità per rimozione/aggiornamento e impostazioni prima pagina per sezione.                                                 |
| Foglio fisico                | Formato documento 2 attivato esplicitamente, 18 formati, misure custom e quattro margini indipendenti. Nessun cambio al caricamento: geometria diversa attiva 2, inserimento ricco trattenuto attiva 3.                                     | Verifica visiva PDF/consumer, margini speculari/rilegatura e gallerie margini.                                                                    |
| Sezioni e colonne            | Analisi contratti completata; interruzione pagina esplicita esistente.                                                                                                                                                                      | Modello sezioni, colonne anche asimmetriche, interruzioni sezione, numeri di riga e sillabazione.                                                 |
| Intestazioni e piè di pagina | Fondazione geometria/versione e qualifica della conservazione preparate.                                                                                                                                                                    | Contenuti editabili, regole prima/pari/dispari e campi pagina, resa schermo/PDF/DOCX.                                                             |
| Forme e oggetti testo        | Diagrammi guidati esistenti e candidata con rettangolo/ellisse/triangolo/linea/freccia, didascalie complete e caselle espandibili.                                                                                                          | Qualifica reale oggetti, posizionamento/avvolgimento libero, WordArt/capolettera e gallerie più ampie.                                            |
| Equazioni                    | Candidata con grammatica tipizzata chiusa, MathML controllato e testo di riserva, OMML strutturale DOCX; nessuna esecuzione.                                                                                                                | Qualifica CEF/Word/stampa/accessibilità, sintassi più ampia e fedeltà nel consumer; nessuna promessa LaTeX/Word completa.                         |
| Immagini e media             | Inserimento locale PNG/JPEG validato già presente.                                                                                                                                                                                          | Misure/ritaglio/layout immagini, gallerie locali, grafici e integrazioni remote.                                                                  |
| Navigazione e riferimenti    | Collegamenti tra appunti, metadati fonti e indice titoli esistenti.                                                                                                                                                                         | Segnalibri nel documento, riferimenti incrociati, commenti, sommario/indice generati e ricerca comandi.                                           |
| Vista                        | Lettura/modifica, adatta larghezza, zoom e indice esistenti.                                                                                                                                                                                | Righelli/griglia, focus/vista continua/web, più pagine, split/più finestre e scroll sincrono.                                                     |
| Servizi esterni              | Nessuna dipendenza o servizio esterno aggiunto in questa fase.                                                                                                                                                                              | Voce, grammatica, add-in/macro eseguibili, SharePoint e firme richiedono contratti e review dedicati; non vengono simulati con pulsanti estranei. |

La geometria 2 usa sei interi in micrometri: lati 50–600 mm, margini 0–100 mm e area utile minima
20×20 mm. I campi legacy restano validati ma non determinano il layout 2. Versione/layout assenti
significano formato 1; null, versione 1 esplicita e versioni sconosciute non vengono interpretati.
Raw conservato finché non si modifica davvero; geometria identica non promuove la nota. Renderer,
policy nativa ed export devono concordare. La capability server `rich-document-layout-v2` precede
l'invio; le ricevute positive/duplicate upsert, cestino e ripristino devono conservare il raw; prove
limitate vengono controllate prima di restituire/confermare lo snapshot. Con server precedente
restano le modifiche locali pendenti. Nessun aggiornamento di server operativo, profilo o database
reale durante le prove.

Audit preventivo Daybreak e prove sintetiche sono distinti dalla qualifica finale del delta: 41
asserzioni storage/server e 21 editor prima dell'attivazione, senza sommarle ai test del repository.
Build/test e chiusura statica del delta sono registrati nel checkpoint .13; restano le prove reali
di paginazione, PDF e DOCX nel consumer. La
[documentazione Chromium](https://developer.chrome.com/blog/print-margins) descrive i margini di
stampa, ma non sostituisce le prove dell'applicazione inclusa nel pacchetto.

## Formato 3 esplicito e limiti della candidata

Richiede gli stessi sei campi geometrici chiusi del 2. Inserimento trattenuto e promozione sono
atomici in un solo Annulla; apertura, lingua/zoom, anteprime, errori e no-op non promuovono la nota.
Una modifica geometrica in 3 conserva 3. I formati 1/2 rifiutano i nodi nuovi senza eliminare o
normalizzare raw non supportato.

Grammatica inerte per numeri/lettere, operatori/confronti, gruppi, frazioni, radici, apici/pedici,
simboli previsti, fattoriale postfix e sin/cos/tan/log/ln/exp a un argomento. Niente moltiplicazione
implicita, valutazione, chiamate arbitrarie o markup/URL salvato. Sorgente e AST vengono validati
insieme; la vista genera MathML controllato e testo di riserva. Non è LaTeX o Word completo.

Rettangolo, ellisse, triangolo, linea e freccia sono SVG originali generati da dati
geometrici/colori validati, nel flusso con didascalia completa. Le caselle conservano il corpo
strutturato, anche con equazioni/forme, e crescono; modificarne cornice e misure conserva i figli.
Vietati caselle annidate, diagrammi guidati, domande/risposte e interruzioni pagina al loro interno.
Nessun SVG arbitrario importato, posizionamento flottante o testo avvolto attorno alle forme. Testo,
titolo e nome accessibile Inserisci/Aggiorna usano la stessa chiave localizzata; il DOM reale resta
da provare.

Raw UTF-8 rigoroso massimo 1 MiB; solo il 3 aggiunge il totale 10.000 tra nodi documento e
occorrenze AST delle equazioni. Profondità documento 48; formula con sorgente 2.048 byte UTF-8, 256
nodi AST e profondità 12. Testo forma massimo 2.000 scalari Unicode. Il limite aggregato nuovo non
viene applicato retroattivamente alle note 1/2 supportate.

Sincronizzare il 3 richiede entrambe `rich-document-layout-v2` e `rich-document-objects-v3`. Prove
raw limitate coprono operazioni/ricevute e snapshot prima di import/conferme atomici. Solo la pagina
corrente salvata è controllata prima di congelare la coda; gli altri intenti sono controllati prima
del proprio POST e restano integri/non confermati in caso di rifiuto. Nessuna distribuzione server,
attivazione profilo o migrazione automatica. Ricerca nativa e grafo interpretano il contenuto
supportato; Trova/Sostituisci nell'editor non seleziona gli attributi delle equazioni/forme.

Markdown conserva significato testuale; HTML genera MathML con testo di riserva e forme controllate;
DOCX usa OMML strutturale più testo/sorgente per le equazioni. In DOCX le forme diventano testo
completo etichettato e le caselle conservano il corpo con avvisi di semplificazione della cornice.
JSON nativo resta la rappresentazione completa. Word/LibreOffice, paginazione, stampa/PDF e
tecnologie assistive non sono qualificati dalle sole prove XML/modello.

696 xUnit selezionati precedenti e 194 Node distinti restano conteggi separati. Host/Runtime della
candidata compilano con zero avvisi/errori; nessun Runtime locale eseguito. Review statica Daybreak
citata sopra senza rilievi nel perimetro letto. Undici flag obbligatori attendono la CI Windows
isolata della PR #6. La CI verde .18 `2141ee0` non comprende oggetti ricchi. Restano aperti vero
riavvio di processo, DOM/incolla/focus, alta densità, tecnologie assistive e tutte le altre voci non
implementate della matrice.

## Historical popup qualification / Qualifica popup precedente — 2026-12-02

EN: Preview.16 converts every currently active expanding ribbon form into a nonmodal bounded
floating popup. Aa keeps its accepted compact menu. Future rich-object controllers remain
unregistered/private and must follow the same popup policy before activation.129 active editor cases
pass; actual popup rendering, screen-reader use and print remain separate checks.

IT: La preview.16 converte ogni modulo espandibile attualmente attivo in un popup flottante non
modale limitato alla finestra. Aa conserva il menu accettato. I controller oggetti futuri restano
privati/non registrati e dovranno seguire la stessa regola prima dell'attivazione.129 casi editor
attivi verdi; resa reale, lettore schermo e stampa restano prove separate.
