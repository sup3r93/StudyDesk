# Real Chromium runtime check

This project is an executable smoke check, not an xUnit test assembly. Run it only on an isolated
Windows x64 CI runner after building the bundled editor. It creates native windows and CEF; do not
run it locally while the owner needs an undisturbed PC:

```powershell
dotnet run --project desktop/tests/StudyDesk.Desktop.Runtime.Tests/StudyDesk.Desktop.Runtime.Tests.csproj
```

A separate rejection scenario must also pass:

```powershell
dotnet run --project desktop/tests/StudyDesk.Desktop.Runtime.Tests/StudyDesk.Desktop.Runtime.Tests.csproj -- --reject-editor-factory
```

The negative scenario injects an internal native registrar that returns false inside the actual CEF
context-initialized callback, never from JavaScript. Exit zero requires exactly one registrar
invocation, an observed failed gate, no packaged navigation, disabled document commands and zero
bridge events. Production continues to use the real native registration method by default. The
ordinary run also sends an oversized envelope through real CEF IPC and requires rejection before any
native subscriber receives it.

The check creates the actual native `MainWindow` outside the visible desktop, without activating it
or sending keyboard/mouse input. It uses a newly generated private synthetic workspace and overrides
all desktop path settings for its own process. Existing configuration, notes and server credentials
are never used. Output contains only verification flags, protocol counters and exception type names.

An exit code of zero requires the native editor-ready acknowledgement, enabled document commands, a
synthetic editor change observed through native IPC, the actual autosave transaction, the native
close pipeline and successful database rereading. It does not replace a visual, keyboard or
screen-reader review of the application.

The production bridge checks CEF's actual originating main frame and URL synchronously before its
wrapper expires. Only immutable sender facts and the bounded message then cross to WPF's dispatcher;
the document channel, page identifier, session identifier and sequence checks remain mandatory. The
runtime regression protects this boundary when the pinned CefSharp version changes.

Both scenarios refuse an app-local `d3dcompiler_47.dll` and use the production bootstrap's full
upstream dependency check plus verified, retained Windows system module. No GPU-disabling flag is
added. Separate native tests reject another missing dependency, an unavailable system compiler, an
app-local compiler and an incorrectly resolved native module. This is a check of the current test
machine, not qualification of installation prerequisites on a clean PC.

## Italiano

Questo progetto è una verifica eseguibile, non un assembly xUnit. Eseguilo soltanto su un runner CI
Windows x64 isolato dopo aver compilato il pacchetto editor, usando il comando sopra. Crea finestre
native e CEF: non eseguirlo sul PC locale mentre il proprietario deve usarlo indisturbato.

Anche lo scenario separato di rifiuto, eseguito con `--reject-editor-factory` come sopra, deve
passare. La prova negativa inietta un registrar nativo interno che restituisce false nel vero
callback di inizializzazione CEF, mai da JavaScript. L'uscita zero richiede una sola invocazione, il
gate effettivamente fallito, nessuna navigazione editor, comandi disabilitati e zero eventi del
bridge. In produzione il percorso predefinito continua a usare la vera registrazione nativa. La
prova ordinaria invia inoltre un messaggio troppo grande attraverso l'IPC CEF reale e verifica che
venga respinto prima di raggiungere il subscriber nativo.

La prova crea la vera `MainWindow` fuori dall'area visibile, senza attivarla e senza inviare input
da tastiera o mouse. Usa un nuovo archivio sintetico privato e sostituisce tutti i percorsi desktop
solo nel proprio processo. Non usa configurazioni, appunti o credenziali server esistenti. L'output
contiene soltanto esiti, contatori del protocollo e nomi dei tipi di eccezione.

Il codice di uscita zero richiede conferma effettiva dell'editor, comandi abilitati, modifica
sintetica ricevuta tramite IPC, salvataggio automatico reale, chiusura nativa e rilettura del
database. Non sostituisce le verifiche visive, da tastiera o con lettore di schermo.

Il collegamento di produzione verifica sincronicamente frame principale e URL effettivi di CEF prima
che il relativo wrapper scada. Solo dati immutabili e il messaggio limitato passano poi al
dispatcher WPF; restano obbligatori i controlli di canale, pagina, sessione e sequenza. La
regressione protegge questo confine quando viene aggiornata la versione CefSharp fissata nel
progetto.

Entrambi gli scenari rifiutano `d3dcompiler_47.dll` locale e usano il controllo completo delle
dipendenze e il modulo di sistema Windows verificato e mantenuto in memoria fino alla chiusura CEF.
Non vengono aggiunte opzioni per disattivare la GPU. Test nativi separati rifiutano altre dipendenze
mancanti, compilatore di sistema non caricabile, copia locale e modulo risolto nel percorso errato.
La verifica riguarda il PC di test attuale, non qualifica i prerequisiti su un PC pulito.

## Extended study workflow

The expanded ordinary probe also selects the native Progress controls, types dates without Tab,
checks preservation of an impossible date, runs the actual WPF source-form Save handler, applies
source create/edit/remove through native helpers, switches language and checks metadata after note
navigation and close/reopen. Its modal forms stay offscreen and receive programmatic WPF field
values; this is distinct from physical keyboard/mouse or visual testing. It does create windows and
may affect focus through native control behavior: do not run it while the owner needs an undisturbed
desktop session. The expanded study scenario has not yet been executed in this phase.

La prova ordinaria ampliata usa anche i controlli Avanzamento, date digitate senza Tab,
conservazione di una data impossibile, handler Salva del vero modulo WPF delle fonti,
creazione/modifica/rimozione tramite helper nativi, cambio lingua e verifica dopo navigazione e
riapertura. I moduli sono fuori schermo e ricevono valori WPF da programma: non equivale a input
fisico o verifica visiva. Crea comunque finestre e i controlli nativi possono influire sul focus:
non eseguirla quando il PC deve restare indisturbato. Lo scenario di studio ampliato non è ancora
stato eseguito in questa fase.

## Home and collection navigation — prepared, not executed

The ordinary probe now also invokes the real Home and all-notes buttons, compares the displayed note
count with its isolated local archive, selects a collection row and verifies that body and study
metadata remain unchanged. The new Home/theme/navigation workflow has been compiled, but has not
been executed while the owner needs the PC. Pure dashboard projection and bounded image reader tests
run separately without windows.

La prova ordinaria usa anche i veri pulsanti Home e Tutti gli appunti, confronta il conteggio con
l’archivio locale isolato, seleziona una riga e verifica che testo e metadata restino invariati. Il
nuovo flusso Home/temi/navigazione è compilato ma non è stato eseguito mentre il PC deve restare
indisturbato. I test della proiezione Home e del lettore immagini sono separati e non aprono
finestre.

## Packaged popup workflow — prepared for CI execution

The ordinary scenario now requires `ribbonPopupsVerified` in addition to every previous flag. A
separate synthetic long note exercises the actual body portals for the case menu, table, cover,
link, Find and custom Page Layout in Italian and English. Opening and Escape must retain the note
body, paper viewport bounds/scroll position and toolbar height; surfaces must be fixed, inside the
CEF viewport, correctly owned by `document.body`, and expose menu/dialog semantics and focus.
Read-only browsing and rejected input must not emit a native editor message. The geometry invariant
compares opening/closing within the same language. A language change may legitimately reflow the
narrow ribbon, so only that transition starts a new stabilized geometry baseline; raw values,
snapshot, focus and fixed/clamped popup bounds remain independently required.

Table dimensions outside 1–20, an incomplete physical dimension and an unsafe link exercise the real
validation handlers. The popup and raw values must survive rejection and language refresh. Initial
error feedback is required. Table/Page Layout feedback is also checked after locale refresh; the
existing Link consumer clears its feedback on locale refresh, so its locale check requires the raw
value and open popup rather than claiming that message persists. Find query and replacement strings
must survive Escape/reopening, and Enter must navigate to a real match while the query keeps focus
and the paper region scrolls.

The fixture narrows only its toolbar to force actual horizontal overflow. CEF `SendKeyEvent`
delivers Ctrl+F, Ctrl+H and Escape to the renderer; no Windows keyboard input is sent. The test
requires the deferred Find popup to remain open after the opening scroll/frame, preserve its fields
and focus the requested query/replacement input. A separate deterministic interleaving dispatches a
DOM key event and immediately invokes the existing read-only, clear or load bridge in the same
renderer stack. After two real animation frames the pending Find must remain cancelled, without
old-field focus, a changed-message IPC or an unexpected snapshot. This interleaving tests the DOM
handler cancellation path; it is not presented as a trusted/native-key default-action test.

One English custom-layout case temporarily makes the embedded CEF surface 800 by 420 WPF units. The
measured CSS viewport is checked, the 600-pixel form must remain clamped, and its Apply footer must
be reachable by scrolling the popup without moving the paper. These are fixture dimensions, not DPI
or operating-system settings. A successful real table insertion must close its popup and focus the
editor; exactly one CEF Ctrl+Z must restore the complete original body snapshot.

Each asynchronous assertion has a five-second bound and the existing overall scenario deadline is
retained. Flags/stages and exception type names remain content-free. Actions are not retried until
they happen to pass. Cleanup restores the toolbar style, language, browser dimensions, original
native note/edit mode and the exact prior autosave timer state. The fixture is removed from the
renderer; no debug API is added to the shipped product.

This extension is compiled locally only. Runtime results are pending execution on the CI runner; no
local Host/Window/CEF, simulated DOM, browser or desktop input was run for its preparation. It does
not qualify visual appearance, physical keyboard behavior, screen readers or other DPI levels.

### Italiano

Lo scenario ordinario richiede anche `ribbonPopupsVerified`, mantenendo tutti gli esiti precedenti.
Un appunto lungo sintetico separato verifica i veri popup nel body per maiuscole/minuscole, tabella,
frontespizi, collegamento, ricerca e pagina personalizzata, in italiano e inglese. Apertura ed
Escape devono conservare testo, geometria e posizione di scorrimento del foglio e altezza della
toolbar. I popup devono essere fixed, dentro il viewport CEF, appartenere al body, avere ruoli
menu/dialog e il focus previsto. Consultazione ed errori non devono produrre IPC di modifica
dell’appunto. La geometria confronta apertura/chiusura nella stessa lingua. Il cambio lingua può
legittimamente far andare a capo i testi della ribbon stretta: soltanto dopo questa transizione si
acquisisce una nuova base geometrica stabile, mantenendo obbligatori valori grezzi, snapshot, focus
e posizione fixed entro i bordi del viewport.

Dimensioni tabella non valide, misura fisica incompleta e collegamento non consentito usano i veri
handler. Il rifiuto conserva popup e valori grezzi, anche cambiando lingua. Il feedback iniziale è
obbligatorio; per tabella e pagina viene verificato anche dopo il cambio lingua. Il codice Link
esistente azzera invece il feedback al cambio lingua: per questo caso si verificano valori e popup,
senza dichiarare che il messaggio persista. Query e sostituzione sopravvivono a chiusura e
riapertura; Invio raggiunge un risultato reale facendo scorrere il foglio e mantenendo il focus
nella query.

La sola toolbar della fixture viene ristretta per provocare overflow orizzontale effettivo.
`SendKeyEvent` invia Ctrl+F, Ctrl+H ed Escape al renderer CEF, senza input Windows. La ricerca
differita deve restare aperta dopo scroll/frame, conservare i campi e focalizzare quello richiesto.
Una prova distinta genera un evento DOM e chiama subito readonly, clear o load nello stesso stack
del renderer: dopo due frame reali la ricerca pendente deve essere annullata senza focus su campi
precedenti, IPC di modifica o snapshot inatteso. Questa parte verifica l’handler DOM, non viene
presentata come prova del comportamento predefinito di un tasto nativo.

Un caso pagina in inglese usa temporaneamente la superficie CEF a 800×420 unità WPF, ne controlla il
viewport CSS effettivo e verifica che la form da 600 pixel resti contenuta e il pulsante Applica sia
raggiungibile facendo scorrere solo il popup. Non cambia DPI o impostazioni del sistema. Una vera
tabella inserita deve chiudere il popup e riportare il focus al documento; un solo Ctrl+Z CEF deve
ripristinare lo snapshot completo del testo originale.

Ogni attesa è limitata a cinque secondi e resta il limite complessivo preesistente. Azioni e
inserimenti non vengono ripetuti fino a ottenere verde. L’output contiene solo esiti, stadi e tipi
di eccezione. Il finally ripristina stile toolbar, lingua, dimensioni CEF, appunto nativo originale
con la sua modalità lettura/modifica e stato precedente del timer autosave. La fixture viene
eliminata; nessuna API debug entra nel prodotto distribuito.

Questa estensione viene soltanto compilata in locale; l’esito runtime attende il runner CI. Non sono
stati avviati Host, Window, CEF, browser o DOM simulato né inviato input desktop per prepararla. Non
qualifica resa visiva, tastiera fisica, lettori di schermo o altre densità dello schermo.

The synthetic popup fixture enters editing explicitly through the existing native loader only after
normal navigation has completed its save barrier. Navigation alone opens a read view. The caller’s
original edit/read mode is restored before the following study workflow. The fixture declares the
production default document/paragraph attributes explicitly and uses ASCII text; the single-Undo
body comparison and the final durable raw JSON comparison therefore share the same canonical
representation rather than interpreting focus/default materialization as an edit.

La fixture dei popup entra esplicitamente in modifica tramite il loader nativo esistente, soltanto
dopo la barriera di salvataggio della normale navigazione: la sola navigazione apre una vista in
lettura. La modalità iniziale viene ripristinata prima del flusso di studio successivo. La fixture
dichiara esplicitamente gli attributi predefiniti del documento e dei paragrafi e usa testo ASCII;
confronto dopo un solo Undo e confronto JSON persistente condividono quindi la rappresentazione
canonica, senza scambiare focus o materializzazione dei default per modifiche dell’utente.

Cleanup records its first failure separately from the primary scenario failure. The original
exception and stage take precedence, with `ExceptionDispatchInfo` rethrow outside `finally`; no
successful result is returned until cleanup has been checked. Renderer removal, language and
native-note restoration are attempted independently, followed by separate width, height and timer
restoration attempts even when an earlier cleanup step fails. No diagnostic suppression is used.

Il ripristino registra separatamente il proprio primo errore. Eccezione e stadio originali della
prova mantengono la precedenza, con rilancio tramite `ExceptionDispatchInfo` fuori dal `finally`; il
successo viene restituito soltanto dopo aver valutato il ripristino. Rimozione fixture, lingua e
appunto sono tentati separatamente, così come larghezza, altezza e timer anche in caso di errore
precedente nel cleanup. Non vengono usate soppressioni dei diagnostici.

## Search failure diagnostics

The first expanded CI attempt (run 46892650881, commit d80da2c) reached the Italian Find-result
scroll stage and timed out; earlier Italian popup/invalid-input/locale stages passed. This is not a
passing qualification of the complete matrix. The next run distinguishes search preparation, query
retention, Enter dispatch, result scrolling and stable layout with separate stage names. On failure,
before outer cleanup, it samples only booleans and numbers: popup/focus/retained-field flags,
unchanged snapshot, query key counts, whether trusted Enter was observed/prevented, numeric match
count, paper scroll positions/heights and whether DOM selection endpoints belong to the editor. No
query, document text, key string, URL, token or path is logged. A passive test-only listener
observes the real CEF key event and is removed with the fixture; it does not click a fallback
command or change focus. Diagnostic collection has a two-second failure-only bound and cannot
replace the original exception or stage. All navigation/scroll assertions remain required.

### Italiano

Il primo tentativo CI ampliato (run 46892650881, commit d80da2c) ha raggiunto lo scroll del
risultato Find in italiano ed è scaduto; gli stadi precedenti dei popup IT, input invalidi e cambio
lingua sono passati. Non è una qualifica completa verde. Il prossimo run distingue preparazione
ricerca, conservazione query, invio di Enter, scroll risultato e geometria stabile con stadi
separati. In caso di errore, prima del cleanup esterno, vengono raccolti soltanto booleani e numeri:
popup, focus, campi conservati, snapshot invariato, conteggio tasti, Enter reale
osservato/prevenuto, conteggio risultati, posizioni/altezze di scroll e appartenenza degli estremi
della selezione DOM all’editor. Non vengono scritti query, testo, nome del tasto, URL, token o
percorsi. Un listener passivo della sola fixture osserva il tasto CEF e viene poi rimosso; non
attiva comandi alternativi né cambia focus. La raccolta dura al massimo due secondi soltanto dopo un
errore e non sostituisce eccezione o stadio originali. Restano obbligatorie tutte le assertion di
navigazione e scroll.

## Rich-object runtime qualification

This workflow adds mandatory rich-object CEF qualification to the existing popup regression. It
requires the format-3 renderer and consistent localized Insert/Update names. It is not suitable for
a format-2-only bundle. All previous positive-path assertions and the separate expected
registration-failure path remain present. Local preparation permits compilation and parsing only; no
local Host, Window, CEF, browser, simulated DOM or desktop input is authorized.

`RichRuntimeWorkflow.cs` orchestrates the embedded `rich-runtime-fixture.js`,
`rich-runtime-actions.js` and `fixtures.json`. Synthetic notes use the normal navigation save
barrier, explicit native edit loading, `SaveCurrentAsync` with CAS, durable SQLite reads and fresh
native editor sessions. CEF keyboard and mouse events are future runner input only. Mouse
coordinates are checked against the actual view rectangle, CSS viewport and DPI before dispatch;
successful object selection must be observed before Edit. There is no product debug API or fallback
click/focus path.

The eleven required flags cover popup geometry/focus, localized names, invalid raw values,
nonmutating preview, equations, five drawing kinds, expanding text-box bodies, selection semantics,
readonly/context cancellation, native save/fresh-session reload, and detached node-view lifetime.
The main workflow additionally requires all three rich records to survive a new SQLite connection
after native close, and requires disposal with an open rich-object preview. An unavailable scenario
fails its stage instead of being skipped. Insert/update names compare visible text, title and
accessible name in Italian and English, including new → edit → new. Invalid values, preview, locale,
Escape and context-only actions require unchanged snapshots and IPC/save counters. Successful
insert/update requires one retained change and one real Undo restoring the prior document.

The complete workflow has a 240-second deadline, with a separate 120-second rich workflow bound,
five-second observations/native operations and a two-second failure-only diagnostic sample. Cleanup
restores locale, native mode/context, viewport and the previous autosave state independently; the
first scenario exception takes precedence over cleanup failure. Diagnostics contain booleans,
numbers and fixed stages only, never document text, identifiers, paths or query values.

`richProcessRestartExecuted` remains explicitly `false`. Native fresh-session reload and post-close
SQLite reopening do not prove a complete CEF process restart. A separate remote restart gate is
still required. Rendering, input, IPC, Undo and persistence assertions are pending real CI
execution; parsing or compilation is not a passing runtime qualification, accessibility
certification or proof of Word/print equivalence. The new project resources use checkout-relative
paths and inherit the checkout's central package/build properties and real editor configuration.

### Italiano

Il collaudo aggiunge la qualifica CEF obbligatoria degli oggetti ricchi alle regressioni popup.
Richiede il renderer del formato 3 e nomi Inserisci/Aggiorna coerenti; non è destinato a un bundle
limitato al formato 2. Le assertion precedenti e il caso separato di registrazione rifiutata restano
presenti. Qui sono consentiti soltanto compilazione e parsing, senza avviare Host, Window, CEF,
browser, DOM simulato o input desktop.

Le note sintetiche attraversano barriera di navigazione, apertura nativa in modifica, salvataggio
CAS, lettura SQLite persistente e nuova sessione editor. I futuri eventi CEF controllano coordinate,
viewport e DPI, e osservano la selezione effettiva prima di Modifica. Gli undici flag richiedono
popup/focus, nomi IT/EN nuovi → modifica → nuovi, valori invalidi conservati, anteprima inerte,
equazioni, cinque forme, corpo espandibile delle caselle, semantica della selezione, readonly/cambio
contesto, salvataggio/ricaricamento e ciclo di vita delle viste. Sono inoltre obbligatori riapertura
SQLite dopo la chiusura e disposal con anteprima aperta. Nessuno scenario viene saltato. Le azioni
inerti mantengono snapshot e contatori IPC/salvataggi; inserimento e modifica richiedono una sola
modifica ricevuta e un Undo reale.

Il limite complessivo è 240 secondi, di cui al massimo 120 per il flusso ricco, cinque per singola
osservazione/operazione e due per diagnostica d'errore. Il ripristino tenta separatamente lingua,
contesto/modalità, dimensioni e stato precedente dell'autosalvataggio; conserva la prima eccezione.
La diagnostica contiene solo booleani, numeri e stadi fissi. `richProcessRestartExecuted=false`
dichiara il gate esterno ancora aperto: ricaricamento nativo e riapertura SQLite non equivalgono a
riavvio completo del processo CEF. Tutte le prove runtime attendono il runner remoto; parsing e
compilazione non qualificano resa grafica, accessibilità o equivalenza Word/stampa.

## Rich-equation failure localization (private R40)

The first real format-3 CI run (46916677829, head 68f5be846a9b524cd3fd026c727f41a7043ff775) timed
out with `TaskCanceledException` at the broad `rich-update-save-fresh-load-equation` stage. Earlier
popup and native workflows passed, but the complete rich matrix did not. One equation in the JSON, a
closed popup and editor focus do not prove MathML layout, durable save or successful reload. The
stage contained three updated-render checks, native save and fresh-session loading. Static review
has not established a product defect or a harness mismatch.

This diagnostic revision preserves every predicate, timeout, action and comparison. It separates
selection/open/name/change, actual markup before save, save invocation/return/CAS proof, reload
invocation/return/body equality/fresh session, and both actual-markup checks after load. The only
additional argument to the equation observer is the expected source, retained privately for a
failure-only boolean comparison; it does not participate in the passing predicate.

Before cleanup, the existing two-second failure-only collection reports fixed-key booleans and
numbers: completed phases, native counters at phase entry and failure, elapsed time/cancellation,
save/reload checkpoints, saved-body equality, and each equation predicate component with measured
bounds. Raw body/source/label/identity values are never returned. Diagnostic failure cannot replace
the first exception or its stage. There is no fallback focus, click, retry, wider timeout or skipped
assertion. The next real isolated CEF run remains required; local preparation executes no GUI or
Runtime.

### Italiano

La prima CI reale del formato 3 è scaduta nello stadio ampio di aggiornamento/salvataggio/reload
dell’equazione. I flussi precedenti sono passati, ma non l’intera matrice ricca. Un’equazione nel
JSON, popup chiuso e focus nell’editor non provano resa MathML, commit persistente o reload
riuscito. La lettura statica non dimostra ancora un difetto del prodotto o un’incompatibilità del
test.

La revisione aggiunge soltanto sottostadi e diagnostica d’errore entro due secondi, prima del
cleanup: checkpoint di save/CAS/reload, contatori iniziali e correnti, tempo/cancellazione e
condizioni della resa con misure numeriche. Body, sorgente, etichetta e identità sono confrontati
solo come booleani; i loro valori non vengono registrati. Predicati, azioni, confronti e timeout
rimangono invariati. Nessun fallback o retry nasconde un fallimento; l’errore e lo stadio originali
restano prioritari. La diagnosi richiede la prossima esecuzione CEF isolata; qui non vengono avviati
Runtime o GUI.

## Independent single-click precondition (private R43)

Run 46921248659 on head 39a91ed6aa7beacaf6df4ff0b92f7025b97234f0 localized the timeout to
`rich-edit-undo-name-equation-en-select`, before the save/reload checkpoints. The earlier
square-root expectation in the failure summary belonged to a previous render and does not describe
the current fraction or establish a rendering defect.

The pinned ProseMirror View 1.44.0 source classifies mouse presses by `Date.now()`, position and
button: a nearby second press within 500 milliseconds becomes a double click independently of CEF's
`clickCount=1`. Native document replacement reuses the same `EditorView` and its input state. The
quick Italian → English test iterations can therefore produce a different gesture from the declared
independent single click. This is a source-supported mechanism, not proof of the previous run's
event timing.

Before computing any native click point, a passive precondition now waits for at least 501
milliseconds after the renderer-observed trusted editor mousedown has finished bubbling. The initial
observer-install time is a conservative baseline for an earlier unobserved click. Capture listeners
collect trusted event/hit facts; the document-bubble timestamp follows the ProseMirror handler. An
unfinished observed event cannot satisfy readiness. The precondition uses the existing five-second
observation bound and the unchanged 120-second flow deadline. It dispatches exactly one CEF down/up
pair, without Ctrl-click, repeated action, extra focus, private input-state access or product
change. Every selection/edit/name/render/save assertion remains mandatory.

Failure-only diagnostics add finite CSS/CEF/view/DPI coordinates, event counts, trust/hit flags,
elapsed gaps, selected-node/DOM-selection flags and edit-button visibility/enabled state. Absolute
timestamps, node IDs and text are never reported. Listeners are removed by fixture cleanup. The next
isolated CEF run must confirm the single-click hypothesis; double-click behavior is not qualified by
this workflow. No local Runtime or GUI is executed.

### Italiano

La nuova CI ha localizzato il timeout nella selezione dell’equazione in inglese, prima di save o
reload. La vecchia aspettativa della radice nella diagnostica apparteneva a una verifica precedente
e non dimostra un errore della frazione corrente.

ProseMirror 1.44.0 classifica come doppio clic una seconda pressione vicina entro 500 ms, senza
affidarsi al `clickCount=1` di CEF. Il caricamento nativo conserva lo stesso `EditorView` e il suo
stato dei clic: le rapide iterazioni italiano → inglese possono quindi inviare un gesto diverso dal
singolo clic indipendente previsto dal test. Il meccanismo è verificato nel sorgente, ma il suo
verificarsi nella CI resta da confermare.

La precondizione passiva attende almeno 501 ms dall’ultimo mousedown trusted completato, prima di
calcolare il punto e inviare una sola coppia CEF down/up. L’installazione dell’observer vale come
baseline conservativa per clic precedenti non osservati. Rimangono i limiti di cinque secondi per
osservazione e 120 per il flusso. Nessun fallback, Ctrl-click, ripetizione, focus aggiuntivo o
accesso agli interni ProseMirror modifica il prodotto o sostituisce le assertion. La diagnostica
registra solo coordinate finite, delta, contatori e booleani; i listener vengono rimossi nel
cleanup. La prossima CI reale deve confermare l’ipotesi; il doppio clic non è qualificato. Qui non
vengono avviati Runtime o GUI.
