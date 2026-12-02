# StudyDesk project status / Stato del progetto

Updated: 2026-12-02. Integration branch: `feat/study-workspace-and-design`; the consolidated
follow-up belongs to [draft PR #6](https://github.com/sup3r93/StudyDesk/pull/6). Portable preview.19
is ready at `artifacts/StudyDesk-0.2.0-preview.19-20261202`, qualified by isolated Windows CI and
static staging checks. It is not a release, installation, merge, server deployment or completion of
the Word feature program. Earlier sections retain their historical scope and test results.

## Preview.19 qualified checkpoint / Checkpoint preview.19 qualificato

Preview.19 integrates opt-in document format 3: typed equations, five in-flow drawings and
expandable text boxes with preserved body content. It retains format-2 six-field page geometry.
Opening, previewing, language/zoom changes and rejected input do not upgrade a note; retained
insertion and its upgrade are one Undo step. The
[editor feature program](docs/EDITOR_FEATURE_PROGRAM.md) describes the bounded feature set and the
unfinished Word-reference program.

[CI 21 / run 46928382766](https://github.com/sup3r93/StudyDesk/actions/runs/46928382766) passed on
`6c2c56f6e00ab0acd51ef240fecd74431161b7ba`. All eleven `richFlags`, `richObjectsVerified`,
`richRowsReopenedVerified`, `richCloseLifecycleVerified`, `autosaveVerified` and `reopenedVerified`
are true in the ordinary isolated Windows run. The separate `--reject-editor-factory` scenario also
passed. This covers actual format-3 CEF rendering, IT/EN object names, popup behavior, autosave,
oversized IPC rejection, native close and a new SQLite connection. CEF keyboard/mouse events are not
Windows input; `richProcessRestartExecuted=false` remains explicit.

All four mandatory jobs passed. CI 21 used `workflow_dispatch` because PR `synchronize` did not
start a run, so Dependency review was skipped as expected. That job passed in preceding PR CI 20
(run `46925100847`); CI 20 overall failed on the drawing Undo comparison. Only two Runtime files
changed afterwards, with no dependency change. Root verified CI 21 logs: Node 194, Core 747, UI 582
and the remaining mandatory suites passed. These are separate counts, not a combined total or
additional cases added to earlier runs.

Staging validates 285 files and 438,223,465 bytes; launcher/updater/uninstaller diagnostics and
uninstall plan each exit 0. These are static layout/hash and read-only CLI checks, not installation
or maintenance qualification; hashes do not authenticate a release. Source binding compared 579
files and ties product Host `79412fd27e74216583d9e8802c74a3d96c6ddbc1` to qualification head
`6c2c56f6e00ab0acd51ef240fecd74431161b7ba`, with only test/import differences and unchanged lock
content with different line endings. Preview.18 remains unchanged; its green run
[46896954760](https://github.com/sup3r93/StudyDesk/actions/runs/46896954760) excludes rich objects.

La preview portabile .19 è pronta nel percorso sopra. Integra il formato 3 esplicito: equazioni
tipizzate, cinque forme nel flusso e caselle espandibili che conservano il corpo, con la geometria a
sei campi del 2. Apertura, anteprima, lingua/zoom ed errori non promuovono la nota; inserimento
trattenuto e promozione hanno un solo Annulla.

CI 21 sul commit indicato è verde: nel run Windows isolato sono veri tutti gli undici `richFlags`,
`richObjectsVerified`, `richRowsReopenedVerified`, `richCloseLifecycleVerified`, `autosaveVerified`
e `reopenedVerified`; anche il caso separato `--reject-editor-factory` è superato. Il perimetro
comprende CEF formato 3 reale, nomi IT/EN, popup, autosave, rifiuto IPC eccessivo, chiusura nativa e
nuova connessione SQLite. Gli eventi CEF non sono input Windows; resta
`richProcessRestartExecuted=false`, senza vero riavvio del processo.

I quattro job obbligatori sono superati. CI 21 usa `workflow_dispatch` perché `synchronize` della PR
non ha avviato il run; Dependency review saltato è atteso. Quel job era verde nella precedente CI 20
della PR (run `46925100847`), fallita nel complesso sul confronto Annulla della forma. Dopo sono
cambiati soltanto due file Runtime, senza dipendenze. Root ha verificato nei log CI 21 Node 194,
Core 747, UI 582 e le altre suite obbligatorie superate: conteggi separati, senza somma fra suite o
run.

Staging valido: 285 file e 438.223.465 byte; diagnostiche launcher/updater/uninstaller e piano di
disinstallazione con uscita 0. Sono controlli statici layout/hash e CLI di sola lettura, non prove
di installazione o manutenzione; gli hash non autenticano un rilascio. Il confronto di 579 file
collega il prodotto Host `79412fd` al commit qualificato `6c2c56f`, con sole differenze test/import
e terminatori di riga del lock, senza variazioni del contenuto dipendenze. La .18 resta intatta.

Visual appearance, high-DPI, physical keyboard, screen readers, Word/LibreOffice, print/PDF and true
CEF process restart remain manual or separate qualification gates. The complete Word-reference
program remains open. This portable preview is not a release, installation, merge or deployment; no
new external dependency or automatic migration is introduced.

Restano aperti verifica visiva, alta densità, tastiera fisica, lettori di schermo, Word/LibreOffice,
stampa/PDF e vero riavvio CEF. Il programma completo ispirato a Word resta aperto. Questa anteprima
portabile non è rilascio, installazione, merge o distribuzione; nessuna nuova dipendenza esterna o
migrazione automatica.

The separate server depth correction follows Daybreak audit `01a237a8-ea9f-7e72-9858-a9ce3bbf997f`
and static closure `01a237bd-85d6-73b0-8ec8-e6269bd81ca3`. The generic syntax reader now explicitly
permits JSON depth 128, including legacy/generic JSON, while retaining the two-MiB UTF-8 limit,
object root and exact raw note strings. Before publication, strict builds and 13 SQLite cases plus
three pure native policy cases passed separately. They cover supported deep documents, lifecycle
receipts/snapshots, depth/byte refusals without cursor/version changes, the exact byte limit and
immutable earlier invalid receipts. Reusing an earlier rejected operation still returns that
rejection; an eligible retry needs a new operation identity. Full repository CI remains a merge
gate. This server source correction changes no preview.19 Host binary, installed profile or running
server.

La correzione separata della profondità server segue l'audit Daybreak
`01a237a8-ea9f-7e72-9858-a9ce3bbf997f` e la chiusura statica `01a237bd-85d6-73b0-8ec8-e6269bd81ca3`.
Il lettore sintattico generico ammette esplicitamente profondità JSON 128, anche per JSON
legacy/generico, mantenendo limite UTF-8 di due MiB, radice oggetto e stringhe raw esatte delle
note. Prima della pubblicazione sono passati build rigorosi, 13 casi SQLite e tre casi puri della
policy nativa, conteggiati separatamente. Coprono documenti profondi validi, ricevute/snapshot del
ciclo di vita, rifiuti di profondità/byte senza avanzare cursore/versione, limite di byte esatto e
ricevute invalid precedenti immutabili. Riutilizzare un'operazione già rifiutata restituisce ancora
quel rifiuto; un nuovo tentativo ammissibile richiede una nuova identità di operazione. La CI
completa resta un gate di merge. Il fix sorgente server non modifica il binario Host .19, profili
installati o server operativi.

## English

### Implemented draft

- Offline SQLite spaces and typed documents, a real folder/subfolder tree, contextual creation,
  search and Home with real statistics. Folders are containers without editable bodies.
- Native dark/light/system appearance, persisted IT/EN preferences, compact top navigation and
  separate Editor, Details, Progress, Sources and Secondary actions tabs.
- Four-panel Tiptap ribbon, formatting/tables/find, blank study templates, bounded PNG/JPEG
  insertion, editable guided diagrams, manual question/answer blocks, internal GUID links and print
  layout. Paper settings and breaks persist; zoom and answer reveal are presentation only.
- An optional document outline in editing and reading modes: bounded real heading positions,
  page/session/document guards, keyboard list navigation, responsive panel and no printed outline.
- Offline global/per-space link graph with search, isolated notes, zoom/pan and accessible list.
  Bounds are explicit: 400 nodes and 4,000 edges. Search includes saved Q/A and diagram labels.
- Versioned Progress/Sources and immutable item categories survive receipts, clean snapshots,
  restarts and explicit server conflict choices. Capability checks precede freezing work for an
  incompatible server. Native insertion stays guarded through its actual result and durable save.
- Separate offline TO-DO, calendar and exam record in `personal-study.sqlite3`, with conditional
  writes, revisions, reversible trash and task transitions. Date-only events and original timed
  UTC/offset values persist; DST gaps/overlaps are explicit. CFU averages use checked decimals
  without early rounding and remain indicative. **Personal records are not synchronized.**
- Markdown, standalone HTML and DOCX exports use the bounded shared parser and explicit privacy
  choices before creating a new file. DOCX is original framework XML/ZIP code; Word is not embedded.
  Complex layouts and omitted DOCX images have localized warnings. Core source-note and private
  progress defaults are false; the native options separately disclose all selected reference notes.
- Conditional editor saves compare the loaded title/body/hierarchy within the SQLite transaction,
  preserving independent metadata changes. A conflict pauses autosave and offers a durable private
  draft copy before reload. Raw invalid date input is retained. Recovery JSON remains inert and is
  not automatically imported as a note. The serializer preflights input and writes bounded
  Unicode-safe JSON segments.
- Read-only local note revision history: bounded keyset queries, exact encoding-aware payloads and
  two-step size validation in one read transaction. Native paging/preview does not save or reload
  the open draft. Sources/progress and image data are excluded from the limited text preview, not
  deleted from history. Closing drains every outstanding read before releasing the store. No
  restore, pruning, history export or complete synchronized-history claim is introduced.
- Real Updater and Uninstaller tools: shared installation leases, read-only Restart Manager checks,
  independently pinned RSA-PSS bundles, exact inventory removal, journaled activation/recovery and
  explicit uncertain outcomes. Unknown/private files are preserved; no process is forcibly killed.
- Publisher-only PackageTool checks an externally approved source manifest before reading its key,
  streams and re-verifies the signed package and reports ambiguous publication. Production keys are
  neither generated nor bundled. `STUDYDESK_RELEASE_SIGNING_KEY_FILE` is documented in
  `.env.example`.
- Backup.Core creates/verifies private plaintext archives and extracts inert snapshots to a new
  directory. The global Backup dialog provides Create, Verify and Extract with explicit
  destinations. MainWindow reserves writers and captures the current raw draft without saving an
  invalid date; unavailable capture requires deliberate persisted-only confirmation. Cancellation is
  requested without abandoning native work, and uncertain publications/staging remain visible.
  Original autosave state is restored, and no profile, server association or outgoing queue is
  activated. SQLite consistency is per database; absent personal storage is not initialized.

### Structured preview and evidence

`artifacts/StudyDesk-0.2.0-preview.6-20261129` is a new immutable copied preview. Its root contains
README.md, StudyDesk.exe, Updater.exe, Uninstaller.exe and `runtime/` only. All 285 files
(437,349,656 bytes) passed static validation. The three actual root executables passed JSON
`--diagnose`; the uninstaller's read-only plan also passed. Nothing was installed or removed. It
includes the outline, native DOCX, conditional text/draft recovery corrections and the native Backup
command. Earlier preview.3 and preview.2 copies are unchanged. Close an older preview before
manually opening another; no application was launched by this work. The `final` layout profile does
not establish installer/release qualification.

The coordinator independently verified this consolidated checkpoint:

| Check / Verifica                                                                    | Result / Esito       |
| ----------------------------------------------------------------------------------- | -------------------- |
| Complete desktop solution including runtime workflow, compile only                  | Zero warnings/errors |
| Core archive, hierarchy, graph/search, conditional saves, exports and local history | 207/207              |
| Earlier native boundary/theme checkpoint, before the latest recovery/export changes | 239/239              |
| C# launcher/manifest                                                                | 28/28                |
| Python static packaging/staging                                                     | 45/45                |
| Headless editor commands/outline                                                    | 43/43                |
| Maintenance transaction/recovery                                                    | 69/69                |
| Maintenance frontend boundaries                                                     | 36/36                |
| Signed package producer                                                             | 34/34                |
| Personal archive                                                                    | 100/100              |
| Backup engine with owner/DACL and editor recovery envelope checks                   | 71/71                |
| Server storage / HTTP / cross-store synchronization                                 | 65/43/37             |

The coordinator additionally passed an explicit **78-case headless whitelist** after the latest
native integration: Recovery27, Export23, Configuration20 and eight existing settings/association
regressions. All run only helper/SQLite/file/ACL code. Automatic approval review refused an
unfiltered complete UI run because its command did not establish the absence of Window/CEF. That run
was not executed and the earlier 239-case checkpoint is not represented as a fresh full run.

Native backup integration has an additional **65/65** coordinator-run explicit headless group:
BackupOperationService30, BackupDialogState22 and BackupDraftCapture13. The service tests also
passed in a separate linked-source harness, but that is not counted twice. Updated module-policy
packaging28, Python45 and producer34 passed. The backup UI's static audit found no concrete open
finding; actual dialog rendering/focus/close behavior remains unqualified.

After the history audit correction, the coordinator passed the complete **189/189 Core** run and an
explicit **163/163 native headless whitelist**: History28, Backup65, Recovery27, Export23 and
Configuration20. The agent's separate linked-source/Host runs are not additional unique tests. The
earlier 78-case whitelist includes eight settings regressions outside this latest group and is not
summed into 163. The full desktop solution compiled with zero warnings/errors; the runtime workflow
was compiled only. Preview.5 passed static inventory validation and its four explicit CLI
diagnostics without normal application startup.

These counts describe actual runs, not a release qualification. The full-solution build included
Backup.Core and compiled, but did not execute, the real CEF/runtime workflow. Independent server
checks cover the current hierarchy contract.

Disconnected native personal-tool components were rendered with synthetic data, actual App/theme
resources and Window-style font/foreground inheritance in IT/EN, light/dark, compact/wide sizes. No
Window, MainWindow, CEF instance or private profile was created. These are component renderings, not
complete application screenshots or proof of keyboard/screen-reader usability.

### Active integration and security audit

Daybreak Audit Reports precede security corrections. Previous findings in clean item-kind import,
pasted study-node bounds, startup casing, maintenance replacement, producer publication, ambiguous
recovery wording and personal-schema error routing were fixed and independently reviewed.

Follow-up reports closed conditional text saves, backup/native owner/DACL validation and the
recovery serializer memory bound. The native-flow reviews confirmed baseline/commit ordering,
copy-before-reload, review-before-export and backup reservation/cancellation/result ordering. The
outline and DOCX reviews found no concrete defect. These are scoped static reviews, not guarantees
about every application path or real GUI behavior.

The serializer rejects oversized/unrepresentable raw input before JSON allocation and bounds stream
growth during segmented UTF-8 output. The limit remains 4 MiB without truncation; it is a
buffer/output bound, not a claim that the whole managed heap uses only 4 MiB. Raw titles/dates and
source metadata are retained, and partial/failed copies do not authorize reload. Final targeted
Recovery27 tests include exact-limit output, escaping expansion and surrogate boundaries.

Repository Prettier checks, locked restore, desktop build and source secret scan passed. The scan
included tracked/untracked publishable files and printed no secrets. Global C# formatting preserved
all production token values and raw string literals; only import order changed in one test, verified
by reconstructing its token stream. The later serializer correction is an intentional reviewed
functional delta.

| Area                                                 | Current ownership                       |
| ---------------------------------------------------- | --------------------------------------- |
| Backup engine/tests                                  | maintenance_core, frozen after 71 tests |
| DOCX core/native adapter/tests                       | maintenance_frontends, frozen           |
| Conditional save/recovery/serializer UI and tests    | native_ui, frozen                       |
| Integrated candidate, packaging, CI, docs/inventory  | Coordinator                             |
| UX proposals, no filesystem execution                | Chat #2 and Chat #3                     |
| Audit Reports and follow-up review, no source writes | Daybreak                                |

The read-only history increment is integrated and frozen: storage/query/tests (maintenance_core),
dialog/state/presentation/resources (maintenance_frontends), and entry/scheduling tests (native_ui).
Daybreak's medium finding about selecting a BLOB before checking its size was fixed through two
queries in the same established read snapshot and closed in a follow-up report. The UI static audit
found no concrete open defect. This does not bound SQLite's entire native heap or qualify actual
focus/window behavior. See the
[storage contract](desktop/src/StudyDesk.Desktop.Core/Storage/README.md) and
[future migration acceptance gates](docs/MIGRATION_READINESS.md).

Final formatting preserved all 274 C# source token streams apart from ordinary import ordering in
one history presenter; reconstructing that ordering reproduced its exact prior token hash. No
functional or string-literal delta was introduced by formatting. The current secret scan covered 426
tracked/untracked publishable files, with no secrets printed. IT/EN each contain 666 keys, including
36 history keys. No new external dependency was introduced.

Stable entry points include `CreateItemAsync`, `HasStructuredItemsAsync`,
`EnsureItemKindCompatibilityAsync`, `NoteGraph.Create`, `GraphView.SetPages/PageRequested`,
`DocumentExporter.Export`, `DocxExporter.Export`, `SavePageContentAsync`,
`InstallationLease.AcquireApplication/AcquireMaintenance`, `LaunchPlan.Create`, `UpdatePlan.Create`,
`UninstallPlan.Create`, `MaintenanceRecovery.RecoverAsync`, `PackageBuilder.Build` and
`PersonalStudyStore`, `GetPageRevisionsAsync` and `GetPageRevisionAsync`. The bilingual module
READMEs document full signatures and limitations. Backup uses `BackupPlan.Create/ApplyAsync`,
`BackupArchive.Verify` and `RecoveryExtractionPlan.Create/ApplyAsync`; `ActivationAvailable` is
always false.

### Remaining qualification and scope

The owner needs the PC: no GUI, browser input or real application/CEF runtime is launched. Complete
screenshots, real focus/keyboard paths, 125/150/200 percent scaling, Narrator, high contrast and
complex print/PDF behavior remain unqualified. Actual CEF shutdown during maintenance, interrupted
process recovery, clean-PC installation and SDK-10-only/remote CI remain release gates. Local SDK
11.0.100 targets .NET 10/C#14. The copied preview needs global .NET 10 Desktop Runtime x64.

Remaining work includes attachment/media views and transfer, free drawings/charts, formulas,
advanced page objects/columns, qualified PDF/DOCX rendering, recovery import/viewing and safe
profile activation, retention 30/90 days, private personal synchronization, CRDT reconciliation and
reader/editor sharing. Owner-private progress must be protected in every snapshot/receipt/history
before sharing. No clinical facts or unofficial translations are generated. No migration or
Studiario removal precedes verified recovery and an authorized transition.

SQLite notes and backup archives are not encrypted; DPAPI protects device credentials. Replicas do
not replace tested independent backups. No account, email, SMTP, Keycloak, FAQ/support service or AI
feature is included. Problems go to GitHub issues without automatic uploads. The
[dependency report](docs/DEPENDENCIES.md) records actual components: 131 package
identities/versions, 54 in application graphs, now referenced by 28 lockfiles. No new external
library was introduced.

## Italiano

### Bozza implementata

Sono presenti salvataggio offline SQLite, Home con statistiche reali, ricerca e albero autentico di
spazi/cartelle/sottocartelle/documenti. Le cartelle non hanno testo modificabile. Navigazione
compatta, preferenze IT/EN e scuro/chiaro/sistema e cinque schede separano editor e informazioni. Il
ribbon ha quattro pannelli, formattazione, tabelle, trova/sostituisci, modelli vuoti, immagini
limitate, diagrammi guidati modificabili, domande/risposte manuali e collegamenti GUID. Il layout di
stampa conserva impostazioni e interruzioni; zoom e risposte aperte non riscrivono il documento.

L'indice dei titoli, disponibile in modifica e lettura, ha riferimenti protetti contro cambi di
pagina/sessione/documento, navigazione tastiera e pannello adattabile escluso dalla stampa. Il grafo
offline conserva anche appunti isolati, con ricerca/zoom/pan ed elenco alternativo; dichiara i
limiti di 400 nodi e 4.000 archi. Avanzamento/Fonti e categorie mantengono dati e identità anche
attraverso ricevute, snapshot puliti e conflitti; i server incompatibili vengono fermati prima di
congelare operazioni.

TO-DO, calendario e libretto usano un archivio personale separato, con CAS, revisioni, cestino e
storico. Date e offset originali sono conservati, i casi DST sono espliciti e le medie CFU usano
decimali senza arrotondamenti anticipati. **Questi dati sono ancora solo locali e la media è
indicativa.** Markdown/HTML usano parsing limitato, escaping, nessun caricamento remoto e revisione
esplicita prima della creazione del file. DOCX è collegato alla stessa sequenza nativa di revisione
e creazione di un nuovo file, senza incorporare Word; immagini e strutture complesse hanno limiti
dichiarati.

Updater/disinstallatore verificano i pacchetti, coordinano gli accessi, conservano dati privati o
ignoti e dichiarano esiti incerti. Il producer richiede approvazione esterna del manifest prima
della chiave; nessuna chiave di produzione viene generata o distribuita. Backup.Core conserva
database, revisioni, code, shadow e recuperi, con bozze soltanto se fornite. Produce archivi privati
**in chiaro**, con consistenza per database. L'estrazione è inerte: nessun profilo o invio viene
attivato. Il comando Backup è collegato all'interfaccia desktop; l'attivazione del recupero resta
separata.

### Pacchetto, prove e lavori aperti

La nuova copia `StudyDesk-0.2.0-preview.6-20261129` contiene alla radice README.md e i tre
eseguibili, con il resto sotto `runtime/`. Verificati 285 file (437.349.656 byte), le diagnostiche
JSON dei tre programmi e il piano sola lettura di disinstallazione, senza installare o rimuovere
nulla. Comprende indice, DOCX, protezioni di concorrenza/recupero, il comando Backup e la cronologia
locale in sola lettura. Le precedenti anteprime restano invariate. Prima di aprire manualmente la
nuova anteprima chiudi quella precedente. Il profilo `final` indica il layout, non installer o
rilascio.

Il dialogo Backup crea, verifica ed estrae in una nuova cartella senza attivare profili o code. La
cattura conserva input grezzi e date invalide; il fallback ai soli dati già salvati richiede scelta
esplicita. L'annullamento attende il worker reale, gli esiti incerti e lo staging conservato restano
indicati. Autosave torna allo stato precedente e i writer dell'app restano sospesi durante il
percorso. L'archivio è in chiaro e coerente per singolo database, non un'istantanea atomica comune.

Sono stati renderizzati soltanto componenti nativi disconnessi con dati sintetici e vere risorse di
tema/App e font/foreground della finestra: nessuna Window, MainWindow, CEF o profilo privato. Non
sono screenshot completi né verifiche di tastiera o tecnologie assistive.

I confronti atomici sui salvataggi, i controlli owner/DACL e il limite di memoria del serializer
sono corretti e chiusi nei rispettivi delta di audit. L'indice e il nucleo DOCX non hanno rilievi
concreti. La revisione conferma copia prima della ricarica e avvisi prima della scrittura. Il JSON è
scritto in segmenti con Unicode verificato e capacità massima; non si promette un heap totale di 4
MiB. Input, copie parziali ed errori non sono troncati o dichiarati recuperi riusciti.

Il coordinatore aveva verificato 151 prove Core, 71 Backup e una whitelist nativa esplicita di 78
prove, oltre agli altri checkpoint della tabella. La nuova integrazione backup aggiunge 65 prove
headless esplicite (servizio30, stato22, cattura13), più packaging28/Python45/producer34 aggiornati.
L'audit statico Backup non ha rilievi concreti; resa/focus/chiusura reali restano da qualificare. Il
controllo automatico ha rifiutato la suite UI intera senza filtro perché non dimostrava l'assenza di
Window/CEF: non è stata eseguita. Le 239 prove precedenti rimangono storico, non una nuova suite
completa. Restore bloccato sui lockfile, build e Prettier sono passati; la scansione include
sorgenti tracciati/non tracciati e non stampa segreti. La formattazione non ha cambiato token di
produzione o valori delle stringhe; solo gli import di un test sono stati ordinati. Il successivo
fix del serializer è un delta funzionale intenzionale e revisionato.

Il PC non viene controllato e l'app non viene aperta. Restano prove complete di proporzioni, focus,
tastiera, scalabilità, Assistente vocale, contrasto elevato, documenti lunghi e stampa complessa;
nessuna conformità completa è dichiarata. Runtime CEF reale, arresti/interruzioni, PC pulito,
installer, SDK 10 esclusivo e CI remota restano gate. L'SDK locale 11 punta a .NET 10/C#14 e il
pacchetto richiede .NET 10 Desktop Runtime x64 globale.

Restano allegati e trasferimento, disegno/grafici/formule, oggetti e colonne avanzati, esportazioni
qualificate, visualizzazione/import di recupero e attivazione sicura del profilo, retention 30/90
giorni, sincronizzazione personale privata, CRDT e condivisione lettore/editor. Non si generano
fatti clinici o traduzioni non ufficiali. Prima di migrare/eliminare Studiario servono recupero
verificato e transizione autorizzata. Niente commit, push, VPS, account, SMTP, Keycloak, FAQ,
assistenza o AI. Le repliche non sostituiscono backup verificati. L'inventario aggiornato comprende
131 pacchetti, 54 nei grafi applicativi e 28 lockfile: nessuna nuova libreria esterna.

### Ultimo incremento: cronologia in sola lettura

La cronologia usa pagine limitate e il payload originale UTF-8, senza modificare bozze, revisioni o
code. L'anteprima testuale è limitata e dichiara immagini omesse e dati privati esclusi dalla sola
anteprima; le revisioni originali restano intatte. La chiusura attende tutte le letture ancora vive.
Nessun comando ripristina o elimina revisioni e non si promette uno storico sincronizzato completo.

Dopo il rilievo medio sull'ordine di misura/lettura del BLOB, corretto e chiuso da Daybreak, il
coordinatore ha passato **189/189 Core** e **163/163 test nativi espliciti senza finestre**
(cronologia28, backup65, recupero27, export23, configurazione20). Build completa senza
avvisi/errori; workflow runtime compilato soltanto. Preview.5 è verificata staticamente e tramite
quattro comandi CLI non visuali. Le prove degli agenti non vengono sommate due volte. Restano aperti
resa reale, focus, DPI e tecnologie assistive. Il confronto dei 274 file C# prova che il formatter
ha cambiato soltanto spazi e l'ordine di due import; stringhe e comportamento sono invariati. La
scansione segreti copre 426 file pubblicabili, senza valori stampati. Le due lingue hanno 666 chiavi
ciascuna, 36 dedicate alla cronologia. Nessuna dipendenza esterna aggiunta.

## Current next phase / Prossima fase

The next phase designs private owner-device synchronization for tasks, calendar and examinations.
Three exclusive agents are inspecting storage, server authorization and native client/UX contracts;
their draft plans are private evidence, not implemented synchronization. Distinct device tokens must
share one owner archive, while guests to a single space must never receive personal records.
Daybreak's preliminary design report requires a stable owner archive identity, independent server
versions, immutable operations/receipts, explicit conflicts, binding before queue freezing and
backup support before any schema-two activation. No user decision currently blocks this design.

The personal-v1 payload/timestamp read findings and the intermediate fixed-UTF-8 compatibility
regression are now corrected and closed. Readers measure first, decode according to the existing
SQLite encoding and keep the original logical quotas. Schema, APIs and stored data are unchanged;
preview.5 remains an immutable earlier checkpoint. No schema-two migration or personal
synchronization is activated. All three implementation/review agent scopes are frozen; the
coordinator owns final integration and documentation.

La prossima fase progetta la sincronizzazione privata di TO-DO, calendario e libretto fra i PC del
proprietario. Le tre analisi di storage, autorizzazione server e client/UX restano bozze private,
non sincronizzazione implementata. Token di dispositivi diversi devono accedere allo stesso archivio
del proprietario; un invitato a uno spazio non deve ricevere record personali. Il report preliminare
richiede identità stabile, versioni server separate, operazioni/ricevute immutabili, conflitti
espliciti, binding prima del congelamento e backup compatibile prima dello schema 2.

I rilievi sulle letture personali v1 e la regressione intermedia sulle codifiche sono ora corretti e
chiusi. I lettori misurano prima, rispettano l'encoding esistente e conservano le quote logiche.
Schema, API e dati restano invariati; preview.5 resta una copia precedente immutabile. Nessuna
migrazione o sincronizzazione personale è attivata. Gli scope dei tre agenti sono congelati; il
coordinatore cura integrazione e documentazione.

## Preview.6 verified checkpoint / Checkpoint verificato preview.6

The coordinator passed **207/207 Core**, **100/100 Personal** and an explicit **165/165 native
headless whitelist** (the previous 163 plus two actual personal-error routing cases). The agents' 56
history cases and 100 personal cases are included in these groups, not extra unique tests. An
independent console consumer passed six store/encoding scenarios using synthetic files and public
APIs only; it constructed no Host, Window, WPF or CEF. Three initially blocked personal scenarios
were retried only after resolving the intentional .codex junction to the verified physical path of
the SAME synthetic directory; no privacy policy was weakened.

Desktop locked restore, complete solution build, C# verify and Prettier passed. All 278 C# token
streams and literal values were identical before/after final formatting. The current source secret
scan covered 431 publishable files. Inventory remains 131 package identities/versions, 54
application graph packages and 28 lockfiles; the only new reference is Personal.Core to the existing
Contracts project. Four actual nonvisual CLI diagnostics and 285-file static validation passed for
preview.6 (437,349,656 bytes). The copied directory remains a framework-dependent preview requiring
the global .NET 10 Desktop Runtime x64; this is not installer/GUI qualification.

Daybreak closed the scoped payload/timestamp/encoding findings with no concrete residual issue and
confirmed the four production-source hashes. It did not execute the tests. Limits remain per
payload/timestamp, not an aggregate archive or SQLite native-heap guarantee. The code does not
convert database encoding or normalize stored JSON/UTC. The earlier UTF-8-only intermediate reader
was corrected before this preview. Schema and snapshot format remain 1.

The three private personal-sync proposals are design evidence, not a frozen executable protocol.
Shared persisted codec extraction, complete SQL/fence design, bounded wire/application semantics and
explicit conflict resolution require a joint contract review before implementation. The
[personal synchronization design](docs/PERSONAL_SYNC_DESIGN.md) records accepted constraints and
remaining gates; a P1 blocked-conflict transport alone will not be called complete synchronization.

Il coordinatore ha passato **207/207 Core**, **100/100 Personal** e **165/165 test nativi headless
espliciti**; i casi degli agenti non vengono risommati. Il consumer console indipendente verifica
sei scenari store/codifica con sole API pubbliche e dati sintetici, senza Host/Window/WPF/CEF. I tre
casi personali inizialmente fermati dalla junction sono stati ripetuti soltanto usando il target
fisico verificato della stessa cartella privata, senza modificare policy. Restore locked, build
completa, formato e scansione segreti sono verdi. I 278 stream C# e le stringhe sono invariati dopo
il formato; 431 file pubblicabili controllati. Restano 131 pacchetti, 54 nell'app e 28 lockfile, con
sola referenza interna aggiunta a Contracts. Preview.6 ha 285 file, 437.349.656 byte e quattro
verifiche CLI non visuali passate.

Daybreak ha chiuso i rilievi mirati e confrontato gli hash, senza eseguire prove proprie. I limiti
sono per payload/timestamp, non per heap aggregato/nativo. Database, JSON e UTC non vengono
convertiti; la regressione intermedia UTF-8-only è corretta. Schema e formato restano 1. La
sincronizzazione personale è ancora progettuale: contratti, schema SQL, protocollo e risoluzione
esplicita dei conflitti non sono implementati né attivati. UI reale, tastiera, DPI, Assistente
vocale, installer e recupero attivo restano da qualificare.

## Private personal synchronization — verified local preview.7, 2026-11-30

### English

This checkpoint supersedes the intermediate implementation report for this date. Private TO-DO,
Calendar and Exams synchronization is implemented in the local draft and included in the new
immutable `artifacts/StudyDesk-0.2.0-preview.7-20261130` directory. It is a framework-dependent
preview, not a published release or a qualified installer. Preview.6 and earlier copies remain
unchanged. No VPS, actual profile, installed application, GitHub commit, push or release was
changed. No desktop window, CEF instance or interactive browser was opened.

- **Offline storage and consent:** format-one persisted models/validation are shared through the
  existing Contracts project, with type forwarding from Personal.Core. Opening a legacy database
  does not migrate it. Explicit association reviews a read-only fingerprint and requires upload
  consent for existing data. Schema-two migration preserves raw JSON, original revisions and task
  events atomically; nine triggers fence the original three legacy tables against old writers. Every
  compatible mutation records an immutable intent without coalescing. An independent consumer
  initialized the actual preview.6 Personal.Core binary before migration and verified its next write
  fails, while a compatible writer commits its queued intent afterwards.
- **Private protocol and server:** distinct device tokens share one owner archive. Every dedicated
  personal route requires Owner access and checks origin/server/archive/generation/device binding.
  Upload parsing is bounded and reauthorization happens under the revocation gate. Heads, history
  and original receipts commit in the same private SQLite database. Personal data stays outside
  shared page snapshots and space exports. The configuration example retains
  `STUDYDESK_SERVER_PERSONAL_SYNC_ENABLED=false`; no running server was enabled or migrated.
- **Retries, conflicts and recovery:** immutable operation bytes and original receipts survive
  retry/restart. Downloads are bounded, persistently staged and applied atomically, without
  replacing pending local work or advancing an incomplete cursor. Whole-record decisions compare the
  exact remote revision/version shown and retain rejected originals. Ancestor issues close only
  along the same immutable rejected branch; later successors stay separate. Decisions never invent
  task completion/reopening. Calendar times, UTC/offset facts, date-only values, credits and grade
  flags survive exchange. Recovery and center history are paginated and read-only.
- **Native client:** separate connect/synchronize/status/history actions are available globally and
  in all three modules, independently of an invalid note draft. The cycle refreshes personal access
  after uploads before staging the download. Modal, backup, pairing and close paths pause and await
  actual synchronization/cancellation work. Pairing reserves the lifecycle before its first await
  and retains it through the complete dialog. Upload consent starts unchecked; conflict selection
  has no default. Both language catalogs contain the same 743 keys, including 77 personal-sync keys.
- **Verified results:** Desktop.Core **207/207**, Personal **136/136**, Backup **82/82**, Server
  **65/65**, Server API **75/75**, and Sync.Integration **56/56**. The latter includes **19 actual
  two-client personal SQLite scenarios**, including four conflict/decision cases. The explicit
  nonvisual native whitelist passed **65/65** (53 personal plus 12 localization); this is not the
  complete Ui.Tests suite. Focused runs and independent identity consumers overlap these groups and
  are not counted again. All tests used synthetic archives or in-process/fake HTTP, not the owner's
  physical desktop/laptop and deployed VPS.
- **Audit and build:** Daybreak's scoped static reviews closed the reported backup, server, storage
  and native findings. Its final Pair review is `01a22d80-ab5d-74e0-98ea-d14f18acf33b`; the auditor
  did not execute our tests. Locked restores, complete desktop/server builds and complete
  desktop/server C# format verification passed. The root formatting proof preserves nine owned C#
  token streams/literals; a separate harmless server import reorder intentionally changes its token
  order. No new external dependency was introduced: the reviewed inventory remains 131 package
  identities/versions, 54 application packages and 28 lockfiles. New references connect existing
  internal projects only.
- **Copied preview:** static validation checked **285 files / 437,917,333 bytes**. The launcher,
  updater and uninstaller diagnostic commands plus the read-only uninstall plan all returned valid
  JSON with exit 0 and empty stderr. No GUI, installation, update or deletion was performed. Root
  contains only README.md, StudyDesk.exe, Updater.exe and Uninstaller.exe plus the runtime folder.
  This framework-dependent copy requires the global .NET 10 Desktop Runtime x64 and the documented
  native prerequisites. SHA consistency does not authenticate a release.

The [personal synchronization protocol](docs/PERSONAL_SYNC_DESIGN.md) records the current APIs:
`GET /v1/personal/access`, `GET /v1/personal/snapshot/chunks`, `GET /v1/personal/changes`,
`POST /v1/personal/sync/push`, `GET /v1/personal/receipts/{deviceId}/{operationId}` and
`GET /v1/personal/items/{itemId}/history`.

Local `PersonalStudyStore` entry points cover `EnableSynchronizationAsync`,
`GetBindingPreviewAsync`/`ConfirmBindingAsync`, `GetSyncViewAsync`, `FreezePendingAsync`,
`ApplyReceiptsAsync`, snapshot `Begin`/`Append`/`Commit`/`Abort`, `ApplySnapshotAsync`,
`GetSyncIssuesAsync`,
`GetResolutionRemoteRecordAsync`/`GetResolutionPreviewAsync`/`ResolveIssueAsync` and
`GetRecoveryRevisionsAsync`. Internal references and bilingual READMEs/protocol/roadmap are aligned.
Current desktop synchronization is **manual and uses a full staged snapshot**; incremental
primitives do not imply an incremental local cycle.

Remaining qualification: actual desktop/laptop pairing and VPS/Linux operation; visual proportions,
keyboard/focus, DPI and assistive technology in both languages; real installation/update/uninstall;
backup activation/import and retention. Backup creation, verification and inert extraction support
v1/v2 including a frozen queue and incomplete stage, but do not reconnect or replay anything. No
automatic deletion or public sharing/account system was added. These limits are release gates, not
claims that the headless tests qualify the UI or that the real PCs are already synchronized.

### Italiano

Questo checkpoint sostituisce il rapporto intermedio di implementazione della stessa data. La
sincronizzazione privata di TO-DO, Calendario e Libretto è implementata nella bozza locale e inclusa
nella nuova cartella immutabile `artifacts/StudyDesk-0.2.0-preview.7-20261130`. È una preview che
richiede il runtime, non una release pubblicata o un installer collaudato. Preview.6 e precedenti
restano intatte. Nessuna modifica a VPS, profili reali, installazioni, commit/push/release GitHub;
nessuna finestra desktop, CEF o browser interattivo aperta.

- **Offline e consenso:** modelli/validazione formato 1 sono condivisi in Contracts, senza nuova
  libreria esterna. Aprire un database legacy non lo migra. L'associazione esplicita legge una
  revisione in sola lettura e richiede consenso per l'invio dei dati esistenti. La migrazione
  atomica allo schema 2 conserva JSON, revisioni e azioni originali; nove trigger bloccano le
  scritture dei vecchi client nelle tre tabelle legacy. Ogni modifica compatibile conserva il
  proprio intent. Una prova separata con il vero binario preview.6 già inizializzato ha verificato
  il rifiuto della sua scrittura dopo migrazione e il successivo salvataggio con coda da parte del
  client nuovo.
- **Centro privato:** token distinti accedono allo stesso archivio del proprietario. Le route
  personali richiedono Owner, binding completo e riautorizzazione sotto il gate di revoca dopo
  parsing limitato. Head, storico e ricevute originali sono atomici nello stesso database privato.
  Questi dati non entrano in snapshot di appunti o export degli spazi. L'esempio conserva
  `STUDYDESK_SERVER_PERSONAL_SYNC_ENABLED=false`; nessun server attivo è stato migrato o abilitato.
- **Conflitti e cronologia:** retry e riavvio mantengono operazioni/ricevute immutabili. Download
  limitati in staging diventano visibili soltanto con apply atomico completo, proteggendo bozze e
  cursor. Le decisioni confrontano la versione/revisione remota mostrata, conservano le copie
  respinte e chiudono soltanto gli avvisi antenati della stessa catena, lasciando separati i
  successori. Non generano completamenti o riaperture inventati. Orari, UTC, offset, sole date, CFU
  e flag dei voti restano invariati. Recovery e storico del centro sono paginati e in sola lettura.
- **Client:** collegamento, sincronizzazione, stato e storico sono accessibili globalmente e nei tre
  moduli, indipendentemente da una nota invalida. Dopo upload viene riletta la capability personale
  prima del download. Modali, backup, associazione e chiusura annullano e attendono il lavoro
  effettivo. L'associazione riserva il ciclo di vita prima del primo await e fino alla chiusura del
  dialogo. Consenso e confronto non hanno scelte preselezionate. Le risorse IT/EN contengono le
  stesse 743 chiavi, incluse 77 personali.
- **Prove concluse:** Desktop.Core **207/207**, Personal **136/136**, Backup **82/82**, Server
  **65/65**, API **75/75**, integrazione **56/56**, di cui **19 scenari personali con due client
  SQLite reali sintetici** e quattro casi di decisione/conflitto. La whitelist nativa non visuale
  passa **65/65**, ossia 53 personali e 12 di localizzazione; non è l'intera suite Ui.Tests. Run
  mirati e consumer indipendenti non vengono risommati. Non sono prove sui due PC fisici o sul VPS.
- **Audit e pacchetto:** Daybreak ha chiuso i rilievi mirati tramite rilettura statica, senza
  eseguire i nostri test; l'ultima chiusura Pair è riportata sopra. Restore locked, build e formato
  consolidati sono verdi. Restano 131 identità/versioni di pacchetti, 54 nell'app e 28 lockfile; le
  nuove referenze sono soltanto fra progetti interni già presenti. La preview contiene **285 file,
  437.917.333 byte** e supera quattro diagnostiche CLI non visuali. Nella root ci sono README, i tre
  EXE e runtime; nessun avvio GUI, installazione, aggiornamento o disinstallazione. Servono .NET 10
  Desktop Runtime x64 e i prerequisiti nativi documentati; gli hash non autenticano una release.

Le firme locali e le sei route esatte sono riportate sopra e nel protocollo bilingue. Le guide
principali/desktop/server e la roadmap sono allineate. Il ciclo attuale è **manuale con snapshot
completo in staging**, non incrementale. Restano da qualificare i due PC reali, VPS/Linux, UI,
tastiera/focus, DPI e tecnologie assistive in entrambe le lingue, installazione/manutenzione,
attivazione dei backup e retention. Creazione/verifica/estrazione inerte dei backup v1/v2 includono
coda congelata e download incompleto; estrarre non collega né invia. Nessuna cancellazione
automatica o gestione pubblica di account è stata aggiunta. I test headless non certificano la UI e
non significano che i PC reali siano già sincronizzati.

## Preview.8 UI regression checkpoint — 2026-12-01

### English

The immutable local copy `artifacts/StudyDesk-0.2.0-preview.8-20261201` includes the revised native
shell, dialog composition and offline editor. Preview.7 remains unchanged. This phase ran no
Window/MainWindow/CEF, interactive browser, desktop input or real-profile operation. VPS, GitHub and
actual installations were not changed.

- Native navigation now scrolls rather than collapsing the library tree to zero height. The tree
  retains a finite viewport; synchronization labels wrap inside a constrained grid. Dashboard
  statistics adapt to the available content width, secondary actions have consistent gutters, and
  caption controls use a visible accent focus treatment. Ordinary tree rows no longer add an
  unnecessary horizontal scrollbar. Text button templates retain AccessText/access keys and actual
  UIElement content.
- `Dialogs/DialogContentLayout.cs` supplies a shrinking, scrollable form row and a separate wrapping
  action footer. Fourteen existing dialog files adopt the shared layout or its bounded shell:
  personal editors/review/history/recovery/picker, pairing, references, item creation, note links,
  export, backup and revision history. `DialogWindow` constrains the body below its 42-DIP caption;
  older compact forms have a scroll fallback. Existing save/cancel handlers, upload consent,
  conflict defaults, close/drain guards and persistence semantics are retained.
- Rejected proposals with the same title are distinguished by original state/action, source version
  and precise UTC timestamp, reason and pending state. No task action is inferred from its state.
  Recovery rows also expose original version/time. Source/create errors are polite live content and
  associated with the correction field, which is brought into view. Native catalogs match at **749
  keys per language**; editor catalogs match at **169**.
- The editor's Fit mode can shrink the paper below 50% when required, without changing explicit zoom
  presets or persisted page geometry. Read-only semantics and the localized mode are explicit; word
  counters are not an indiscriminate live announcement. Ribbon tabs handle Home/End and
  modifier/composition guards, list indentation follows actual schema availability, compact outline
  content scrolls, and transient find/link panels reset only when the loaded note session changes.
- Final verification passed **129/129 explicitly selected nonvisual native tests** and **51/51 Node
  tests**. The 9 dialog geometry, 30 proposal-label and 17 shell/tree cases reported by the agents
  are subsets of the consolidated native run, not extra totals. The complete desktop solution was
  compiled (including, but not executing, Runtime.Tests), with **0 warnings/errors**. Locked
  restore, whole-desktop C# format verification, Prettier, diff whitespace and a secret scan of
  **491 publishable source files** passed. No external package was added; inventory remains 131.
  Vite retains its nonfatal warning for the single JavaScript chunk above 500 kB.
- Eleven disconnected shell scenarios and twelve PNGs cover compact/wide dimensions, IT/EN,
  dark/light and bitmap DPI variants. At 880×480 and 928×500 DIP the probed header commands stay in
  bounds and the sidebar footer is reachable by scrolling. These trees load production resources
  with synthetic data; they are not screenshots of a running MainWindow and do not qualify actual
  monitor DPI, focus, Narrator or CEF. Existing startup bounds already clamp window minima to the
  logical work area; no startup/window-lifecycle patch was needed.
- Daybreak's static review `01a232c7-07b0-7a72-a575-d91424ad1c7c` closed the reported clipping issue
  after reading the shared layout and its callers. It did not execute our tests. Extreme work areas
  at or below 152 logical units in height are not qualified. The copied preview passed static
  **285-file / 437,930,398-byte** consistency validation and four explicit read-only CLI
  diagnostics; no Host launch, installation, update or uninstall occurred. Global .NET 10 Desktop
  Runtime x64 and the documented native prerequisites remain required.

Automatic approval rejected a proposed new Tree ScrollViewer template because its script also
changed Theme/XAML while the latest narrow extension described only a converter delta. The rejected
template was not applied, retried or executed indirectly. The ordinary-width converter correction
and its four existing test expectations were applied separately within their explicit authorization.
A light system-colored corner remains when exceptionally deep trees require both scrollbars; this
cosmetic issue stays open. No bypass or broad system-color override was introduced.

Pending real-window evidence: Home, an open Editor and a personal module from the new copy, with
screen resolution and Windows scaling; compact/high-DPI keyboard focus, language/theme switching,
actual assistive-technology announcements, document scrolling and print/export. No screenshot was
received during this checkpoint. The remaining matrix is in
[DESKTOP_UI_VERIFICATION.md](docs/DESKTOP_UI_VERIFICATION.md).

### Italiano

La nuova copia locale immutabile `artifacts/StudyDesk-0.2.0-preview.8-20261201` comprende shell,
dialoghi ed editor aggiornati. Preview.7 resta intatta. Nessuna Window/MainWindow/CEF, browser
interattivo, input del PC, profilo reale, VPS, GitHub o installazione è stato attivato o modificato.

La sidebar ora scorre senza annullare l'altezza dell'albero; stato personale e label vanno a capo,
dashboard e azioni secondarie hanno proporzioni adattive. Il converter conserva lo scorrimento per
alberi profondi ma elimina quello inutile nelle righe normali. Focus della caption e testo dei
bottoni sono migliorati mantenendo access key e contenuti visuali esistenti.

Il layout comune dei dialoghi separa form riducibile/scorrevole e footer con azioni a capo.
Quattordici file sono aggiornati, conservando handler, consensi, assenza di scelta predefinita nel
conflitto, guardie di chiusura e persistenza. Le proposte omonime mostrano stato/azione reali,
versione, UTC, motivo e attesa, senza inventare completamenti; anche la recovery distingue le copie.
Gli errori Fonte/Crea sono associati al campo portato in vista e hanno stato live polite. Le risorse
native IT/EN hanno **749 chiavi ciascuna**, quelle editor **169**.

L'editor adatta il foglio anche sotto il 50% nella sola modalità Adatta, conserva gli zoom
espliciti, espone la sola lettura, evita annunci a ogni conteggio parole, migliora navigazione
Home/Fine, disponibilità dei rientri, indice compatto e reset dei pannelli temporanei al cambio
appunto. JSON, messaggi bridge, protocollo, schema e dati salvati non cambiano.

Sono passati **129/129 test nativi selezionati senza finestre** e **51/51 Node**; i precedenti
gruppi 9/30/17 sono inclusi, non risommati. Build completa desktop a **0 avvisi/errori**, restore
locked, formato C#/Prettier, whitespace e scansione di **491 file pubblicabili** sono verdi. Restano
131 pacchetti esterni; nessuno nuovo. Il warning Vite sul chunk oltre 500 kB rimane esplicito.
Undici scenari disconnessi e dodici PNG verificano componenti sintetici, inclusi 880×480 e 928×500
DIP, senza aprire la finestra reale. Non sono prove di focus, lettore di schermo o DPI effettivi. La
logica di avvio già limita dimensioni/minimi all'area logica e non è stata modificata.

Daybreak ha chiuso staticamente il rilievo di clipping, senza eseguire i test. Aree estreme alte 152
unità logiche o meno non sono qualificate. La preview supera controllo di **285 file, 437.930.398
byte** e quattro diagnostiche CLI in sola lettura. Non sono collaudi di installazione o avvio;
servono runtime .NET 10 Desktop x64 e prerequisiti documentati.

La revisione automatica ha rifiutato il nuovo template ScrollViewer perché lo script includeva
Theme/XAML oltre all'ultima estensione ristretta al converter. Il template non è stato applicato,
ritentato o eseguito indirettamente. Solo il converter e quattro attese esistenti sono stati
corretti nel perimetro autorizzato. Resta l'angolo chiaro del tema di sistema negli alberi
eccezionalmente profondi con entrambe le barre; nessun aggiramento o override globale dei colori di
sistema.

Attesi screenshot della nuova copia: Home, Editor e un modulo personale, con risoluzione e scala
Windows. Restano focus/tastiera/DPI reali, temi/lingue, annunci assistivi, scrolling e
stampa/export. Durante questo checkpoint non sono arrivati nuovi screenshot. Il collaudo reale resta
distinto dai test dei componenti e non viene dichiarata conformità normativa complessiva.

## Preview.9 — screenshot-driven corrections, 2026-12-01

### English

User-provided captures of Home, reading/editing, personal tools, dialogs, backup and graph were
reviewed. They establish the prior appearance, not execution of these new fixes. The later New exam
capture shows the correct exam form. Source and read-only IL inspection of preview.8 confirm that
topbar/Ctrl+N use the personal route while the sidebar plus intentionally opens item creation; no
incorrect creation route was reproduced or patched. No user screenshot was copied into the repo.

- The user explicitly authorized the previously suspended scroll template. The new, narrowly scoped
  Theme/XAML patch passed automatic review. `StudyDesk.TreeScrollViewer` and `StudyDesk.LibraryTree`
  retain standard parts, item presentation, offsets and native virtualization behavior, including
  the framework's default physical-scroll mode and its virtualization trigger. Both the disabled
  tree's light background and the dual-scrollbar light corner are corrected without global system
  color overrides. Active navigation has a distinct persistent marker rather than matching hover.
  Sixteen disconnected IT/EN dark/light enabled/disabled shallow/deep renderings and eight compiled
  template cases check palette and scrolling against the actual framework template.
- `WorkspaceContextPresentation.EditorSummary` derives the displayed mode from the same
  authoritative flag as the editor button; `IsTrashNavigationSelected` limits the retained trash
  selection to library/document/folder surfaces. `UpdateActions` refreshes the summary. Stored
  filters and drafts remain intact, and personal routes no longer show Cestino as another active
  destination.
- After Daybreak reports, `PersonalCommandEntrySequence.RunAsync` and the private
  `RunPersonalOperationAsync` reserve before the first await, stop and conservatively restore the
  previous timer, await synchronization and already-started note writes, and release all ownership
  in nested finally blocks. Local personal commands and Personal-to-Personal section changes do not
  capture/save/reload the note or change renderer mode. Entering from another screen retains the
  original guarded note-save route. `NavigateAsync` chooses those routes, while `HandleFailureAsync`
  reports only `personal.operationFailed`, without changing note `SaveStatus`. Native catalogs match
  at **750 keys per language**. The final scoped static closure is
  `01a232ea-eba1-7e71-8430-a927f85b5e33`; Daybreak did not execute tests or GUI.
- `GraphSceneBounds.Create` translates actual node bounds with label margins instead of fitting an
  empty 1200×820 canvas. `FitZoom` preserves native scale when an isolated note fits; explicit
  visual zoom stays bounded and available. The visible search caption labels the actual empty query
  field. The open action is enabled only with a real selection. Twelve pure geometry cases and three
  disconnected production-control cases cover occupied bounds, native-size labels and selection
  navigation. Relative node positions, links and note bodies are unchanged.
- The editor command canvases are centered within a 1560px maximum and color captions have explicit
  spacing. This is CSS only: the bundled JavaScript bytes match preview.8. The existing **51/51 Node
  tests**, TypeScript/build and formatting pass. Three initially added stylesheet-mirror tests were
  removed; their historical 54-case run is not the final total or rendering evidence. The existing
  Vite warning for a JavaScript chunk over 500 kB remains documented.

Final native verification: **192/192 explicitly selected headless cases**, including the 40 context,
15 graph and 8 template cases; earlier focused runs overlap and are not added again. The entire
desktop solution builds with **0 warnings/errors**, locked restore and complete C# format verify
pass. The only post-freeze test-source formatting change reorders imports; the import set and all
non-import lines are identical. The publish uses the frozen CSS bundle. Static package validation
checks **285 files / 437,948,558 bytes** and four explicit read-only CLI diagnostics pass for the
new immutable `artifacts/StudyDesk-0.2.0-preview.9-20261201` copy. Preview.8 remains unchanged.

Source scanning covers **500 publishable files**; no external dependency was added (inventory 131).
The 151 previously recorded backend, storage and synchronization sources match their preview.8
hashes. No schema, persisted format, protocol, VPS, installed profile, GitHub commit/push/release or
real-data operation was changed. No Window/MainWindow/CEF, interactive browser or desktop input was
started by the agents. The copy still requires global .NET 10 Desktop Runtime x64 and documented
native prerequisites; consistency hashes and CLI checks do not qualify installer or authenticity.

Pending: visual confirmation of these fixes in the newly opened copy, keyboard/focus and real DPI,
high contrast and assistive technology; actual printing/export and installation/update/uninstall;
real desktop/laptop/VPS pairing. The owner's supplied screenshots are genuine input to the review,
while our disconnected component renderings remain separate evidence.

### Italiano

Gli screenshot ricevuti mostrano Home, editor, TO-DO, Calendario, Libretto, finestre, backup e grafo
precedenti al fix. La schermata successiva «Nuovo esame» mostra il modulo corretto. Sorgenti e IL
della preview.8 confermano il routing contestuale: topbar/Ctrl+N personale, «+» della sidebar per
creare elementi. Nessun bug di quel routing è stato riprodotto o modificato; nessuno screenshot
utente è stato copiato nella repository.

Con la nuova autorizzazione esplicita, il template Theme/XAML è stato applicato e accettato dalla
revisione automatica. Mantiene parti e scorrimento/virtualizzazione del framework. Sono corretti
fondo chiaro dell'albero disabilitato e angolo delle due barre, senza override globali; il marker
attivo resta distinto da hover/focus. Otto prove compilate e sedici rendering disconnessi coprono
palette e scorrimento normali/profondi, abilitati/disabilitati, IT/EN e scuro/chiaro.

Il riepilogo riflette la vera modalità editor; il Cestino non resta attivo nei moduli personali.
Filtri e bozze sono conservati. La sequenza personale riserva prima delle attese, drena sync e note
già in salvataggio, conserva lo stato precedente del timer e libera tutto anche in errore. Comandi
locali e passaggi tra TO-DO/Calendario/Libretto non salvano o interrogano la nota. L'ingresso da
un'altra schermata conserva il percorso protettivo originale. Il messaggio personale non altera lo
stato di salvataggio della nota. Daybreak ha chiuso staticamente i rilievi; risorse IT/EN **750**.

Il grafo adatta i nodi effettivi: un solo appunto non viene rimpicciolito per contenere una tela
quasi vuota. Ricerca e azione di apertura sono chiare; posizione relativa, link e contenuti restano
immutati. Quindici prove includono il vero controllo disconnesso. La ribbon è centrata su schermi
ampi e le etichette dei colori sono separate, con sola modifica CSS e JavaScript identico alla .8.
Le prove Node finali sono **51/51**; i tre test CSS specchio rimossi non vengono conteggiati.

Consolidato nativo **192/192**, inclusi 40 contesto, 15 grafo e 8 template; i run precedenti non si
risommano. Build completa a **0 avvisi/errori**, restore locked e formato verdi. Solo gli import di
un test sono stati riordinati, con resto del testo invariato. La nuova preview.9 contiene **285
file, 437.948.558 byte** e supera quattro diagnostiche CLI in sola lettura. Scansione **500 file**,
131 dipendenze invariate e 151 sorgenti backend/storage/sync identici alla .8. La .8 resta intatta.

Nessuna modifica a schema, formati, protocollo, VPS, profili installati, dati reali o GitHub;
nessuna finestra/CEF/browser o input del desktop avviato dagli agenti. Restano runtime/prerequisiti
della preview e collaudo reale della nuova copia: resa, tastiera/focus/DPI, contrasto elevato e
tecnologie assistive, stampa/export, installazione/manutenzione e collegamento fra i PC reali. I
rendering dei componenti non vengono presentati come screenshot dell'applicazione aperta.

## Preview.10 — continued UI qualification, 2026-12-01

### English

The owner is testing preview.9 and will supply its screenshots. That copy remains immutable.
Independent review continued with explicit, separate ownership for editor, native dialogs and
personal command lifecycle. The new local copy is `artifacts/StudyDesk-0.2.0-preview.10-20261201`;
no installed profile or live server was used.

- `PersonalToolsView` replaces an empty 210-DIP list followed by a detached message with one
  bounded, wrapping empty-state card. Task state/order have visible existing IT/EN captions; the
  ignored state filter is disabled while showing trash. Focus restoration no longer chooses the next
  record after the previous row leaves a filter: without a retained selection it targets Create. A
  real source-linked control plus synthetic SQLite reproduces A/B completion before the fix in both
  languages; afterwards only A is dispatched and B stays Open at version 1.
- A write followed by a failed personal refresh no longer leaves an older synchronized claim.
  `PersonalCommandEntrySequence.RunAsync(..., Action restore, Action release, Action? onFailure = null)`
  reports uncertainty before cleanup/release, including cleanup failures. The existing nested
  release guarantees remain.
  `PersonalSyncStatusPolicy.RequireRefresh(ref string? notice, ref string? retainedNotice)`
  preserves an earlier notice; `CompleteRead(ref string? notice, ref string? retainedNotice)` clears
  only this uncertainty after a complete read/publication, retaining a newer independently published
  notice. `personalSync.needsRefresh` says the status needs verification, without claiming either
  persistence or synchronization. Native catalogs match at **751 keys each**. Cached DTOs and lists
  are retained, and note `SaveStatus` is untouched. A synthetic real-store fault test retains the
  written task and one pending operation; the release first shows needsRefresh, then a later
  successful read shows the actual pending state.
- `PersonalUi.SetCheckBoxCaption` wraps the recognized-grade consent text and retains its full
  accessible name. At 420 DIP the checkbox grows from 28 to 46 DIP in IT/EN. Calendar offset choices
  are hidden while raw date/time text cannot be parsed; choice lists, selections, zone and raw input
  are retained. Correcting the clock restores the original choices. All three dialog
  validation/TryRead bodies and the task dialog source remain unchanged.
- Editor find/replace uses focus-free ProseMirror transactions rather than scheduling an editor
  focus request after each search action. Explicit panel closure still returns to the editor.
  Outline closure remembers its rendered invoker, with a checked footer fallback, and performs no
  document transaction. Five new model regressions cover literal/Unicode navigation, bounded
  undoable replacement and atomic rejection above the UTF-8 limit. CSS, bridge, schema,
  sanitization, resources and dependencies remain unchanged in this editor delta.

Validation: **212/212 explicitly selected native headless cases**, including the previous 192 and 20
new error/status cases; the focused 65-case run overlaps and is not added. **56/56 Node tests**,
TypeScript/build, whole desktop build with **0 warnings/errors**, complete C# format verification,
Prettier, diff check and current-source secret scanning pass. Initial CA2219 in the draft cleanup
shape was corrected without suppression. The root formatter initially found only CRLF in its own
PersonalToolsView; LF normalization retained every source line, with proof. Private source-linked
controls provide **26 personal renders** (24 matrix cases plus two uncertainty states) and **9
dialog before/after scenarios**. The personal control harness uses only a plain WPF Application for
resources; the dialog harness substitutes a private Border base, so neither qualifies live modal
behavior.

Daybreak statically closed selection safety in turn `01a23315-df59-7550-ab01-b897bdb8aaaf` and stale
sync confirmation in `01a23322-0cd6-7a81-8796-e98ef3933d37`. It did not execute our tests. The
package passes static validation of **285 files / 437,952,007 bytes** and four explicit read-only
CLI checks (launcher/updater/uninstaller diagnose and uninstall plan). These checks do not qualify
installation, actual maintenance or authenticity. The 131-package inventory is unchanged. Of the
prior 151 protected sources, 150 are byte-identical; the single change is the client label policy
`Synchronization/PersonalSyncStatusPolicy.cs`, not store/server/protocol. Source scanning covers
**503 publishable files**, including untracked draft source.

Private evidence: `preview-ui-20261201-r10-root/r10-final-evidence.json`, editor `freeze.json` and
`review.md`, dialogs `freeze.json` and `REPORT.md`, context `after-final.json` and
`stale-status-after-final.json` under this chat's existing visualization directory. No screenshot or
private evidence was copied into publishable source. No Window/MainWindow/CEF, interactive browser,
desktop input, live profile, VPS, GitHub commit/push/release or external dependency was used. Global
.NET 10 Desktop Runtime x64 and documented native prerequisites remain required.

Pending real qualification: owner screenshots of .9/new fixes; repeated Enter in the real search
field, outline Tab/Escape/invoker return and language changes, native focus, monitor DPI and high
contrast, assistive technology, printing/export, actual installer/updater/uninstaller and private
pairing between real desktop/laptop. Disconnected renders are not screenshots of the opened app.

### Italiano

Il proprietario sta provando la preview.9: quella copia resta intatta. Nel frattempo le revisioni
con proprietà separate hanno prodotto la nuova copia locale
`artifacts/StudyDesk-0.2.0-preview.10-20261201`, senza usare profili installati o server reali.

Gli strumenti personali mostrano un unico messaggio di stato vuoto al posto della grande lista vuota
separata. I filtri hanno etichette visibili e lo stato ignorato nel cestino è disabilitato. Il
ripristino focus non seleziona un altro record quando quello precedente sparisce: torna a Crea se
manca una selezione conservata. Il confronto con controllo reale e SQLite sintetico, IT/EN,
riproduce prima il completamento involontario di B dopo A; dopo il fix B resta Aperta/versione 1.

Una scrittura seguita da refresh fallito invalida la vecchia conferma prima del rilascio di busy. Il
nuovo callback opzionale `onFailure` di `RunAsync` copre anche errori delle pulizie prima del
release. `RequireRefresh` conserva la notice precedente e `CompleteRead` ripristina solo quella se
non è arrivato un avviso più recente; l'incertezza si elimina dopo lettura/pubblicazione complete.
Il nuovo testo `personalSync.needsRefresh` non afferma salvataggio o sincronizzazione; risorse
native **751 chiavi per lingua**, DTO/lista e stato di salvataggio della nota conservati. La prova
reale sintetica mantiene task e intento pendente: prima mostra incertezza, poi il vero stato pending
alla lettura riuscita. Le firme esatte sono riportate nella sezione inglese sopra.

Le etichette checkbox dei dialoghi vanno a capo mantenendo il nome accessibile completo; quella del
voto convalidato passa da 28 a 46 DIP a larghezza 420, in IT/EN. I selettori degli offset ambigui
del Calendario spariscono durante testo non analizzabile senza perdere liste, selezioni, fuso o
input grezzo; correggendo l'orario tornano le scelte originali. Validazioni/TryRead e sorgente del
dialogo attività restano identici.

Trova/Sostituisci ora applica transaction senza forzare il focus nell'appunto; la chiusura esplicita
mantiene il ritorno previsto. L'indice ricorda il controllo di apertura visibile e valido, con
fallback verificato, senza transaction sul documento. Cinque regressioni del modello coprono ricerca
Unicode/letterale, limiti, annullamento e rifiuto atomico oltre il limite UTF-8. CSS, bridge,
schema, sanitizzazione, risorse editor e dipendenze restano invariati nel delta.

Consolidato finale **212/212 test nativi mirati** (192 precedenti +20 nuovi), **56/56 Node**; il run
mirato da 65 casi è compreso, non si risomma. TypeScript/build, soluzione desktop a **0
avvisi/errori**, formato C# completo, Prettier, diff check e scansione sorgenti verdi. CA2219
iniziale corretto senza soppressioni; i soli fine riga CRLF del file root sono normalizzati con
prova di righe identiche. **26 rendering personali** (24 casi della matrice e due stati di
incertezza) e **9 scenari dialoghi** restano prove disconnesse: base Application solo per risorse
nel primo harness, base Border privata nel secondo.

Daybreak ha chiuso staticamente entrambi i rilievi nei turni citati sopra, senza eseguire i test.
Pacchetto: **285 file / 437.952.007 byte**, quattro diagnostiche CLI in sola lettura riuscite. Non
equivalgono a collaudo di installazione/manutenzione o autenticità. Inventario di 131 pacchetti
invariato; 150 dei 151 sorgenti protetti precedenti identici, unico delta nella politica client
dell'etichetta, nessuno in store/server/protocollo. Scansione **503 file pubblicabili**, inclusi non
tracciati.

Evidenze solo nella cartella privata della chat; nessuna immagine utente o prova privata nel codice
pubblicabile. Nessuna Window/MainWindow/CEF, browser interattivo, input desktop, profilo reale, VPS,
modifica GitHub o dipendenza esterna. Restano runtime/prerequisiti e prove reali: screenshot,
tastiera/focus/ricerca/indice, lingua, DPI/contrasto elevato e tecnologie assistive, stampa/export,
installazione/manutenzione e collegamento privato fra i PC. Nessuna conformità normativa completa
viene dedotta dai soli controlli automatici.

## Preview.11 — screenshot follow-up, 2026-12-01

### English

Eleven new owner screenshots show Home, personal tools, collection/folder, graph, trash, backup and
editor. They visibly confirm compact empty states, consistent selected destinations and the dark
disabled tree. They do not prove live keyboard, writes or synchronization. No user image was copied
into publishable source. The owner's preview.10 remains untouched by the agents.

- The native tooltip style bounds standard string content to 360 DIP and wraps it without replacing
  UIElement/custom content. The Italian review hint measures 446 → 343 DIP over two lines. The
  sidebar server status wraps instead of truncating. Four IT/EN dark/light component comparisons
  keep ToolTip.IsOpen=false. Actual popup placement at a monitor edge is still pending.
- `LocalizationService.FormatCount(string key, int count)` selects the `.one` resource for one and
  the plural resource otherwise, for the two supported languages. Visible collection/folder, space,
  search, task/event and graph counts now use it. `graph.summary` composes the two formatted count
  phrases; stored titles and queries are untouched. Native catalogs contain **762 keys per
  language**, editor fallback catalogs **170**. No cosmetic/mirror tests were added.
- `MainWindow.Search.cs` no longer returns after applying a personal query. Its existing refresh
  invalidates both lists and selections under loading before debounce/Task.Run, then publishes only
  the current generation. Navigation selection is captured before invalidation only when navigating;
  the normal current document is evaluated at publication. Errors retain empty results and keep note
  status hidden in Personal. There is no note-save or route callback in that branch. The actual
  source-linked Search.cs and PageSearch pass **14/14 private cases**; the original source fails 12
  of those same cases as the expected reproduction. A private Border partial supplies controls/cache
  and fail-fast save/navigation dependencies, not a real MainWindow.
- `applyRibbonLink(Editor, href): boolean` and `removeRibbonLink(Editor): boolean` preflight the
  existing command without focus/dispatch. They check the state actually retained after dispatch, so
  a DocumentGuard rejection is not mistaken for success. Failed operations keep input/panel and show
  `editor.linkUnavailable`; only success closes the panel and requests editor focus. URL checks,
  schema, bridge and sanitization are unchanged. Eight new ProseMirror regressions cover rejected
  noteLink/codeBlock/readonly/UTF-8 cases, positive application/removal, stored marks and undo
  behavior. Model results are separate from live DOM/focus/picker qualification.

Daybreak statically closed search in `01a23349-6bfb-7ab2-9c13-dae99d46a0b1` and link handling in
`01a2334a-f126-7150-8dbf-6503b288a42a`; it did not execute our probes. Final native selection:
**224/224**, comprising the previous 212 and twelve existing localization cases, not new native
tests. Frontend: **64/64** (56 previous plus eight new). The private14 search cases are reported
separately. Complete desktop build, C# format, TypeScript/editor build and formatter pass; Vite's
existing >500 kB chunk warning remains visible. Native headless compilation used the previously
frozen offline bundle; final publish uses the exact frozen r11 bundle, verified without extra
assets.

The new immutable local copy is `artifacts/StudyDesk-0.2.0-preview.11-20261201`: **285 files,
437,954,999 bytes**, static validation and four explicit read-only CLI diagnostics passed. Hashes
prove consistency, not authenticity or actual maintenance behavior. The **151** protected
engine/storage/synchronization sources match preview.10; external package inventory stays 131. Final
source-scan/format/diff logs and **505-file** source manifest are private under
`preview-ui-20261201-r11-root`; component freezes/reports are in the sibling r11-native, r11-context
and r11-editor directories. No Window/MainWindow, popup opened, CEF/browser, desktop input, live
profile, VPS, GitHub commit/push/release, schema or external dependency was used.

Pending: real .11 visual/keyboard/focus confirmation, popup placement, monitor scaling/high contrast
and assistive technology; actual printing/export and install/update/uninstall; private real-PC
pairing. The framework-dependent copy still needs global .NET 10 Desktop Runtime x64 and the
documented native prerequisites. Component renderings are not screenshots of an opened Host.

### Italiano

Undici nuovi screenshot mostrano Home, strumenti personali, raccolta/cartella, grafo, Cestino,
Backup ed editor. Confermano visivamente gli stati vuoti compatti, le destinazioni attive coerenti e
l'albero scuro anche disabilitato; non provano tastiera, scritture o sincronizzazione. Nessuna
immagine utente nel codice pubblicabile e preview.10 non modificata dagli agenti.

Tooltip standard a capo entro 360 DIP (italiano 446 → 343 su due righe), contenuti personalizzati
conservati; stato server completo senza ellissi. Quattro confronti IT/EN scuro/chiaro, senza popup
aperto. Posizionamento reale sul monitor ancora da provare. `FormatCount` usa `.one` per uno e
plurale altrimenti; corretti contatori di raccolta/cartella, spazi, ricerca, attività/eventi e
grafo, senza modificare titoli o query. Cataloghi nativi **762 chiavi per lingua**, fallback editor
**170**. Nessun test cosmetico o specchio aggiunto.

La ricerca personale aggiorna anche la proiezione sidebar. Prima delle attese svuota liste e
selezioni sotto loading: nessun vecchio risultato cliccabile sotto una query nuova. Pubblica solo la
generazione corrente, conserva correttamente la selezione navigante e rivaluta la nota attuale alla
pubblicazione; in errore niente risultati obsoleti o status note nel Personale. Nessun callback di
salvataggio/navigazione della nota. Il vero Search.cs e PageSearch passano **14/14 casi privati**,
mentre l'originale ne fallisce 12 come riproduzione attesa. Il runner Border con dipendenze
fail-fast non è la vera MainWindow.

I nuovi helper booleani Applica/Rimuovi link fanno preflight senza focus/dispatch e confrontano lo
stato trattenuto dopo il comando. Un rifiuto del guard non viene confermato come successo;
pannello/input restano con messaggio localizzato, senza Undo vuoti. Chiusura e focus editor solo su
successo. Guard URL, schema, bridge e sanitizzazione invariati. Otto regressioni reali del modello
coprono rifiuti, positivi, stored mark e annullamento; DOM/focus/picker reali restano distinti.

Daybreak ha chiuso staticamente i due rilievi nei turni citati sopra, senza eseguire le prove.
**224/224 casi nativi selezionati** = 212 precedenti + 12 test di localizzazione già presenti;
**64/64 frontend** = 56 precedenti + 8 nuovi. I 14 casi privati non si confondono con il run nativo.
Build desktop e formato C# verdi, TypeScript/build/editor formatter verdi; avviso Vite preesistente
oltre 500 kB non soppresso. Il collaudo nativo non usa l'editor grafico; il publish contiene il
bundle r11 congelato esatto e nessun asset estraneo.

Nuova copia locale `artifacts/StudyDesk-0.2.0-preview.11-20261201`: **285 file, 437.954.999 byte**,
validazione statica e quattro diagnostiche CLI in sola lettura riuscite. Non qualificano
autenticità, installazione o manutenzione effettiva. **151** sorgenti motore/storage/sync identici
alla .10, inventario di 131 pacchetti invariato. Manifest dei **505 file** e log finali privati;
nessuna Window/MainWindow, popup aperta, CEF/browser, input desktop, profilo reale, VPS, modifica
GitHub, schema o dipendenza esterna. Restano runtime/prerequisiti e prove reali di
resa/tastiera/focus/popup, DPI/contrasto elevato e tecnologie assistive, stampa/export,
installazione/manutenzione e collegamento fra PC.

### Owner Home screenshot confirmation — 2026-12-01

EN: The owner supplied the single requested Home screenshot in the preview.11 verification flow. It
shows the complete Italian review tooltip on two lines within the captured window, the full offline
server status wrapping in the sidebar, and the singular space count “1 appunto”. These three visual
observations pass for the captured Italian/dark configuration. The screenshot does not establish
binary identity, monitor scaling, keyboard/focus, assistive technology or sync/write behavior. No
image was copied into the repository, and no application code or preview was changed. The next owner
check is one short query-switch test; a text outcome is sufficient, with an image only if a problem
occurs. Repeating every screen is not required.

IT: L'unico screenshot Home richiesto al proprietario mostra il tooltip di ripasso completo su due
righe dentro la finestra catturata, lo stato offline del server completo a capo nella sidebar e il
contatore singolare “1 appunto”. I tre controlli visivi passano nella configurazione italiana/scura
catturata. L'immagine non certifica identità del binario, scala del monitor, tastiera/focus,
tecnologie assistive o comportamenti di salvataggio/sync. Nessuna immagine copiata nel repository,
nessuna modifica a codice o preview. Prossimo controllo: una breve prova del cambio query, con
risposta testuale sufficiente e immagine soltanto se emerge un problema, senza ripetere tutte le
viste.

### Owner search sequence confirmation — 2026-12-01

EN: Four owner screenshots show the requested sequence: Alfa in the note collection selects only
Prova Alfa as a result; entering TO-DO retains that query and sidebar result; replacing the query
with Beta shows only Prova Beta in the sidebar; returning Home retains Beta and the Beta-only
sidebar. The captured settled states pass the query/result coherence check. Home's central Recent
notes remains an unfiltered overview, so its Alfa/Beta/original-note rows are expected; its total
and space count are three. The screenshots also show the correct singular result/item wording. They
do not prove the timing of invalidation during debounce or absence of clicks between frames; those
remain separate from the existing 14-case source-linked probe. No images were copied into
publishable source, and no application code, preview or real data was modified by the agents. Next
owner acceptance can be one link-panel rejection check in a test note, with a text outcome.

IT: Quattro screenshot mostrano la sequenza richiesta: Alfa nella raccolta restituisce soltanto
Prova Alfa; passando a TO-DO restano query e risultato Alfa; sostituendo la query con Beta la
sidebar mostra soltanto Prova Beta; tornando Home restano query Beta e sidebar con sola Beta. La
coerenza query/risultati negli stati catturati è confermata. Gli Appunti recenti al centro della
Home sono un riepilogo non filtrato: Alfa, Beta e l'appunto originale sono quindi previsti, con
totale e conteggio spazio pari a tre. Confermati anche i singolari di risultato/elemento. Le
immagini non provano il momento dell'invalidazione durante debounce o eventuali clic tra frame:
queste verifiche restano distinte dal probe source-linked di 14 casi. Nessuna immagine nel codice
pubblicabile e nessuna modifica degli agenti a codice, preview o dati reali. Prossima accettazione:
una prova del rifiuto link in un appunto di test, con risposta testuale sufficiente.

## Preview.12 — grouped icon ribbon and bounded qualification, 2026-12-01

### English

The owner requested a ribbon organized like the supplied Word/Excel references, with icons and
visible separation. `ribbon.ts` and `style.css` now use full available width, flat icon tabs, a
separate Undo/Redo area and named, bordered groups spaced 14px apart (12px in compact mode). Font
and Paragraph each have two deliberate rows; the line-spacing selector has a visible icon. Styles
are separate Normal/H1/H2/H3 choices. Insert separates Pages, Tables, Images, Links, Text and
Diagrams; major commands use larger icons. Table editing moves into a contextual Table tab with
Rows, Columns, Cells/headers and Management groups, retaining the existing `can()` guards. Narrow
layouts scroll groups horizontally. Existing commands, document format/geometry, zoom, editable
gates and link-outcome checks are preserved. Live HTML geometry remains unverified.

`createRibbonIcon(key: string): SVGSVGElement` in new `ribbon-icons.ts` supplies 83 original, static
SVG mappings. Icons are decorative/nonfocusable; full IT/EN accessible names and tooltips remain on
controls. Native catalogs contain **794 keys per language**, editor fallback catalogs **202**,
including 32 new tab/group/short labels. No external icon/font package, Microsoft artwork, network
feature or dependency was added. A separate static ribbon review found the missing line-spacing cue;
it was corrected and the review closed without another concrete finding.

Other completed scopes have separate ownership and freezes. `MainWindow.Dashboard.cs` retains the
previous folder on a failed F→G route; `MainWindow.Library.cs` assigns the new folder/space only
after lookup and children reads complete. `RefreshFolderAsync(PageDto? requestedFolder = null)`
keeps existing callers; the save gate remains first. **4/4 private source-linked cases** pass,
including lookup/read/save failures and success, with no records created. Daybreak confirmed the
initial Audit Report before the fix and statically closed it in turn
`01a23371-8d36-79f3-bbe5-95dbeffec6c1`; it did not execute our probe.

`CreateItemDialog.cs` uses three type columns in a compact dialog and five when wide.
`NoteLinkDialog.cs` places the localized error beside the invalid field, associates HelpText and
keeps error plus field in one visible region. **Ten private IT/EN component scenarios** preserve raw
input/selections and leave Value/DialogResult unset on failure. SourceDialog is unchanged. An
independent finite editor review ran **130 real model/history operations** (61 accepted, 69 atomic
size rejections) and **22 unavailable-context checks**, finding no new concrete defect. These
private probes are separate from repository tests and did not mount a DOM or real window.

The owner confirmed in text that the real rejected-link test keeps the panel open and shows the
message. This records those two observations only; it does not establish actual Undo or focus.

The new immutable local candidate is `artifacts/StudyDesk-0.2.0-preview.12-20261201`: **285 files,
437,977,344 bytes**. Static consistency validation and four explicit read-only CLI diagnostics
passed. The desktop solution builds with zero warnings/errors; **224/224 selected headless native
cases** and **64/64 existing Node cases** pass. TypeScript, Vite and C# format pass. The final
publish uses the exact private r12 bundle; Vite's existing >500 kB chunk warning remains. Final
source/format/secret scan evidence is kept privately under `preview-ui-20261201-r12-root`; agent
freezes are in sibling r12-native, r12-context and r12-editor directories. No graphical Host,
Window/MainWindow, CEF/browser, desktop input, installed data/profile, VPS, GitHub operation, schema
or dependency change was used. Older previews remain untouched.

Next owner evidence is deliberately small: **one screenshot of Text at a normal compact window width
with the whole ribbon visible**. Further screenshots are requested only for a specific remaining
issue. Real keyboard, focus, scrolling, DPI, high contrast and assistive-technology behavior,
printing and installation/maintenance remain pending. Framework-dependent prerequisites are
unchanged. Static/component evidence does not establish complete visual or legal compliance.

### Italiano

Su richiesta dell'utilizzatore e con riferimento agli screenshot Word/Excel, `ribbon.ts` e
`style.css` organizzano la barra a tutta larghezza con icone, schede piatte, Annulla/Ripeti separati
e gruppi con bordo, titolo e distanza di14px (12px in compatto). Carattere e Paragrafo hanno due
righe intenzionali, Interlinea ha un'icona visibile, gli Stili sono Normale/H1/H2/H3. Inserisci
separa Pagine, Tabelle, Immagini, Collegamenti, Testo e Diagrammi; icone grandi per le azioni
principali. La scheda contestuale Tabella contiene Righe, Colonne, Celle/intestazioni e Gestione con
gli stessi guard `can()`. In stretto i gruppi scorrono orizzontalmente. Comandi, formato e geometria
documento, zoom, gate modifica e gestione esito link conservati. Resa HTML reale da provare.

Nuovo `createRibbonIcon(key: string): SVGSVGElement`: **83 mapping SVG originali**, decorativi e non
focalizzabili; nomi accessibili completi e tooltip IT/EN sui controlli. **794 chiavi native** e
**202 fallback editor** per lingua, comprese32 nuove etichette. Nessuna libreria, font, grafica
Microsoft o dipendenza aggiunta. Review statica separata chiusa dopo l'aggiunta dell'icona
Interlinea.

Le altre correzioni mantengono proprietà e freeze distinti. Dashboard/Library conservano la cartella
precedente quando F→G fallisce, assegnando nuova cartella/spazio solo dopo lookup e figli letti.
`RefreshFolderAsync(PageDto? requestedFolder = null)` conserva i chiamanti e il gate save precedente
alla navigazione. **4/4 casi privati** su sorgenti reali, nessun record creato. Audit Report
Daybreak prima della patch e chiusura statica nel turno sopra, senza esecuzione dei probe.
CreateItemDialog usa3 colonne in compatto e5 in largo; NoteLinkDialog mostra errore e campo insieme
e associa HelpText. **Dieci confronti IT/EN** conservano input/selezioni e Value/DialogResult vuoti
su errore; SourceDialog invariato. Review editor separata: **130 operazioni modello/history** (61
accettate,69 rifiuti atomici) e **22 verifiche di indisponibilità**, nessun nuovo difetto concreto.
Questi probe non si sommano ai test del repository e non usano DOM o finestre reali.

Conferma testuale dell'utilizzatore: nel caso link rifiutato il pannello resta aperto con messaggio.
Non se ne deducono Undo o focus reali. Nuova copia immutabile `.12`: **285 file,437.977.344 byte**,
validazione statica e quattro diagnostiche CLI in lettura riuscite. Build desktop0 warning/errori,
**224/224 casi nativi headless selezionati**, **64/64 Node già esistenti**, TypeScript/Vite/formato
C# verdi; bundle privato r12 esatto nel publish, warning Vite preesistente oltre500kB visibile.
Evidenze finali private nelle cartelle citate. Nessuna GUI/Window/MainWindow/CEF/browser, input
desktop, profilo reale, VPS, operazione GitHub, schema o dipendenza modificata. Preview precedenti
intatte.

Prossima evidenza mirata: **un solo screenshot della scheda Testo a larghezza finestra normale
compatta, con tutta la barra visibile**. Altre immagini solo per un problema preciso. Restano prove
reali di tastiera/focus/scorrimento/DPI/contrasto/tecnologie assistive, stampa e manutenzione;
prerequisiti invariati. Nessuna conformità visiva, accessibile o normativa completa dichiarata.

## Preview.13 — functional ribbon and physical pages, 2026-12-01

### English

The 26 owner images contain four Italian/dark .12 ribbon crops and 22 Word references. The four
application crops establish readable named groups and icons at the captured width, not keyboard,
overflow, English or print qualification. Inactive hovered tabs no longer show an active underline.
No owner image is included in publishable source. The owner requested **all** reference groups;
[the complete feature program](docs/EDITOR_FEATURE_PROGRAM.md) remains open.

The activated ribbon adds an 8×6 arrow-key quick table grid, explicit 1–20 rows/columns with
optional header, 41 literal symbols, shared IT/EN date/date-time formatting, font grow/shrink,
Select all and two original editable cover templates. Covers prepend without replacing the body.
Mixed text and future typing marks survive font operations. Rejected operations retain inputs and
the panel; context changes close utilities without applying or forcing editor focus. No dependency
was added.

`applyPageLayout(editor, layout): boolean`, `getDocumentPageLayout(attrs)` and the native shared
`DocumentLayoutContract.ReadLayout(JsonElement)` define opt-in document format 2. A closed layout
contains integer micrometers for physical width/height and four independent margins. There are 18
presets and a custom editor. Dimensions are 50–600 mm; margins 0–100 mm; remaining content axes must
be at least20 mm. Identical geometry is a no-op, including for format1. Unsupported versions are
rejected before interpretation. Raw records remain opaque in stores and ordinary format1 notes are
not automatically promoted. Native validation, standalone HTML and DOCX agree on geometry; Markdown
retains text with the existing layout limitation. Real PDF/consumer layout is pending.

The server advertises `rich-document-layout-v2`; the client refuses new layout mutations without it.
Positive/duplicate **upsert, trash and restore** receipts require the original raw content. Bounded
SHA256 witnesses are registered after full-batch validation and checked against snapshots before
return/ack: missing/older pages and different content at the same revision fail closed; legitimate
newer revisions may differ. Local pending work is retained on incompatibility. No database
migration, production deployment or real synchronization was performed.

Daybreak's preventive Audit Report is `01a23383-a9b3-7422-8c78-1cb2bf7711a6`. The final layout
review `01a233a2-42cf-70a3-8b3e-91b59da8196f` found the lifecycle receipt gap before its correction.
Static closure `01a233b0-5399-7db1-bc24-8ec53fb519dd` read the final source and found no concrete
residual in that delta. Daybreak did not execute the coordinator's tests; hashes compare contents
and do not authenticate a server or release.

Verification: **96/96 activated Node cases**, **102/102 Core layout/export cases** (49 new and53
existing), **224/224 selected native headless cases** after the receipt fix, and **2/2 targeted HTTP
capability/page-CAS cases** passed. Separate private actual-source probes cover 41 storage/server
and21 editor preservation assertions,57 final receipt/snapshot assertions and25 layout-input parser
cases; these are not additional repository test cases. Desktop/server builds have zero
warnings/errors. TypeScript, Vite, source scanning and format checks are recorded in private
`preview-ui-20261201-r13-root`; the existing >500kB Vite warning remains.

The immutable candidate `artifacts/StudyDesk-0.2.0-preview.13-20261201` has **285 files, 438,042,757
bytes**. Static consistency validation and the three root `--diagnose` commands plus the
uninstaller's read-only plan passed; no app GUI was started. Its editor is the exact private
three-file r13 bundle. Earlier .12 files remain unchanged. No Window/MainWindow, CEF/browser,
desktop input, installed data/profile, live server, Git publication or external dependency was used.
Framework-dependent prerequisites remain unchanged. The `final` packaging profile is not release
qualification.

Future equation/drawing/text-box models and controlled views are unregistered prototypes, excluded
from this candidate's activated source snapshot and bundle. They must not be reported as usable
commands. The next implementation group also includes case changes/format painter; sections,
headers/footers/page fields and the remaining program stay open. Next owner check is one test note:
create a2×3 table, undo, insert one symbol; a text outcome is enough, screenshot only on a defect.
Actual keyboard/focus, popup geometry, narrow scrolling, DPI/high contrast, assistive technology,
physical printing/PDF and installation/maintenance remain pending.

### Italiano

Le26 immagini comprendono quattro ritagli .12 italiana/scura e22 riferimenti Word. I ritagli
confermano gruppi e icone leggibili alla larghezza catturata, senza qualificare tastiera, overflow,
inglese o stampa. Hover sulle schede inattive senza falsa sottolineatura attiva. Nessuna immagine
nel codice pubblicabile. L'utilizzatore ha richiesto **tutti** i gruppi: il programma collegato
resta aperto.

Nuovi pannelli: griglia tabella8×6 da tastiera,1–20 righe/colonne con intestazione facoltativa, 41
simboli letterali, data/data-ora IT/EN con formatter condiviso, aumenta/riduci carattere, Seleziona
tutto e due frontespizi originali modificabili. Frontespizi inseriti prima del corpo senza
sostituirlo; font con tratti misti e formato della digitazione conservati. Rifiuti con
input/pannello conservati; chiusura di contesto senza applicare né forzare focus. Nessuna dipendenza
aggiunta.

Formato documento2 esplicito:18 formati fisici e misure personalizzate, quattro margini indipendenti
interi in micrometri. Lati50–600mm, margini0–100mm, area utile minima20×20mm. Geometria identica
senza transazione/promozione; note1 non convertite automaticamente e versioni sconosciute non
interpretate. Raw opaco negli archivi; policy nativa, HTML e DOCX concordi. Markdown conserva testo
con il limite già dichiarato per il layout; resa reale PDF/DOCX da provare.

Capability server `rich-document-layout-v2` prima delle mutazioni. Ricevute positive/duplicate
upsert, cestino e ripristino conservano il raw originale; prove SHA256 limitate registrate solo dopo
validazione del batch e verificate sullo snapshot prima dell'ack. Rifiutati pagina assente, versione
precedente e corpo diverso alla stessa revisione; ammessa una revisione davvero successiva. Lavoro
locale pendente conservato con server incompatibile. Nessuna migrazione o sync reale.

Audit preventivo e review finale Daybreak precedono la correzione del rilievo medio su ricevute
cestino/ripristino; il turno di chiusura sopra verifica staticamente il sorgente finale senza nuovi
rilievi concreti nel delta. Daybreak non ha eseguito i nostri test; SHA256 non autentica server o
release. Verdi **96/96 Node attivati**, **102/102 Core layout/export** (49 nuovi,53 esistenti),
**224/224 nativi headless selezionati** dopo la patch e **2/2 HTTP mirati**. Separati i probe
privati: 41 storage/server,21 editor,57 ricevute/snapshot e25 parser input; non sommati ai test
repository. Build desktop/server0 warning/errori; TypeScript, Vite, formato e scansione sorgenti
registrati privatamente; warning Vite preesistente oltre500kB visibile.

Candidata locale immutabile `.13`: **285 file,438.042.757 byte**, validazione e quattro diagnostiche
CLI in lettura riuscite; bundle privato r13 esatto di tre file. `.12` invariata. Nessuna GUI,
Window/MainWindow/CEF/browser, input desktop, profilo reale, server operativo, pubblicazione Git o
dipendenza aggiunta. Prerequisiti invariati e profilo pacchetto `final` distinto da qualifica
release.

Modelli futuri equazioni/forme/caselle e viste controllate non registrati, esclusi da sorgenti
attivati e bundle della candidata: non ancora comandi utilizzabili. Proseguono maiuscole/minuscole,
copia formato e il programma restante incluse sezioni, intestazioni/pièdipagina e campi pagina.
Prossima prova: un appunto di test, tabella2×3, Annulla, un simbolo; basta esito testuale, immagine
solo con difetto. Restano tastiera/focus/popup/scorrimento reali, DPI/contrasto/tecnologie
assistive, stampa/PDF e installazione/manutenzione.

## Git publication and clean checkout correction — 2026-12-01

EN: At the owner's explicit request, checkpoint `2e31a3d` was pushed to
`feat/study-workspace-and-design` and draft PR#6 opened towards `dev`. No merge or release was made.
GitHub passed repository quality, history secret scanning, dependency review and server tests. Its
Windows job exposed an inventory defect: the generic `recovery/` ignore rule also hid six Recovery
C# source files and one test on case-insensitive Windows. Narrow `.cs` exceptions now include those
two source directories while JSON recovery files remain ignored. An independent 490-file build/test
inventory review found no other ignore omission. A clean archive of the published commit plus only
this correction builds with zero warnings/errors;316 selected native headless tests pass. Complete
Core execution is separately tracked, not reported as passed here. The local preview binary is
unchanged. Earlier local-source scans did not include these seven ignored files; the follow-up scan
includes them and passes. Future object/text prototypes remain outside this CI-fix commit.

IT: Su ordine esplicito, checkpoint `2e31a3d` inviato al branch di lavoro e PR#6 aperta in bozza
verso `dev`, senza merge/release. GitHub ha superato formato, scansione storico, dipendenze e test
server. Il job Windows ha trovato la regola generica `recovery/` che nascondeva anche sei sorgenti
C# e un test su Windows. Eccezioni ristrette ai `.cs` delle due cartelle; JSON privati ancora
ignorati. Review indipendente su490 file build/test senza altre omissioni. Archivio pulito del
commit più sola correzione: build0 warning/errori e316 test nativi headless selezionati verdi. Suite
Core completa tracciata separatamente, non dichiarata superata qui. Binario preview locale
invariato. Le scansioni precedenti non comprendevano questi sette file ignorati; quella successiva
li include ed è verde. Prototipi futuri esclusi dal commit della correzione CI.

## Preview.14 — case changes and format painter, 2026-12-01

### English

The Text ribbon's separate icon palette offers uppercase, lowercase, sentence case, word initials
and toggle case. `changeTextCase(editor, mode, language): boolean` changes only selected text,
retaining marked runs, backward selections, block attributes and Unicode expansions. Sentence case
uses explicit punctuation/newline boundaries; it does not infer abbreviations or claim Word's exact
linguistic behavior. No selection, identical output, read-only and incompatible contexts make no
edit; a rejected size change retains the prior native snapshot and redo branch.

`captureTextFormat(editor): TextFormatSnapshot | null` captures only visual marks and first-run
paragraph alignment/spacing. `applyTextFormat(editor, snapshot): boolean` intentionally applies
those paragraph properties and replaces only visual marks, retaining target links/note identities.
The immutable, revalidated snapshot contains no text, link, GUID or OS clipboard data. It stays in
memory across note changes; the panel explains its scope. At a caret it can set future typing marks
without an empty Undo. Mixed incompatible targets are rejected atomically.

`RibbonTextTools` integrates with explicit Escape/invoker focus and context/tab/readonly/utility
closure. Only real changes return to typing; refused/no-op actions keep a localized message. Eight
original icon mappings and16 IT/EN resources are added:880 native and287 editor keys per language.
Static independent review found no reachable defect; real focus, announcements, layout and keyboard
qualification remain pending. No new dependency or document version is introduced by these commands.

Verification:19 new real ProseMirror cases;145 total Node cases comprise115 activated command/model
cases plus30 unregistered equation/drawing cases. Strict TypeScript and Vite pass; the existing

> 500kB warning remains. Desktop build is0 warnings/errors and316 selected native headless cases
> pass.270 targeted Core object-contract cases pass on the final inert codecs. The earlier clean Git
> checkpoint also completed256/256 Core and316/316 selected native cases; these are distinct runs,
> not an invented full526-case execution. Runtime workflows were compiled only on the owner's PC.

The immutable local candidate `artifacts/StudyDesk-0.2.0-preview.14-20261201` contains285 files,
438,116,582 bytes. Static validation and four explicit read-only CLI diagnostics passed. Its three
editor files exactly match the private r14 bundle; earlier preview binaries remain unchanged. No
graphical Host, Window/MainWindow, CEF/browser, desktop input or installed profile was used.

Future object work now has pure TS models, controlled view builders, bounded C# codecs and shared
fixtures. They are **not registered as application nodes or commands**. Equation parsing is inert;
drawing string APIs preflight strict UTF-8 <=32768 bytes before parsing. Daybreak identified that
missing preparse bound in Audit Report `01a233c3-75a4-7c71-8633-3bbd8b005cc6` before correction and
closed the delta statically in `01a233ca-1fef-7e63-b70b-4893156772ff`; it did not run our tests. All
format3 activation gates remain open: full schema/paste/aggregate validation, readable search/
export/print and distinct capability plus original receipt/snapshot verification. Section/header/
footer/page-field analysis remains private and unactivated. The full feature program stays open.

Next owner acceptance can be one text-only result: in a test note select mixed-case text, choose
uppercase in the Aa palette, then Undo. Send an image only if the result or layout is wrong.

### Italiano

Nuovo pannello a icone nella scheda Testo: tutto maiuscolo/minuscolo, iniziale frase, iniziali
parole e inversione. Modifica soltanto la selezione conservando tratti formattati, selezione
inversa, attributi blocco ed espansioni Unicode. La frase usa confini espliciti di punteggiatura/a
capo, senza inferire abbreviazioni o promettere lo stesso algoritmo linguistico di Word. Nessuna
modifica con selezione assente, risultato identico, sola lettura o contesto incompatibile; rifiuto
dimensione con snapshot e ramo Ripeti conservati.

Copia formato conserva solo segni visivi e allineamento/interlinea del primo tratto; Applica
sostituisce i soli segni visivi e applica intenzionalmente tali proprietà del paragrafo, mantenendo
link/identità della destinazione. Snapshot immutabile riconvalidato, senza testo, URL, GUID o
accesso alla clipboard OS; resta in memoria fra appunti con spiegazione nel pannello. Al cursore può
impostare la digitazione futura senza Undo vuoto; selezioni incompatibili rifiutate interamente.

Esc ritorna all'apertura valida; cambi contesto/scheda/sola lettura o pannello chiudono senza
applicare. Rifiuto/no-op con messaggio localizzato, solo modifica reale ritorna alla digitazione.
Otto icone originali e16 risorse nuove:880 chiavi native e287 editor per lingua. Review statica
separata senza difetti raggiungibili; focus/annunci/tastiera/layout reali ancora da qualificare.
Nessuna nuova dipendenza o versione documento per questi comandi.

Verdi19 nuovi casi PM reali;145 Node totali =115 attivati +30 equazioni/disegni non registrati.
TypeScript/Vite verdi, warning oltre500kB preesistente. Build desktop0 warning/errori e316 nativi
headless selezionati verdi;270 Core mirati sui codec inerti finali verdi. Checkout Git precedente:
256/256 Core e316/316 nativi selezionati, senza sommarli in un run526 mai eseguito. Runtime sul PC
dell'utilizzatore solo compilato. Candidata `.14`:285 file,438.116.582 byte, inventario e quattro
diagnostiche CLI in lettura verificati; bundle r14 esatto di tre file e preview precedenti intatte.
Nessuna GUI/Window/MainWindow/CEF/browser, input desktop o profilo installato.

Modelli TS, viste controllate, codec C# e fixture futuri non sono nodi/comandi attivati. Parsing
equazioni inerte; API stringa disegno con limite UTF-8 strict32768byte prima del parsing. Audit
Daybreak sopra precedente alla correzione e chiusura solo statica, non esecuzione dei nostri test.
Restano tutti i gate3: schema/paste/limiti aggregati, ricerca/export/stampa leggibili, capability
distinta e verifiche raw ricevute/snapshot. Analisi sezioni/intestazioni/footer/campi ancora
privata; programma completo aperto. Prossima prova: seleziona un testo misto in appunto di test,
Aa→maiuscolo, Annulla. Basta risposta testuale; immagine solo in caso di risultato o layout errato.

### Remote CI follow-up / Seguito CI remota

EN: After the ignore correction, GitHub's Windows run passed build,256 Core,573 complete native
boundary,28 packaging,69 maintenance,36 maintenance UI,34 producer,136 personal,82 backup and45
Python packaging cases. These remote runs are separate from the owner's PC headless whitelist. The
subsequent real CEF smoke test failed in the study workflow before search/autosave/reopen;
registration-rejection execution was skipped by CI. No complete runtime success is claimed. The
unchanged assertions now have fixed content-free study checkpoints to identify that failure. No note
contents, exception messages or personal fields are printed, and no GUI is run locally.

IT: Dopo la correzione ignore, Windows GitHub supera build,256 Core,573 nativi completi,28
packaging, 69 manutenzione,36 frontend,34 produttore,136 personali,82 backup e45 Python. Run remoti
distinti dalla whitelist headless sul PC del proprietario. Lo smoke CEF successivo fallisce nel
flusso studio, prima di ricerca/autosave/riapertura; test rifiuto registrazione saltato dalla CI.
Nessun successo runtime completo dichiarato. Aggiunti soli checkpoint fissi senza contenuti alle
verifiche invariate; nessun testo degli appunti/eccezioni o campo personale stampato e nessuna GUI
avviata localmente.

## Preview.15 — accepted compact case menu, 2026-12-02

### English

The owner accepted the actual .14 uppercase/Undo result but rejected its large inline Aa panel.
`RibbonTextTools` now uses a fixed body portal with five vertical icon choices. A dedicated compact
Format ribbon group exposes capture/apply independently. The menu never enters toolbar/document
flow. It clamps/flips within the visual viewport, owns roving focus, Up/Down/Home/End/Escape/Tab and
outside-event closure, and preserves selection/history on dismissal. Messages are a small menu
status or a four-second noninteractive notice. They do not become document content or print.

Six new pure geometry/key cases plus19 existing real ProseMirror cases pass in the focused25-case
run. The whole Node run is151/151:121 active model/command cases and30 future equation/drawing
cases. Strict TypeScript, Vite and repository Prettier pass; desktop build is0 warnings/errors and
316 selected headless native cases pass. The final inert C# codec checkpoint remains270/270 from the
preceding qualification, not a new whole-Core run. Root review additionally removes a CSS minimum
width that could defeat narrow visual-viewport clamping and places status outside the element with
role menu. The corresponding WAI-ARIA
[menu-button pattern](https://www.w3.org/WAI/ARIA/apg/patterns/menu-button/) guides semantics;
automated/static checks do not establish complete assistive-technology qualification.

Resources are882 native and289 editor keys per language. Two new pairs name the Format group and
successful application; all placeholders match. No external dependency, document version, storage
schema or live service changes in this UI correction.

The immutable local candidate `artifacts/StudyDesk-0.2.0-preview.15-20261202` has285 files,
438,125,441 bytes. Its three editor files match the private r15 bundle. Static consistency and four
explicit read-only CLI diagnostics pass; earlier candidates are unchanged. No graphical Host,
Window/MainWindow, CEF/browser, desktop input or installed profile was started locally.

The owner confirmed in text that the .15 menu appears correctly next to Aa without moving/clipping
the document. That accepts this observed configuration, not every DPI/language/keyboard/print
combination. Four further screenshots show inline Link, Table and Cover surfaces; the owner
explicitly requested the same correction everywhere, using popups where appropriate. Those surfaces,
Symbols/Date, Find/Replace and custom page settings remain the next UI task. Complex forms need a
bounded popup, not a large inline panel or an inappropriate menu role.

Remote CI on c5bc6f9 pinpointed `study-navigation-flush`: the runtime test called the low-level
OpenPageAsync directly and bypassed saved navigation. The test now invokes the real
NavigateToPageAsync, retaining its durable-row assertion. Compile-only qualification passed locally;
remote execution is pending the next push. No app persistence assertion was removed or relaxed.
Object3 models/export/transport and section/page-field work remain unactivated private preparation.

### Italiano

Il proprietario conferma maiuscolo/Annulla nella .14 ma rifiuta il grande pannello Aa nel flusso.
Nuovo menu fisso ancorato con cinque voci verticali e icone; Copia/Applica in gruppo Formato
separato. Menu fuori dal layout, con clamp/flip nel viewport, frecce/Home/End/Esc/Tab e chiusura
esterna, conservando selezione/history. Messaggi compatti nel menu o avviso non interattivo di4s,
mai nel contenuto o nella stampa. Sei nuovi casi puri+19 PM nel run25/25;151/151 Node totali (121
attivati+30 modelli futuri), TypeScript/Vite/Prettier verdi, build0 warning/errori e316 nativi
headless selezionati verdi. Codec inerti270/270 già qualificati prima, non un nuovo run Core totale.
Review root elimina min-width in conflitto con visual viewport stretto e separa status dal ruolo
menu. Pattern APG come guida, senza dichiarare qualifica assistiva completa.

882 chiavi native e289 editor per lingua, due coppie nuove e placeholder coerenti. Nessuna nuova
dipendenza/versione documento/schema/servizio. Candidata `.15`:285 file,438.125.441 byte, bundle
privato r15 esatto di tre file, inventario e quattro diagnostiche CLI in lettura verificati. Preview
precedenti intatte, nessuna GUI/Window/MainWindow/CEF/browser, input o profilo reale usato
localmente.

Conferma testuale: menu .15 corretto vicino ad Aa senza spostare/tagliare il documento. È accettata
questa configurazione osservata; non tutte le combinazioni DPI/lingua/tastiera/stampa. Altri quattro
screenshot mostrano Link/Tabella/Frontespizio nel flusso: l'utilizzatore richiede la conversione di
tutto il resto, con popup quando necessario. Sono la prossima priorità insieme a Simboli/Data,
Trova/Sostituisci e impostazioni pagina; moduli complessi in popup limitati, senza menu ARIA
impropri.

CI remota c5bc6f9 identifica `study-navigation-flush`: il test chiamava OpenPageAsync saltando la
navigazione salvante. Ora usa NavigateToPageAsync reale, con verifica durevole invariata; compilato
solo localmente, attende il prossimo run remoto. Nessuna verifica di persistenza indebolita.
Oggetti3, export/trasporto e sezioni/campi restano preparazione privata non attivata.

### Publication boundary / Confine di pubblicazione

EN: Automatic approval review rejected the expanded .15 commit/push containing unactivated object
codecs, fixtures and prototypes because the previous publication scope excluded them. The safer
publication contains only the active case/format/menu changes, their tests, documentation and the
runtime-navigation correction. Object models/codecs and their fixture qualification remain local;
their test counts above are not tests present in this publication.

IT: Revisione automatica: rifiutato il commit/push .15 ampliato con codec, fixture e prototipi non
attivati, esclusi dal perimetro precedente. La pubblicazione ristretta comprende solo comandi attivi
testo/formato/menu, test relativi, documentazione e correzione navigazione del test runtime.
Modelli/codec oggetti e loro fixture restano locali; i conteggi sopra non sono test presenti in
questa pubblicazione.

## Preview.16 — floating ribbon forms, 2026-12-02

### English

The owner's four crops show Link, Table and Cover still expanding in document flow after Aa was
accepted. All active expanding forms now use `RibbonPopover`: Table/Cover/Symbols/Date400px,
Find/Link430px and physical PageLayout600px. Existing IDs and translated controls are retained in
fixed body portals with role dialog, an accessible localized name and aria-modal false. They clamp
and flip within the visual viewport, center only when neither anchored side offers a usable form,
and scroll internally. One form is open at a time; Aa is closed explicitly when another opens. Popup
controls and gallery/grid styles work outside the toolbar. No document or toolbar height is
allocated to these forms, and none prints.

`new RibbonPopover(panel, {width, label, isAvailable, onClosed?, scrollRegion?})` exposes `isOpen`,
`open(trigger, focusTarget?)`, `close(restoreFocus)` and `refresh()`. It owns listener cleanup,
Escape, logical Tab exits, outside focus/pointer/scroll dismissal, viewport reflow and
read-only/context closure. It owns no editor commands, raw form values or persistent settings.
Search alone retains its popup while the paper scrolls to the next match; query/replace focus is
preserved. Ctrl+F/H first exposes the Text tab and focuses the corresponding retained input.
Validation refusals preserve typed values and stay open; successful edits retain existing undo
transactions and return to the editor. Insert now translates its own portal subtree. Table size
labels use Rows/Columns captions to avoid incorrect singular/plural forms.

The active editor suite passes129/129, including8 new pure placement/key cases; strict TypeScript,
Vite and Prettier pass. A clean archive of published43284bb plus exactly11 active UI files excludes
all unregistered equation/drawing/rich-object prototypes and their C# fixtures/codecs. Its Windows
solution builds with0 warnings/errors;316 selected native headless cases pass. Runtime tests are
compiled only locally. No local graphical Host, Window, CEF, browser, profile or live server was
started. Actual popup layout, DPI, assistive technology and printing remain manual qualification. No
dependency, document format, storage schema or synchronization protocol changed.

Publication uses an explicit UI/docs allowlist. The earlier broad prototype publication was rejected
by automatic approval review because it included future unactivated codecs/fixtures; the
UI-only43284bb publication succeeded. Future format3 work remains private and unactivated. Daybreak
static reports01a233de-19bc-7a50-8cd5-05756d642733 and 01a233f8-397a-7f32-93db-506882178e81 found no
concrete defects in the private export/transport snapshots;143 private transport assertions are
reported separately, not part of this UI suite.

### Italiano

I quattro ritagli mostrano Link/Tabella/Frontespizio ancora nel flusso dopo l'accettazione di Aa.
Ora tutti i moduli espandibili attivi usano `RibbonPopover`:400px per inserimento,430px per ricerca
e link,600px per impaginazione. Portali fixed nel body, dialog non modali con nome localizzato,
limiti della finestra, apertura sopra/sotto o centrata solo quando necessario e scroll interno. Un
solo modulo aperto; Aa chiude esplicitamente prima degli altri. Stili di comandi/griglie/gallerie
applicati anche fuori dalla barra; nessuno spazio sottratto al foglio e nessun popup stampato.

Contratto API identico alla sezione inglese. Escape e uscite Tab mantengono il focus logico;
chiusura da eventi esterni, cambio contesto o sola lettura con rilascio listener. La sola ricerca
resta aperta mentre il foglio raggiunge un risultato. Ctrl+F/H espone Testo e il campo corretto. Gli
errori conservano valori e popup; successo mantiene Annulla e torna all'editor. Traduzione autonoma
di Inserisci e didascalie Righe/Colonne corrette.

129/129 prove editor attive, TypeScript/Vite/Prettier verdi; copia pulita del commit pubblicato con
soli11 file UI, senza prototipi futuri. Build Windows0/0 e316 nativi selezionati senza finestre.
Runtime solo compilato localmente; nessun Host/Window/CEF/browser, profilo reale o server avviato.
Resa popup, DPI, tecnologie assistive e stampa restano da qualificare dal vivo. Dipendenze, formato
documenti, archivi e protocollo invariati. Pubblicazione limitata a UI/docs; prototipi formato3
esclusi dopo il rifiuto automatico del payload ampliato. Review e143 prove private dei prototipi
restano evidenze distinte, senza attivazione.

## Preview.17 — search anchor scroll ordering, 2026-12-02

### English

Independent static review found that Ctrl+F/H could scroll an overflowing ribbon group, open Find in
the same task and then dismiss it when the queued toolbar scroll event reached the new popup
listener. Find now closes its previous instance without clearing fields, uses instant anchor
scrolling and opens on the next animation frame. A pending opening is canceled by context changes,
read-only state, tab/tool changes, Escape or an intervening pointer. The callback also rechecks
editor lifetime/editability and the selected tab. No global scroll exception is added; the paper
scroll exception remains restricted to search result navigation.

The ordering follows the HTML Standard's
[update-rendering algorithm](https://html.spec.whatwg.org/multipage/webappapis.html#update-the-rendering):
scroll steps precede animation-frame callbacks. This source/static review is not an observed browser
test. TypeScript, formatting and the existing129 active editor tests pass after the change. The316
native headless results belong to the unchanged native .16 source and are not a second run. The new
package is produced from active clean source only; .16 and previous candidates remain immutable. No
document transaction, schema, dependency or synchronization behavior changes.

### Italiano

La review statica indipendente rileva che Ctrl+F/H poteva scorrere i gruppi, aprire Find nello
stesso task e richiuderlo con l'evento scroll già in coda. Ora chiude la precedente ricerca senza
cancellare i campi, porta istantaneamente a vista il pulsante e apre al frame successivo. Apertura
pendente cancellata da contesto, sola lettura, cambio scheda/strumento, Escape o puntatore; callback
con nuova verifica editor/scheda. Nessuna eccezione scroll globale; quella del foglio resta solo per
raggiungere risultati. Lo standard HTML sopra colloca scroll prima dei callback RAF: evidenza
normativa/statica, non prova browser osservata. TypeScript, formato e129 test attivi verdi;316
nativi si riferiscono al sorgente nativo .16 invariato, senza duplicare i conteggi. Pacchetto nuovo
da sorgente attivo pulito, candidate precedenti immutabili. Documento, schema, dipendenze e
protocollo non cambiano.

## Runtime popup regression expansion — 2026-12-02

### English

The immutable owner candidate remains preview.17; this checkpoint adds tests only, with no product
bundle or document-format activation. `VerifyRibbonPopupsAsync` in Runtime.Tests/Program.cs now
drives the actual packaged CEF DOM against a separate synthetic note. The required
`ribbonPopupsVerified` result covers Aa/Table/Cover/Link/Find/custom Page Layout in IT/EN, fixed
body portals, viewport bounds, focus/Escape and unchanged document/paper geometry. Invalid table,
physical size and link input must remain open and retain raw fields. Locale may legitimately resize
ribbon chrome, so geometry is resampled after a language change while content/raw/focus guards
remain mandatory. Overflow Ctrl+F/H and result scrolling use CEF key events; a separate same-stack
DOM-event test checks readonly/clear/load cancellation before pending frames. A real table insertion
and one Undo must restore the complete canonical fixture.

No desktop input is sent. The English low-viewport case changes only the test browser surface, not
OS DPI. Each wait is bounded and action handlers are never retried to obtain success. Cleanup
attempts renderer/language/note/viewport/timer restoration independently, retaining the first
failure and its stage. Initial strict compilation exposed braces/finally exception issues; the final
clean-source build passes with0 warnings/errors and no suppressions. The fixture script also passes
syntax parsing. Runtime execution belongs to the isolated Windows CI runner: no local Host, Window,
CEF, browser or graphical test was started.

The two test files and this status/verification documentation form the publication allowlist. Future
equation/drawing/text-box integration remains private. Independent static report
01a236d6-483b-7472-a990-e483b628f0b7 found no concrete popup boundary defect. Future search/graph
qualification is separate:82 private assertions (34new+48regressions), with the graph-integrity
finding closed statically in01a236ee-f062-7230-8e06-6deaf5806d65. Neither those probes nor private
renderer/native builds are claimed as active user features or added to the existing test counts.

### Italiano

La candidata del proprietario resta la preview.17 immutabile: questo checkpoint aggiunge soltanto
collaudo e documentazione. VerifyRibbonPopupsAsync usa il vero DOM CEF con un appunto sintetico e
richiede ribbonPopupsVerified per menu/popup IT/EN, limiti viewport, focus/Escape e geometria/
contenuto invariati. Errori di tabella, misura fisica e link mantengono moduli e valori. Dopo il
cambio lingua si ristabilizza la geometria della barra, mantenendo obbligatori raw/focus/contenuto.
Ctrl+F/H in overflow e risultati usano tasti CEF, senza input Windows; una prova DOM distinta
intercala readonly/clear/load prima dei frame. Inserimento tabella reale e singolo Annulla devono
ripristinare l'intera fixture canonica.

Attese limitate, azioni non ripetute fino al verde, ripristini indipendenti e prima eccezione/stadio
conservati. Corretti i rilievi della prima compilazione; build pulita finale0/0, senza soppressioni,
e parsing script verde. Runtime soltanto nel runner Windows CI, nessun Host/Window/CEF/browser o
test grafico locale. Pubblicazione limitata ai due file test e documenti; oggetti futuri ancora
privati. Review popup senza rilievi concreti e82 prove ricerca/grafo private restano evidenze
distinte, senza dichiarare attivazione o sommare conteggi storici.

## Preview.18 — input-focused search result scrolling, 2026-12-02

### English

CI46892650881 passed builds and the existing suites, then the newly required popup workflow stopped
at popup-find-result-scroll-it with TaskCanceledException. Previous IT case/table/cover/ link,
invalid-input and locale stages had completed. No body update or save was observed. The installed
primary ProseMirror source (`view/src/index.ts:227` and `selection.ts:94,444`) skips
scrollToSelection when its DOM selection is inactive, including while an editable view's search
input owns focus. Selection-only transactions still succeed; their scrollIntoView flag alone is
insufficient for this utility interaction.

New `scrollFindSelection(view, paperViewport)` reads current selected-position coordinates and
adjusts only the authorized #paper-scroll offsets. It does not focus, dispatch a transaction,
rewrite text or access native APIs. Its pure `findScrollOffset(target, viewport)` handles nearest
vertical/horizontal visibility, zoom overflow, small/offset viewports and invalid finite geometry.
Both navigation and replacement call it after the existing guarded dispatch; empty searches remain
no-ops. The original ProseMirror scroll flag and all data/history guards are retained.

Six geometry regressions plus all existing active editor cases pass135/135. TypeScript remains
strict. The runtime keeps the same result-scroll assertion and now distinguishes prepare/query/
Enter/result/stable phases. A passive observer verifies a real trusted CEF Enter; failure-only
diagnostics contain explicit booleans/numbers, not document/field text or exception messages. This
does not turn a source diagnosis or headless geometry case into an observed browser pass. Only the
remote runner executes Runtime.Tests; no local graphical Host/Window/CEF/browser starts.

The .18 candidate uses active published source plus an explicit UI/test/docs allowlist. It does not
include unactivated object codecs, fixtures, projects or rich-object prototypes. Earlier candidates
remain immutable. No dependency, data schema or protocol changes. Future renderer, native/export and
search/graph preparation stays private; their counts are distinct from135.

### Italiano

La CI46892650881 passa build e suite esistenti, poi la nuova prova popup si ferma sullo scroll del
risultato italiano. Completati i precedenti casi IT e rifiuti/cambio lingua; nessun aggiornamento
del testo o salvataggio osservato. I sorgenti primari ProseMirror installati confermano che la
selezione DOM inattiva può saltare lo scroll mentre Trova ha il focus. Ora scrollFindSelection legge
le coordinate della selezione e muove soltanto #paper-scroll: nessun focus, transazione, riscrittura
o API nativa. Policy pura per assi/zoom/viewport piccoli e coordinate non valide. Restano guardie e
scroll flag originali, chiamati da navigazione e sostituzione; ricerca vuota no-op.

135/135 casi editor attivi, comprese6 regressioni geometriche. Runtime mantiene l'assertion e
distingue le fasi; osserva Invio CEF trusted e raccoglie soltanto flag/numeri in errore, senza testo
o messaggi eccezione. Solo runner remoto per le prove grafiche; nessuna finestra/CEF locale. Copia
attiva pulita con allowlist esplicita, prototipi futuri esclusi, candidate precedenti immutabili.
Dipendenze, schema dati e protocollo invariati; preparazione privata futura non sommata a135.

## Preview.19 rich-document portable checkpoint, 2026-12-02

### English

This is the bounded equations/drawings/text-box increment requested from the Word references.
Portable preview.19 is staged and qualified by CI 21; the full Word program remains open. Equations
have a closed inert grammar and controlled MathML with readable fallback; DOCX writes structural
OMML plus text/source. Rectangle, ellipse, triangle, line and arrow are generated SVG in flow with
complete captions. Text boxes grow with their body and preserve all children when the frame is
updated. There is no arbitrary SVG import, free positioning, surrounding text wrap or full
LaTeX/Word compatibility. Insert/Update share one localized key for visible text, title and
accessible name; the actual IT/EN DOM check passed in the isolated Runtime run.

Format 3 requires the exact six-field layout from 2. Retained insertion promotes atomically with one
Undo; preview, refusal and no-op do not promote. Geometry edits keep version 3. Formats 1/2 reject
rich nodes without dropping unsupported raw content. Strict UTF-8 raw is at most 1 MiB; format 3
allows 10,000 document nodes plus equation AST occurrences and document depth 48. A formula allows
2,048 UTF-8 source bytes, 256 AST nodes and depth 12; drawing text allows 2,000 Unicode scalars. The
new aggregate count does not retroactively reject otherwise supported legacy format-1/2 notes.

Synchronization requires both `rich-document-layout-v2` and `rich-document-objects-v3`. Bounded raw
witnesses cover lifecycle writes/receipts and snapshots before atomic import/ack. Only the current
saved page is checked before pending work freezes; other queued intents are checked before their
POST and remain intact/unacknowledged on refusal. No server, profile or installation is changed.
Native search/graph understand supported rich content; editor Find/Replace still does not select
payload attributes. Markdown/HTML/DOCX disclose simplification and fidelity limits; native JSON
remains the full-fidelity representation, not a Word/print round-trip guarantee.

| Evidence boundary                 | Recorded result                                                                          |
| --------------------------------- | ---------------------------------------------------------------------------------------- |
| Prior native/server module inputs | 696 selected xUnit cases; historical input qualification, not an extra CI 21 run         |
| CI 21 suite logs verified by Root | Node 194, Core 747, UI 582 and remaining mandatory suites passed; separate counts        |
| Host + Runtime strict compile     | Zero warnings/errors, 24.33 seconds; compile only locally                                |
| Static composition review         | Daybreak `01a23730-befd-7560-bc2d-79b2305f99a9`: no concrete finding in its scope        |
| Rich Runtime workflow, CI 21      | All eleven flags and five final verified results true; separate factory rejection passed |
| Preview.19 staging                | 285 files, 438,223,465 bytes; four read-only CLI checks exit 0                           |
| Earlier preview.18 CI             | `2141ee0`, run `46896954760` green; excludes rich objects                                |

These are not a single summed test total. Runtime qualification covers only its explicit CEF/DOM
scenarios; `richProcessRestartExecuted=false`. Visual appearance, physical keyboard, true process
restart, Word/LibreOffice, print/PDF, high-DPI and assistive technology remain unqualified.
Sections/columns, headers/footers/page fields, paragraph spacing/borders, richer styles/tables,
image controls and other matrix items remain open. Later additions need their own schema/capability
and validation contracts.

### Italiano

È l'incremento circoscritto equazioni/forme/caselle richiesto dai riferimenti Word. La preview
portabile .19 ha staging valido e CI 21 superata; l'intero programma Word resta aperto. Equazioni
inerti con grammatica chiusa, MathML controllato e testo di riserva; DOCX con OMML strutturale e
testo/sorgente. Rettangolo, ellisse, triangolo, linea e freccia sono SVG generati nel flusso con
didascalia completa. Le caselle crescono e conservano tutti i figli quando si aggiorna la cornice.
Nessun SVG arbitrario importato, posizionamento libero, avvolgimento o Word/LaTeX completo.
Inserisci/Aggiorna condividono la chiave per testo, titolo e nome accessibile IT/EN; la prova DOM
reale è superata nel run Runtime isolato.

Formato 3 esplicito con gli stessi sei campi geometrici del 2. Inserimento trattenuto e promozione
sono atomici con un solo Annulla; anteprima, errore e no-op non promuovono. Cambiare geometria in 3
non retrocede a 2; 1/2 rifiutano i nodi nuovi senza eliminare raw non supportato. Limiti UTF-8: raw
1 MiB, totale 10.000 nodi documento più occorrenze AST, profondità documento 48. Formula: 2.048
byte, 256 nodi AST, profondità 12; testo forma 2.000 scalari Unicode. Nessun nuovo limite aggregato
retroattivo sulle note 1/2 valide.

Server con entrambe le capability 2 e 3, prove raw limitate su operazioni/ricevute/snapshot prima di
import/conferme atomici. Solo la pagina corrente salvata è controllata prima di congelare la coda;
gli altri intenti sono controllati prima del proprio POST e restano integri/non confermati in caso
di rifiuto. Nessuna migrazione automatica, distribuzione server, attivazione profilo o
installazione. Ricerca nativa e grafo usano proiezioni semantiche; Trova/Sostituisci non raggiunge
gli attributi delle equazioni/forme. Export leggibili con avvisi; JSON nativo resta la
rappresentazione completa.

Evidenze separate: 696 xUnit selezionati degli input precedenti; 194 Node in un solo run; nuova
compilazione Host/Runtime riuscita in 24,33 secondi con zero avvisi/errori, senza esecuzione locale.
Review statica Daybreak sopra senza rilievi concreti nel perimetro letto. CI 21 supera undici flag
ricchi e cinque risultati finali, entrambi gli scenari Runtime; staging .19 valido con 285 file,
438.223.465 byte e quattro CLI di sola lettura a uscita 0. Root ha verificato Node 194/Core 747/UI
582 e le altre suite nei log. La CI verde .18 non contiene oggetti ricchi. Nessuna somma fra run.
CEF/DOM è limitato agli scenari espliciti; resta `richProcessRestartExecuted=false`. Verifica
visiva, tastiera fisica, vero riavvio, Word, stampa/PDF, alta densità e tecnologie assistive
rimangono aperti. Sezioni, colonne, intestazioni/piè di pagina, campi, stili e programma restante
sono ancora aperti.
