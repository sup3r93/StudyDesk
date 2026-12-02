# Isolated Windows CEF runtime check

## Status / Stato

**Preview.19 Runtime qualification passed.**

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

Manual and consumer gates below remain unchanged.

**Qualifica Runtime preview.19 superata.**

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

I gate manuali e consumer sotto restano invariati.

## Commands / Comandi

Executable project / Progetto eseguibile:
`desktop/tests/StudyDesk.Desktop.Runtime.Tests/StudyDesk.Desktop.Runtime.Tests.csproj`.

After the Release build of the actual format-3 editor, run both commands from the repository root,
**only on an isolated Windows x64 CI runner**. This is an executable smoke check, not an xUnit
assembly. Do not run it on the owner's working PC.

Dopo il build Release dell'editor effettivo del formato 3, eseguire entrambi i comandi dalla radice
del repository, **soltanto su un runner CI Windows x64 isolato**. È una verifica eseguibile, non un
assembly xUnit. Non eseguirla sul PC in uso del proprietario.

```powershell
dotnet run --project desktop/tests/StudyDesk.Desktop.Runtime.Tests/StudyDesk.Desktop.Runtime.Tests.csproj --configuration Release --no-build
dotnet run --project desktop/tests/StudyDesk.Desktop.Runtime.Tests/StudyDesk.Desktop.Runtime.Tests.csproj --configuration Release --no-build -- --reject-editor-factory
```

## English

### Isolation and native boundaries

The probe creates real offscreen WPF windows and CEF using a new private synthetic workspace.
Desktop paths are overridden only for its process and restored afterwards; existing notes,
configuration and server credentials are not used. Offscreen controls can still affect focus, which
is why CI isolation is mandatory.

Input includes programmatic WPF field values, explicitly identified DOM events and CEF
`SendKeyEvent`/`SendMouseClickEvent` directed to the embedded browser. It does not inject Windows
keyboard/mouse input or use physical desktop devices. A DOM-dispatch cancellation test is distinct
from a trusted CEF key/default-action test. Browser network access remains blocked by the production
local-origin/request/factory policies. The bridge validates the actual main frame and URL
synchronously before the CEF wrapper expires; only immutable sender facts and bounded messages reach
the dispatcher, with channel/page/session/sequence checks still mandatory.

Both scenarios reject an app-local `d3dcompiler_47.dll`. The production bootstrap retains the
verified Windows system compiler until CEF shutdown while preserving the full upstream dependency
check; it does not redistribute a compiler or disable the GPU to bypass failures. Separate native
boundary tests cover other missing dependencies and incorrectly resolved modules. This checks the
current runner, not prerequisites on a clean PC.

### Required scenarios

- **Ordinary run:** editor-ready acknowledgement, enabled commands, real oversized CEF IPC rejected
  before the native subscriber, empty/existing-note and navigation checks, actual autosave, native
  close and SQLite reopen. Study controls exercise dates without Tab, preservation of an impossible
  date, the real source-form Save handler, source create/edit/remove, language changes and durable
  metadata after navigation/reopen.
- **Popups:** case, table, cover, link, Find and custom Page Layout in Italian and English. Opening,
  Escape, validation and language refresh must preserve the required raw values, body and focus,
  with fixed/body-owned, viewport-clamped surfaces and unchanged paper scroll/toolbar geometry.
  Geometry is compared within one language; locale reflow starts a new stabilized baseline. Table
  and Page Layout retain error feedback after language refresh; Link's existing consumer clears that
  feedback, so its locale check requires retained values/open popup instead. Find retains
  query/replacement across reopening, navigates with Enter and scrolls the paper while query focus
  remains. Deferred opening and same-stack readonly/clear/load cancellation remain required. A
  constrained CEF viewport checks footer reachability; one real table insertion and one CEF Undo
  must restore the complete original snapshot.
- **Rich objects:** the actual format-3 renderer is required; a format-2-only bundle cannot pass.
  `RichRuntimeWorkflow.cs` uses embedded fixtures and requires all eleven flags below. Synthetic
  notes pass the normal navigation save barrier, explicit native edit loading, CAS save and fresh
  native editor sessions. Inert actions preserve snapshots and IPC/save counters; insertion/update
  requires exactly one retained change and one real Undo. All three rich records must retain exact
  body/study data through native close and a new SQLite connection; disposal with a rich preview
  open must produce no late change.
- **Factory rejection:** `--reject-editor-factory` injects one failed native registrar invocation in
  the real CEF context-initialized callback, never a JavaScript imitation. Exit zero requires the
  failed gate, no packaged navigation, disabled document commands and zero bridge events. The
  production default still uses real native registration.

### Document equality after Undo

View-only/refused actions keep the exact original JSON. After a retained edit and one real Undo, the
native assertion compares the entire parsed document with `JsonElement.DeepEquals`; the renderer
independently requires the original parsed body and native counters require two changes. This
preserves every value, attribute, node and array order while allowing .NET's escaped Unicode and
JavaScript's literal characters to represent the same JSON. Exact saved-content, receipt, snapshot
and fresh-reload comparisons remain unchanged. A spelling difference in JSON escaping is not a
document mutation; an altered payload, layout or body still fails.

### Input timing, deadlines and cleanup

An independent selection click waits passively for **at least 501 ms** after the last trusted
renderer mousedown has completed bubbling. Observer installation is a conservative baseline for an
unobserved earlier click; an unfinished event is not ready. Only then are CSS/view/DPI coordinates
checked and **one CEF down/up pair** sent with `clickCount=1`. This keeps the gesture outside
ProseMirror's 500 ms multi-click window without resetting private input state. It does not establish
the timing of a past failure or qualify double-click behavior.

Limits remain **240 s overall, 120 s for the rich workflow, 5 s per observation/operation and 2 s
for failure-only diagnostics**. Read-only polling stays within those bounds; actions are not
retried, assertions are not skipped, and no fallback click, focus or alternative command substitutes
for a failure. Popup fixtures declare canonical document defaults so focus/default materialization
is not mistaken for an edit.

Before cleanup, diagnostics report only fixed stages, flags, counters, finite coordinates/bounds and
time gaps, checkpoint booleans and exception type names. They never log document/source/query text,
labels, identifiers, paths, URLs, tokens or absolute event timestamps. The first failure and its
stage take precedence; diagnostic or cleanup errors cannot replace them. Cleanup independently
attempts fixture/listener removal, locale, original native note/edit mode, viewport and exact prior
autosave state restoration. Success requires cleanup to pass; no product debug API remains.

`richProcessRestartExecuted=false` is explicit: fresh native sessions and post-close SQLite reads
are same-process checks. Full CEF process restart remains a separate gate. Fixture viewport/DPI
measurements do not qualify other DPI settings, physical keyboard behavior, screen readers, visual
appearance or Word/PDF/print fidelity.

## Italiano

### Isolamento e confini nativi

La prova crea vere finestre WPF fuori schermo e CEF con un nuovo archivio sintetico privato. I
percorsi desktop sono sostituiti solo nel proprio processo e poi ripristinati; non vengono usati
appunti, configurazioni o credenziali server esistenti. I controlli fuori schermo possono comunque
influire sul focus: l'isolamento CI resta obbligatorio.

Gli input comprendono valori WPF assegnati da programma, eventi DOM esplicitamente distinti ed
eventi CEF `SendKeyEvent`/`SendMouseClickEvent` indirizzati al browser incorporato. Non vengono
iniettati input Windows da tastiera/mouse né usati dispositivi fisici del desktop. La prova di
annullamento tramite evento DOM è distinta da un tasto CEF trusted e dal suo comportamento
predefinito. Il blocco rete del browser resta affidato alle policy di produzione per origine locale,
richieste e factory. Il bridge verifica frame principale e URL reali prima della scadenza del
wrapper CEF; al dispatcher passano soltanto dati immutabili del mittente e messaggi limitati,
mantenendo i controlli di canale, pagina, sessione e sequenza.

Entrambi gli scenari rifiutano `d3dcompiler_47.dll` locale. Il bootstrap di produzione mantiene il
modulo di sistema Windows verificato fino alla chiusura CEF, preservando il controllo completo delle
dipendenze upstream; non ridistribuisce un compilatore né disattiva la GPU per aggirare errori. Test
nativi separati coprono altre dipendenze mancanti e moduli risolti in percorsi errati. È una
verifica del runner attuale, non dei prerequisiti su un PC pulito.

### Scenari obbligatori

- **Esecuzione ordinaria:** conferma editor-ready, comandi abilitati, IPC CEF troppo grande respinto
  prima del subscriber nativo, stati vuoti/appunti esistenti e navigazione, autosave reale, chiusura
  nativa e riapertura SQLite. I controlli di studio verificano date senza Tab, conservazione di una
  data impossibile, vero handler Salva del modulo fonti, creazione/modifica/rimozione delle fonti,
  cambio lingua e metadata persistenti dopo navigazione/riapertura.
- **Popup:** maiuscole/minuscole, tabella, frontespizio, link, Trova e pagina personalizzata in
  IT/EN. Apertura, Escape, validazione e cambio lingua devono conservare valori grezzi, testo e
  focus richiesti, con popup fixed nel body, contenuti nel viewport e geometria/scroll del foglio
  invariati. Il confronto geometrico avviene nella stessa lingua; dopo il cambio lingua si
  acquisisce una nuova base stabile. Tabella e pagina conservano anche il feedback d'errore; il
  consumer Link esistente lo azzera al cambio lingua, quindi si richiedono valori conservati e popup
  aperto. Trova conserva query/sostituzione alla riapertura, raggiunge un risultato con Invio e fa
  scorrere il foglio mantenendo il focus nella query. Restano obbligatori apertura differita e
  annullamento readonly, clear o load nello stesso stack. Un viewport CEF ristretto verifica il
  footer raggiungibile; una vera tabella inserita e un solo Undo CEF devono ripristinare lo snapshot
  completo.
- **Oggetti ricchi:** è richiesto il renderer effettivo del formato 3; un bundle solo formato 2 non
  può passare. `RichRuntimeWorkflow.cs` usa fixture embedded e richiede tutti gli undici flag sotto.
  Gli appunti sintetici attraversano barriera di navigazione, apertura nativa esplicita in modifica,
  save CAS e nuova sessione editor. Le azioni inerti conservano snapshot e contatori IPC/save;
  inserimento/modifica richiedono una sola modifica conservata e un vero Undo. Tutti e tre i record
  ricchi devono conservare body/study esatti dopo chiusura nativa e nuova connessione SQLite; il
  disposal con anteprima ricca aperta non deve produrre modifiche tardive.
- **Rifiuto factory:** `--reject-editor-factory` inietta una sola invocazione fallita del registrar
  nativo nel vero callback di inizializzazione CEF, mai un'imitazione JavaScript. L'uscita zero
  richiede gate fallito, nessuna navigazione editor, comandi disabilitati e zero eventi bridge. In
  produzione resta predefinita la registrazione nativa reale.

### Uguaglianza del documento dopo Annulla

Azioni di sola lettura e rifiuti conservano il JSON originale esatto. Dopo un edit trattenuto e un
vero Annulla, il controllo nativo confronta l'intero documento parsato con `JsonElement.DeepEquals`;
il renderer richiede separatamente il corpo parsato originale e i contatori nativi richiedono due
modifiche. Restano confrontati ogni valore, attributo, nodo e ordine degli array, consentendo che
escape Unicode .NET e caratteri letterali JavaScript rappresentino lo stesso JSON. I confronti
esatti di contenuto salvato, ricevute, snapshot e ricarica restano invariati. Una differenza negli
escape JSON non modifica il documento; un payload, layout o corpo alterato continua a fallire.

### Tempi di input, limiti e ripristino

Il singolo clic indipendente attende passivamente **almeno 501 ms** dall'ultimo mousedown trusted
completato nel renderer. L'installazione dell'observer è una base conservativa per clic precedenti
non osservati; un evento incompleto non è pronto. Solo dopo si verificano coordinate CSS/view/DPI e
si invia **una sola coppia CEF down/up** con `clickCount=1`. Il gesto resta fuori dalla finestra
multiclick ProseMirror di 500 ms, senza azzerarne lo stato privato. Non dimostra i tempi di un
errore passato e non qualifica il doppio clic.

Restano **240 s complessivi, 120 s per il flusso ricco, 5 s per osservazione/operazione e 2 s per la
diagnostica soltanto dopo un errore**. Il polling di sola lettura resta entro questi limiti; nessun
retry delle azioni, assertion saltata o fallback di clic, focus o comando alternativo sostituisce un
fallimento. Le fixture popup dichiarano i default canonici del documento per non scambiare focus o
materializzazione dei default per modifiche.

Prima del cleanup si registrano soltanto stadi fissi, flag, contatori, coordinate/misure finite,
delta temporali, checkpoint booleani e tipi di eccezione. Mai testo, sorgente, query, etichette,
identificativi, percorsi, URL, token o timestamp assoluti degli eventi. Il primo errore e il suo
stadio restano prioritari; problemi di diagnostica o cleanup non li sostituiscono. Il ripristino
tenta separatamente rimozione fixture/listener, lingua, appunto/modalità nativi originali, viewport
e stato esatto precedente dell'autosalvataggio. Il successo richiede anche il cleanup; non resta
un'API debug nel prodotto.

`richProcessRestartExecuted=false` resta esplicito: nuova sessione nativa e rilettura SQLite dopo la
chiusura sono prove nello stesso processo. Il riavvio completo CEF rimane un gate separato. Le
misure della fixture non qualificano altri DPI, tastiera fisica, lettori di schermo, resa visiva o
fedeltà Word/PDF/stampa.

## Required rich flags / Flag ricchi obbligatori

All eleven must be true / Devono essere tutti e undici true.

| Flag                    | English                                               | Italiano                                                    |
| ----------------------- | ----------------------------------------------------- | ----------------------------------------------------------- |
| `popupSurfaces`         | Popup bounds, ownership and focus                     | Geometria, ownership e focus dei popup                      |
| `localizedNames`        | Visible/title/accessible Insert–Update names in IT/EN | Nomi Inserisci–Aggiorna visibili/title/accessibili in IT/EN |
| `invalidInputs`         | Rejected raw values retained                          | Valori grezzi respinti e conservati                         |
| `previewNoMutation`     | Preview without document/IPC/save mutation            | Anteprima senza modifiche documento/IPC/save                |
| `equations`             | Actual equation rendering                             | Resa effettiva delle equazioni                              |
| `fiveDrawings`          | All five supported drawing kinds                      | Tutti e cinque i tipi di forma                              |
| `textBoxBody`           | Expanding frame with complete child content           | Frame espandibile con contenuto figlio integro              |
| `selectionSemantics`    | Rich and ordinary selection behavior                  | Semantica della selezione ricca e ordinaria                 |
| `readonlyContexts`      | Readonly/context cancellation                         | Annullamento readonly/cambio contesto                       |
| `nativeSaveFreshReload` | Durable native save and fresh-session reload          | Salvataggio nativo persistente e reload in nuova sessione   |
| `nodeViewLifetime`      | Detached node-view cleanup                            | Cleanup delle node view rimosse                             |
