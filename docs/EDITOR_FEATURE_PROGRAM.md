# Editor feature program / Programma funzionale editor

## English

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
| Physical page             | Opt-in document format 2, 18 presets, custom dimensions and four independent margins. Legacy notes remain format 1 until a genuinely different geometry is explicitly applied.                                    | Consumer/PDF visual qualification, mirror margins/gutter and dedicated margin galleries.                                                                                                         |
| Sections and columns      | Contract analysis completed; existing explicit page break retained.                                                                                                                                               | Section model, one/two/three and asymmetric columns, section breaks and line numbering/hyphenation.                                                                                              |
| Headers and footers       | Version/geometry foundation and preservation qualification prepared.                                                                                                                                              | Editable header/footer content, first/odd/even rules and page fields; faithful screen/PDF/DOCX output.                                                                                           |
| Shapes and text objects   | Existing guided process/cycle/hierarchy/list diagrams.                                                                                                                                                            | Primitive shapes, arrows, text boxes, WordArt/drop caps, positioning and wrapping.                                                                                                               |
| Equations                 | Unicode symbols, subscript and superscript are available.                                                                                                                                                         | Inert typed equation model/editor, fractions/roots/scripts, rendering and export. Symbols alone are not an equation editor.                                                                      |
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

## Italiano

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
| Foglio fisico                | Formato documento 2 attivato esplicitamente, 18 formati, misure custom e quattro margini indipendenti. Le note 1 restano tali finché non viene applicata una geometria diversa.                                                             | Verifica visiva PDF/consumer, margini speculari/rilegatura e gallerie margini.                                                                    |
| Sezioni e colonne            | Analisi contratti completata; interruzione pagina esplicita esistente.                                                                                                                                                                      | Modello sezioni, colonne anche asimmetriche, interruzioni sezione, numeri di riga e sillabazione.                                                 |
| Intestazioni e piè di pagina | Fondazione geometria/versione e qualifica della conservazione preparate.                                                                                                                                                                    | Contenuti editabili, regole prima/pari/dispari e campi pagina, resa schermo/PDF/DOCX.                                                             |
| Forme e oggetti testo        | Diagrammi guidati processo/ciclo/gerarchia/elenco esistenti.                                                                                                                                                                                | Primitive, frecce, caselle di testo, WordArt/capolettera, posizionamento e avvolgimento.                                                          |
| Equazioni                    | Simboli, apice e pedice disponibili.                                                                                                                                                                                                        | Modello/editor equazioni inerte, frazioni/radici/script, rendering ed export. I simboli non sostituiscono un editor di equazioni.                 |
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

## Popup qualification checkpoint / Checkpoint popup — 2026-12-02

EN: Preview.16 converts every currently active expanding ribbon form into a nonmodal bounded
floating popup. Aa keeps its accepted compact menu. Future rich-object controllers remain
unregistered/private and must follow the same popup policy before activation.129 active editor cases
pass; actual popup rendering, screen-reader use and print remain separate checks.

IT: La preview.16 converte ogni modulo espandibile attualmente attivo in un popup flottante non
modale limitato alla finestra. Aa conserva il menu accettato. I controller oggetti futuri restano
privati/non registrati e dovranno seguire la stessa regola prima dell'attivazione.129 casi editor
attivi verdi; resa reale, lettore schermo e stampa restano prove separate.
