# Desktop interface verification / Verifica dell'interfaccia desktop

Date / Data: 2026-11-28. Local working draft, Windows x64; synthetic notes only.

The foundation walkthrough below is historical evidence for the previous qualified build. The later
workspace redesign is recorded separately at the end; its new forms must not inherit a passed status
from the earlier UI.

Il collaudo iniziale riportato sotto riguarda la build precedente. La revisione successiva è
registrata in fondo: i nuovi moduli non ereditano automaticamente l'esito della vecchia interfaccia.

## Current slate/mint redesign — not visually qualified

This supersedes the older workspace descriptions below. The current sources add dark/light/system
appearance, a reorganized top bar and collapsible library, real Home statistics/recent notes, and
the expanded four-panel editor. Progress and Sources are functional. Basic paper format,
orientation, margins, breaks and zoom are implemented; their new rendered behavior is not covered by
historical screenshots. The coordinator compiled the runtime workflow but did not start it.
Native/headless tests do not establish good proportions or accessibility.

Chat #2 supplied the following acceptance criteria from the coordinator's source facts, without
filesystem inspection or a claimed runtime test. Review at 1320×860 and 1920×1080, in IT/EN and
dark/light:

1. Primary and secondary text remain readable on panels, cards and tabs.
2. Home cards use width without stretching; recent notes and real totals remain clear.
3. Top-bar controls and all five tab labels fit without clipping, including longer Italian labels.
4. The white print-layout page leaves a useful writing area, while other forms remain proportioned.
5. Progress/Sources and empty states avoid both large wasted areas and crowded controls.
6. A keyboard walkthrough reaches visible controls in visual order, shows focus and skips hidden
   panels. A screenshot alone cannot establish this behavior.

New screenshot/manual review, mixed-DPI operation, Narrator/high contrast and long documents with
tables/images remain open. No screenshot was taken from the user's current desktop in this block.

## Nuova grafica slate/mint — verifica visiva aperta

Questa sezione sostituisce le descrizioni storiche seguenti. Sono implementati temi scuro/chiaro/
sistema, nuova barra e libreria comprimibile, Home con dati reali e editor esteso. Avanzamento e
Fonti funzionano; impaginazione e nuovi comandi hanno prove non visive, ma non ancora un collaudo
della resa reale. Le prove runtime sono compilate, non avviate mentre il PC serve al proprietario.

I sei criteri della chat #2 sono indicazioni basate sui dati di sorgente riferiti dal coordinatore:
leggibilità, proporzioni, nessun taglio IT/EN, area utile del foglio, densità di Home/Avanzamento/
Fonti e focus da tastiera. Vanno controllati a 1320×860 e 1920×1080 nei temi scuro e chiaro. Uno
screenshot non dimostra la navigazione da tastiera. Restano alte densità, Assistente vocale,
contrasto elevato e documenti lunghi con immagini/tabelle. Nessuna conformità completa dichiarata.

## Historical foundation / Collaudo storico

## English

### Implemented design

The native window uses a compact caption, an application book icon, a language selector, a
workspace/server toolbar and a separate note sidebar. The content area has Editor, Details,
Progress, Sources and Secondary actions tabs. Progress and Sources are deliberately disabled with
localized explanations until their functionality is implemented. The text view is an A4 print layout
with a readable white page and an automatic fit to the available width.

Italian and English resources cover the shell, dialogs, validation, accessible names, editor
commands and its context menu. Language selection is saved locally; the automatic option follows the
operating-system language. Changing the interface language never translates note titles or text.

### Observed walkthrough

- The actual packaged Chromium/Tiptap window opened offline. No server or token was configured.
- A synthetic space was created through the interface. A synthetic note was prepared through the
  production local store, opened through the interface, edited with real keyboard input and saved.
- Switching Italian to English and back retained the open title and appended text.
- Closing and reopening recovered the edited note and the Italian preference. A second restart
  recovered the English preference without a process-level language override.
- The main editor remained usable at 1320 by 860, 1280 by 800 and 1024 by 768 window sizes. Details
  and Secondary actions were inspected at laptop dimensions; essential controls did not overlap.
  Long titles remain available through the note title and accessible item name.
- A 32-paragraph synthetic document displayed three A4 sheets. Both page gaps and the final
  paragraph were inspected: text continued without appearing in the inter-page gaps. The new startup
  bounds also have tests for 1280 by 680 and 1024 by 650 logical work areas; these tests do not
  replace real mixed-DPI checks.
- The Italian editor context menu used localized commands. Mutating commands were disabled in view
  mode. Native accessibility inspection exposed note titles instead of raw document objects.
- The packaged-editor runtime executable independently exercised readiness, a real editor change,
  durable autosave, native close and reopening the SQLite archive. It also checked empty-state
  actions and accessible list-item names. It is invoked explicitly, rather than counted as xUnit.

Findings from this walkthrough were corrected in the draft: missing bundle validation, a read-only
localization binding crash, disposed native frame access, overlong accessible item names, and
misleading empty states. Security review separately requires bounded bridge messages and a
fail-closed local bundle handler; consult PROJECT_STATUS.md for their latest validation status.

### Accessibility evidence and limits

The shared theme uses visible keyboard focus, text labels for icon actions, selection markers in
addition to color and larger scrollbar hit areas. Measured contrast for primary/secondary text on
the native panel backgrounds exceeded 7:1. Interactive borders exceeded 3:1; separators are not
treated as interactive boundaries. These are measured subsets, not a conformance certification.

Engineering targets are [WCAG 2.2 AA](https://www.w3.org/TR/WCAG22/) and the applicable software
requirements in EN 301 549, assessed with the
[AgID accessibility guidance](https://www.agid.gov.it/it/design-servizi/accessibilita.html).
Applicability depends on the distribution and use; a personal desktop application must not be
advertised as legally certified from automated tests.

Remaining manual validation includes Windows scaling at 125/150/200 percent, a complete Narrator
editing walkthrough, high-contrast mode, native file dialogs, extended keyboard navigation and
multi-page print/export fidelity for complex tables and mixed media. Different window sizes do not
establish high-DPI compatibility. The note-creation prompt was inspected but its complete
typing/submission path was not qualified by the automated UI operator; store/runtime tests do not
replace that manual check.

## Italiano

### Grafica realizzata

La finestra ha una barra superiore compatta, l'icona del libro, il selettore della lingua, una barra
per spazio/server e una colonna separata per gli appunti. Il contenuto è diviso nelle schede Editor,
Dettagli, Avanzamento, Fonti e Azioni secondarie. Avanzamento e Fonti restano disabilitate con una
spiegazione localizzata fino alla realizzazione delle rispettive funzioni. Il testo usa il layout di
stampa A4, con foglio bianco e adattamento alla larghezza disponibile.

Le risorse italiano/inglese coprono finestra, dialoghi, validazioni, nomi accessibili, comandi e
menu dell'editor. La lingua viene conservata localmente; l'opzione automatica segue il sistema
operativo. Titoli e contenuti degli appunti non vengono tradotti.

### Collaudo osservato

- Avvio offline della finestra Chromium/Tiptap realmente distribuita, senza server o token.
- Creazione di uno spazio tramite interfaccia; preparazione di un appunto sintetico mediante
  l'archivio applicativo, apertura, modifica da tastiera e salvataggio tramite interfaccia.
- Passaggio italiano/inglese/italiano con conservazione di titolo e testo aggiunto.
- Recupero della bozza e della preferenza italiana dopo la chiusura; secondo riavvio con recupero
  dell'inglese senza una variabile di processo che forzasse la lingua.
- Verifica dell'editor a 1320 per 860, 1280 per 800 e 1024 per 768; controllo di Dettagli e Azioni
  secondarie su dimensioni da portatile, senza sovrapposizioni dei controlli essenziali.
- Documento sintetico di 32 paragrafi su tre fogli A4: controllati entrambi i passaggi di pagina e
  l'ultimo paragrafo, senza testo negli spazi fra i fogli. La logica di avvio copre aree utili
  logiche 1280 per 680 e 1024 per 650; non sostituisce prove reali a densità differenti.
- Menu italiano dell'editor, comandi di modifica disabilitati in visualizzazione e nomi accessibili
  limitati ai titoli degli appunti.
- Prova separata con Chromium reale per avvio, modifica, autosalvataggio durevole, chiusura e
  riapertura dell'archivio, azioni degli stati vuoti e nomi delle voci. L'eseguibile viene avviato
  esplicitamente e non viene conteggiato come test xUnit.

Il collaudo ha corretto errori nel pacchetto editor, nei binding delle traduzioni e nel collegamento
con i frame nativi, oltre a nomi accessibili troppo lunghi e stati vuoti fuorvianti. La revisione di
sicurezza verifica separatamente limiti dei messaggi e assenza di ripiego sulla rete: lo stato
aggiornato dei relativi controlli è in PROJECT_STATUS.md.

### Accessibilità: evidenze e limiti

Il tema offre focus visibile, nomi per le azioni a icona, marcatori di selezione oltre al colore e
aree più ampie per le barre di scorrimento. I contrasti misurati dei testi sui pannelli superano
7:1; i bordi interattivi superano 3:1. Sono verifiche parziali, non una certificazione di
conformità.

Gli obiettivi tecnici sono WCAG 2.2 AA e i requisiti software applicabili di EN 301 549, valutati
con le indicazioni AgID collegate sopra. Restano da verificare ridimensionamento Windows 125/150/200
percento, uso completo con Assistente vocale, contrasto elevato, dialoghi dei file, navigazione
estesa da tastiera e fedeltà di stampa/esportazione su più fogli. Le prove su diverse dimensioni
della finestra non dimostrano compatibilità completa con schermi ad alta densità. Il dialogo di
creazione appunto è stato osservato, ma il suo intero percorso di compilazione e invio non è stato
qualificato dall'operatore automatico: archivio e test runtime non sostituiscono quel controllo
manuale.

## Workspace redesign — current draft

The layout-only revision was actually inspected at 1320×860 and 1024×768 in Italian and English. The
dedicated server toolbar is gone, the sidebar holds connection state and the title area is smaller.
In the 1320×860 viewing screenshot, the A4 paper starts at about 212 px instead of 342 px. At
1024×768 it fits at 90 percent; the text toolbar is absent in viewing mode. The native title and
library remain usable and user-written note text does not change with the interface language.

The first screenshot exposed a low-contrast paper status line. The functional candidate changes it
to `#4E5B74` on white at 12 px, increases small sidebar/status text and adds complete-title
tooltips. Buttons use flat templates. These later corrections still need a new visual check. From
the source palette, calculated contrast is 15.97:1 for primary text on white, 6.83:1 for secondary
text on white, 6.04:1 for white on the primary button, and 3.61:1 for the interactive boundary on
the raised surface. These four pairs are a limited source measurement, not proof of every rendered
state.

Nine nonvisual native input/reference cases pass: typed IT/EN dates without leaving the field,
impossible dates retained for correction, culture changes preserving the calendar day, unsafe
reference targets rejected and copied references excluding personal notes. The extended real-window
Progress/Sources scenario is written and compiled, but has not run. The owner resumed using the PC,
so no further automated window control or new GUI runs are performed. The library-search UI is a
subsequent change and also awaits its own screenshots and keyboard walkthrough.

Screenshots needed from the functional candidate: a note in view mode, edit mode, Progress with
percentage/date, Sources, and the lower part of the source dialog. High-DPI scaling, Narrator,
high-contrast mode and complex print/export remain separate pending checks.

## Revisione dell'area di lavoro — bozza attuale

La prima revisione è stata osservata realmente a 1320×860 e 1024×768, in italiano e inglese. Lo
stato del server è nella colonna laterale e il titolo occupa meno altezza. Il foglio inizia circa
130 pixel più in alto; a 1024×768 si adatta al 90 percento. In visualizzazione la barra degli
strumenti è nascosta. Il cambio di lingua conserva il contenuto dell'appunto.

Il primo controllo ha evidenziato la barra inferiore troppo chiara, corretta nel sorgente con
`#4E5B74` su bianco e 12 px, insieme a testi secondari e tooltip. Queste correzioni successive e i
moduli Avanzamento/Fonti devono ancora essere rivisti visivamente. Nove prove non visive di date e
riferimenti sono passate; lo scenario reale esteso è solo scritto e compilato. Il proprietario usa
il PC: nessuna ulteriore interazione automatica o nuova prova GUI. Serviranno screenshot di lettura,
modifica, Avanzamento, Fonti e fondo del modulo fonte; la ricerca aggiunta successivamente richiede
anch'essa controllo visivo e da tastiera. Nessuna conformità completa viene dichiarata.

## 2026-11-29 source contrast review / Controllo dei colori nel sorgente

The dark/light native palettes were recalculated for 48 actual foreground/background pairs: normal
and secondary text, accent text, caption text and interactive borders. All 48 selected pairs meet
the chosen thresholds without rounding: 4.5:1 for normal text and 3:1 for meaningful interactive
boundaries. These are the partial criteria described by W3C for
[text contrast](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html) and
[non-text contrast](https://www.w3.org/WAI/WCAG22/Understanding/non-text-contrast.html). Decorative
separators were not treated as interactive boundaries. Graph relationships now use the
interactive-border brush without opacity reduction and with a 1.5-DIP stroke. This addresses the
source-level contrast loss from the previous 0.6 opacity; the rendered graph still needs inspection.

This check does not evaluate every rendered state, custom user content, browser anti-aliasing,
Windows high-contrast settings, focus, target size, screen-reader output or the new personal forms.
No new window was opened and no overall accessibility or legal-conformance claim follows.

Le palette native scura e chiara sono state ricalcolate su 48 coppie effettive di testo/sfondo,
accenti, didascalie e bordi interattivi. Le coppie selezionate superano senza arrotondamenti 4,5:1
per il testo normale e 3:1 per i contorni significativi, secondo i criteri parziali W3C collegati
sopra. I separatori decorativi non sono stati confusi con contorni dei controlli. Le relazioni del
grafo usano ora il bordo interattivo opaco a 1,5 DIP: la precedente trasparenza riduceva il
contrasto. Resta da osservare la resa reale. Nessuna nuova finestra aperta e nessuna certificazione
complessiva per stati, contenuti, focus, tecnologie assistive, moduli personali o requisiti
normativi.

## 2026-11-29 isolated native component renderings / Resa isolata dei componenti

A private WPF harness rendered disconnected personal-tool controls with synthetic data at 740×600
and 1100×720 DIP, in Italian/English and dark/light appearance. It loaded actual App resources and
replicated Window-style font/foreground inheritance on a wrapping Border. No Window, MainWindow, CEF
instance, private database or application profile was constructed or opened. The inspected
revision-three images cover tasks, compact/wide calendar and the examination record.

The first harness omitted implicit App styles and inherited foreground. Those misleading images were
corrected by fixing the harness; they were not treated as evidence of an application defect. The
correctly styled renderings led to a narrower left-aligned display-zone selector and an earlier
compact calendar/agenda split, with consistent gutters and wrapping. Native Calendar templates keep
the framework navigation and theme brushes; four headless BAML tests exercise month/year/decade
navigation and IT/EN resources. High-contrast selection uses matching system brushes, but actual
Windows high-contrast mode was not activated or qualified.

These checks can expose clipping and spacing in isolated components. They do not qualify the full
window, actual DPI scaling, real keyboard/focus interaction, Narrator, CEF scrolling or printing.
The new document outline likewise has headless position/session and selection-only tests, while
interactive outline focus/scroll and print/PDF exclusion still require a real editor walkthrough.

Un harness WPF privato ha renderizzato controlli personali disconnessi con dati sintetici a 740×600
e 1100×720 DIP, in italiano/inglese e tema scuro/chiaro. Usa le vere risorse App e l'ereditarietà
font/foreground della finestra simulata da un Border. Nessuna Window, MainWindow, CEF, database o
profilo privato è stato aperto. Le immagini della revisione tre coprono attività, calendario
compatto e ampio e libretto.

Il primo harness ometteva stili impliciti e colore ereditato: è stato corretto il contesto di prova,
non inventato un difetto dell'applicazione. La resa corretta ha portato a selettore fuso più stretto
e allineato a sinistra e a una divisione calendario/agenda adatta alla larghezza compatta. Quattro
prove BAML senza finestre verificano navigazione calendario e risorse IT/EN. I colori di selezione
usano coppie di sistema coerenti, ma il contrasto elevato reale resta da provare. Queste sono prove
di componenti, non qualificazione della finestra, DPI, tastiera/focus, Assistente vocale o CEF.
Anche l'indice ha prove headless sui riferimenti e sulle transazioni di sola selezione; focus,
scorrimento e stampa/PDF reali restano aperti.

## Local revision viewer qualification / Verifica della cronologia locale

The revision viewer increment is being implemented without opening a real window. Its automatic
checks cover storage, pagination, presentation and scheduling helpers only. The following real UI
checks remain pending; synthetic fixtures must be used instead of private notes in shared evidence.

- At compact and wide desktop sizes, inspect IT/EN and light/dark themes: list, recording times,
  selected revision, preview, warnings and action spacing must remain legible without clipping.
- Open from a note with an invalid unsaved review date and a distinct title/body draft. Closing the
  viewer must retain every input and the previous editor mode; a paused autosave timer must remain
  paused. History must explain that the current draft is not included.
- Use only the keyboard to select revisions, move to older pages, refresh, select preview text and
  close. Inspect focus return, visible focus and Narrator names/announcements; count helper tests
  separately from these interactive checks.
- Exercise empty history, unreadable/future payload, omitted images, abbreviated preview and rapid
  selection/closing during a read. No previous selection may replace the latest preview, and no
  empty or unsupported preview may be presented as a successful full rendering.
- Confirm there is no restore/apply command, active preview hyperlink or network image request.
  Timestamps identify local recording time, not the original server modification time. Queries on
  different pages are separate snapshots rather than a claimed global frozen history.

La cronologia viene implementata senza aprire finestre reali. Le prove automatiche riguardano solo
archivio, paginazione, presentazione e helper di pianificazione. Restano da verificare su dati
sintetici dimensioni compatte/ampie, IT/EN, tema scuro/chiaro, proporzioni e scorrimento;
mantenimento di titolo/testo/data invalida e modalità editor; tastiera, focus, nomi e annunci di
Assistente vocale; stati vuoti/futuri/errore e selezioni rapide. L'avviso deve distinguere la bozza
esclusa, l'anteprima abbreviata e le immagini omesse. Nessun comando applica revisioni o apre
link/immagini remoti. Le date sono registrazioni locali e le pagine lette in momenti diversi non
costituiscono una cronologia globale congelata. Questi controlli restano aperti e non sono
attestazioni normative.

## 2026-12-01 preview.8 — bounded navigation and dialogs

### English

The source regression and disconnected-component checks are recorded in PROJECT_STATUS.md. They
cover actual production layout controls/resources, synthetic content and a fixed explicit headless
test filter. They do not construct Window/MainWindow/CEF or control the owner's desktop. Rendering a
bitmap at 192 DPI is a rendering-density check, not a real per-monitor DPI change.

The layout goals follow the scoped W3C explanations of
[Reflow](https://www.w3.org/WAI/WCAG22/Understanding/reflow.html) and
[Focus Not Obscured](https://www.w3.org/WAI/WCAG22/Understanding/focus-not-obscured-minimum.html),
and Microsoft's
[automatic WPF layout guidance](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/use-automatic-layout-overview).
These are engineering references, not proof of overall WCAG or legal conformance. Paper canvases and
graphs require their own two-dimensional interaction review.

| Actual manual trigger                                                                                           | Required observable result                                                                                                                                                           | Evidence state                                                                                                     |
| --------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------ |
| Open the new root StudyDesk.exe after closing the previous copy; inspect Home in IT/EN and dark/light.          | Header controls, readable statistics and the last Home section remain reachable.                                                                                                     | Awaiting owner screenshots.                                                                                        |
| Expand nested folders, scroll the library and sidebar at laptop size and 125%/150% Windows scaling.             | The tree has a usable viewport; every navigation destination and connection action remains reachable, with visible keyboard focus.                                                   | Disconnected geometry passed; actual desktop interaction pending.                                                  |
| Open Editor, Progress, Sources and the source/item form; submit an invalid field.                               | Existing drafts are retained, the correction field is visible and the localized error can be perceived with keyboard and assistive technology.                                       | Source checks and compiled layout passed; actual announcement/focus pending.                                       |
| Use the editor ribbon with arrows/Home/End and an input method; compare reading/editing, Fit and explicit zoom. | Available actions reflect real selection, readonly mode is clear, compact paper/outline are reachable and no document content changes during navigation.                             | Pure Node/state tests passed; actual CEF/print review pending.                                                     |
| Associate personal tools, review a conflict and browse retained originals.                                      | Consent starts unchecked, no conflict version is preselected, original branches are distinguishable, footer actions remain reachable and readonly copies cannot be silently applied. | Nine body geometry and thirty proposal-label cases included in the 129-case run; actual modal walkthrough pending. |
| Browse an exceptionally deep tree with horizontal and vertical scrollbars.                                      | Nodes stay navigable; inspect the known system-colored corner in dark mode.                                                                                                          | Known cosmetic residual; rejected custom template not applied.                                                     |

Physical pixels and WPF logical units must be recorded separately. Startup bounds already lower the
effective minimum to the work area. No guarantee is made for an arbitrarily short work area; the
dialog regression starts at a 300×244-DIP body. Real checks must include focus return, high
contrast, screen-reader output, zoom/scaling and long translated text, without replacing them with
bitmap or helper-test results.

### Italiano

Le prove di sorgente e componenti disconnessi sono distinte dalla finestra reale. Usano risorse e
layout di produzione con dati sintetici e filtri espliciti, senza Window/MainWindow/CEF o controllo
del desktop. Una bitmap a 192 DPI non dimostra un cambio di DPI sul monitor. I riferimenti W3C e
Microsoft sopra guidano reflow, focus visibile e layout localizzato; non certificano la conformità
complessiva o normativa.

Il collaudo manuale deve aprire la nuova copia dopo la chiusura della precedente e controllare Home,
Editor, Avanzamento, Fonti e moduli personali in IT/EN e scuro/chiaro, indicando risoluzione e scala
Windows. Con cartelle espanse e testi lunghi, albero, navigazione e connessione devono restare
raggiungibili. Tastiera, focus di ritorno, contrasto elevato, annunci assistivi, date invalide,
documento in lettura/modifica, ribbon, fogli/indice e stampa richiedono osservazione reale.

Nel consenso e nei conflitti verificare casella inizialmente deselezionata, nessuna versione
preselezionata, copie distinguibili, footer visibile e recovery in sola lettura. Geometria 9 casi ed
etichette 30 casi sono inclusi nei 129 test, non prove delle modali effettive. Negli alberi molto
profondi resta da osservare l'angolo chiaro del tema di sistema: il template proposto è stato
rifiutato e non applicato. Pixel fisici e DIP vanno annotati separatamente; il corpo minimo provato
è 300×244 DIP, senza garanzia per aree arbitrariamente basse. Gli screenshot richiesti non sono
ancora arrivati e le verifiche reali rimangono aperte.

## 2026-12-01 preview.9 — received screenshots and corrected states

The owner supplied compact and ultrawide captures, including the correct New exam form. Confirmed
defects were disabled-tree background, indistinguishable retained trash selection, stale editing
summary, isolated-graph fit and command-canvas/color-caption spacing. Media-player controls or black
capture margins are outside the application and were not treated as application defects. Physical
capture dimensions do not by themselves establish Windows DPI scaling.

The new tree template was explicitly authorized after the earlier rejection and now passes eight
compiled, disconnected cases and sixteen palette/scroll renderings. Both physical and virtualized
scroll behavior are compared with the real framework. Graph controls have three disconnected
functional checks; the remaining twelve graph tests and forty context cases are pure helpers. The
full selected native run is 192 cases, not those groups plus 192. Node remains 51 cases; CSS
string/arithmetic checks that merely mirrored implementation were removed.

The new copy still needs these focused manual observations: open/close a personal or backup modal
and inspect the tree; move Cestino → TO-DO → Calendario → Libretto and inspect the active marker;
toggle an open note between reading/editing and inspect both labels; open a graph containing one
note and select/open it from the list; inspect centered editor commands and color captions at both
window sizes. Repeat in light/English, with keyboard focus and real DPI/high contrast as available.
Do not deliberately overwrite private records for these checks. Renderer, print, assistive
technology and clean-machine qualification remain separate gates.

Il proprietario ha fornito schermate compatte/ampie e il corretto modulo «Nuovo esame». Le anomalie
confermate sono state corrette; controlli del lettore video e margini neri della cattura non sono
difetti dell'app. Il template ora autorizzato è provato con il framework reale in controlli
disconnessi. I 192 test nativi includono tutti i gruppi mirati; i 51 Node non includono i test CSS
specchio rimossi. Restano da osservare nella nuova copia albero durante le modali, selezione unica,
modalità editor, singolo nodo del grafo e ribbon, anche in chiaro/inglese e con tastiera, DPI e
tecnologie assistive. Le prove precedenti dell'utente non vengono attribuite alla nuova build.

## Preview.10 follow-up — 2026-12-01 / Seguito preview.10

### English

The immutable preview.9 remains the owner's current screenshot target. Preview.10 adds a real A/B
task-selection regression correction, explicit uncertainty after personal refresh errors, compact
empty states and filter captions, wrapping dialog consent, hidden stale offset choices, focus-free
find/replace transactions and outline-invoker restoration. The detailed scope, exact contracts,
static Daybreak closures and limits are in PROJECT_STATUS.md's matching milestone.

Executed: 212 selected native cases, 56 Node cases, complete desktop build with 0 warnings/errors,
format/secret/diff checks, 26 actual disconnected personal-control renders (24 matrix cases plus two
uncertainty states), nine dialog body scenarios, and synthetic SQLite before/after traces for
selection and failed-refresh recovery. The focused 65-case native run overlaps the 212 cases.
Private harnesses never construct Window/MainWindow or start CEF; a plain resource Application and a
dialog Border shim are explicitly separate from the real Host.

Manual acceptance still required in the opened application:

- Complete task A with an Open-only filter: A leaves the list, no next row becomes selected, and
  another click on the old Complete position must leave B unchanged until explicitly selected.
- Personal empty states should show one readable card; task state/order captions stay visible. The
  compact calendar may scroll vertically, with all controls reachable.
- At compact dialog widths the recognized-grade checkbox phrase wraps completely; an invalid
  ambiguous time hides stale offset captions without erasing raw input or the saved choice.
- Repeated Enter/Shift+Enter remains in Find. Replacement stays undoable. Closing the panel restores
  editor focus. Closing Outline with Escape/Close returns to its valid invoker, including after a
  language change; a removed/hidden invoker uses the valid footer fallback.
- A failed personal refresh must say the sync status needs verification, without a Saved or
  Synchronized claim. A complete later read shows the actual status and retains independent notices.

Real keyboard/assistive technology, monitor scaling/high contrast, print/export, installation,
maintenance and two-PC pairing remain pending. CLI diagnostic plans and SHA consistency do not
qualify those actions or release authenticity.

### Italiano

La .9 resta il riferimento aperto dal proprietario per gli screenshot. La .10 aggiunge le correzioni
di selezione A/B e stato sync incerto, elenchi vuoti/filtri, checkbox a capo, offset obsoleti
nascosti, transaction Trova/Sostituisci senza focus forzato e ritorno all'apertura dell'indice.
Contratti, chiusure statiche Daybreak e limiti sono nella milestone corrispondente di
PROJECT_STATUS.md.

Eseguiti 212 casi nativi selezionati e 56 Node, build completa a 0 avvisi/errori,
formato/scansione/diff verdi, 26 rendering del controllo personale (24 casi della matrice e due
stati di incertezza) e nove scenari del corpo dialoghi; prove SQLite sintetiche prima/dopo per
doppio clic e recupero dopo refresh fallito. Il run da 65 casi è compreso nei 212. Base Application
per risorse e Border privata dei dialoghi non equivalgono al vero Host aperto.

Accettazione manuale nell'app ancora necessaria:

- Completa A filtrando le Aperte: nessuna selezione automatica di B, secondo clic senza effetti su B
  finché non viene selezionata esplicitamente.
- Un solo stato vuoto leggibile, etichette filtro visibili e contenuto del Calendario compatto
  raggiungibile con lo scorrimento verticale.
- Frase del voto convalidato completa anche nel dialogo stretto; orario ambiguo invalido senza
  offset obsoleti visibili e senza perdere input o scelta conservata.
- Invio/Maiusc+Invio ripetuti restano in Trova; sostituzione annullabile, chiusura con ritorno
  editor; Esc/Chiudi dell'indice torna al controllo valido di apertura anche dopo cambio lingua,
  oppure al fallback valido se il controllo precedente è scomparso/nascosto.
- Refresh personale fallito con stato «da verificare», senza promesse di salvataggio o sync; lettura
  successiva completa con stato reale e avvisi indipendenti conservati.

Restano tastiera/focus e tecnologie assistive reali, DPI/contrasto elevato, stampa/export,
installazione/manutenzione e collegamento fra PC. Diagnostiche CLI e hash non qualificano tali
azioni né autenticità o conformità completa.

## Preview.11 acceptance follow-up — 2026-12-01 / Accettazione preview.11

### English

The eleven supplied screenshots confirm compact personal empty states, selected-route cues and the
dark disabled tree; they do not qualify keyboard, writes or sync. The separate .11 candidate adds
bounded wrapping tooltip/server status, IT/EN singular counts, immediate search-result invalidation
and link-command outcome handling. See PROJECT_STATUS.md for contracts and evidence.

Executed: 224 selected native cases (including 12 existing localization cases), 64 Node cases, 14
private source-linked search cases and four native tooltip/status before/after combinations. No
graphical Host, real Window, CEF/browser or desktop input was used.

Manual checks: verify complete tooltip/status wording at desktop and laptop sizes; count 1 uses the
singular; change query alpha → Personal beta and return Home/Grafo without any alpha result
remaining clickable, including during debounce; clear query to regain the hierarchy. In the link
panel, rejected selection/size contexts retain input and show an unavailable message with no empty
Undo; valid application/removal closes it and restores expected focus. Actual focus, popup
placement, DPI, high contrast, assistive technology, printing and maintenance remain pending.

### Italiano

Gli undici screenshot confermano stati vuoti compatti, marker delle destinazioni e albero scuro
disabilitato; non qualificano tastiera, scritture o sync. La copia .11 separata aggiunge tooltip/
stato server a capo, singolari IT/EN, invalidazione immediata dei risultati ricerca e gestione
corretta dell'esito link. Contratti ed evidenze nella milestone di PROJECT_STATUS.md.

Eseguiti 224 casi nativi selezionati (inclusi 12 già presenti di localizzazione), 64 Node, 14
privati con vero Search.cs e quattro confronti tooltip/stato prima/dopo. Nessun Host grafico,
Window, CEF/browser o input desktop.

Da provare: testi tooltip/stato completi su fisso/portatile; singolare con 1; alpha → Personale beta
→ Home/Grafo senza risultati alpha cliccabili anche durante attesa, query vuota con gerarchia
ripristinata. Link rifiutato con input/pannello conservati e messaggio, senza Undo vuoto; applica/
rimuovi valido con chiusura e focus corretto. Restano focus/popup/DPI/contrasto elevato e tecnologie
assistive reali, stampa e manutenzione effettiva.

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

## Preview.12 — focused ribbon acceptance / Accettazione mirata della barra

EN: The candidate introduces SVG icons and named, spaced groups, full-width alignment, a separate
quick-action area, style choices and a contextual Table tab. Commands and document contracts remain
unchanged. Static review,224 selected native cases and64 Node cases pass; private
folder/dialog/model probes are separately counted in PROJECT_STATUS.md. No live browser or graphical
Host was used. The owner's rejected-link confirmation establishes that the panel stays open and the
message appears. The next requested image is only Text at normal compact width, with the whole
ribbon visible. Actual keyboard/focus/scrolling, rendering at desktop/laptop widths, DPI/high
contrast and assistive technology remain pending; further images are requested only for a precise
unresolved case.

IT: La candidata introduce icone SVG e gruppi titolati distanziati, allineamento a tutta larghezza,
azioni rapide separate, stili e scheda Tabella contestuale. Comandi e contratti documento invariati.
Review statica,224 casi nativi selezionati e64 Node verdi; probe cartelle/dialoghi/modello distinti
in PROJECT_STATUS.md. Nessun browser o Host grafico avviato. La conferma dell'utilizzatore prova
pannello link conservato e messaggio presente, senza deduzioni su focus/Undo. Serve inizialmente
solo Testo a larghezza normale compatta con tutta la barra visibile; altre immagini solo per un caso
preciso. Restano tastiera/focus/scorrimento e resa reale su fisso/portatile, DPI/contrasto e
tecnologie assistive.

## Preview.13 — functional palettes / Pannelli funzionali

EN: Four owner .12 ribbon crops establish readable groups/icons in the captured Italian/dark
configuration. The inactive-hover underline ambiguity is corrected. The .13 candidate adds table,
symbol/date/cover tools and opt-in physical geometry.96 activated Node,102 Core layout/export, 224
selected native headless and2 targeted API cases pass; private probes remain separately counted in
PROJECT_STATUS.md. Static reviews and read-only package diagnostics are not live UI qualification.
No graphical Host, Window, CEF/browser or desktop input was used.

Next owner acceptance is deliberately one small test: in a test note create a2-row3-column table,
undo it, then insert one symbol. A text result is enough; request a screenshot only for a precise
defect. Later physical-layout qualification can use one exported PDF rather than every ribbon view.
Keyboard/focus/popup placement, narrow overflow, IT/EN/DPI/high contrast/assistive technology and
printing remain pending. The complete feature program remains open.

IT: Quattro ritagli .12 confermano gruppi/icone leggibili nella configurazione italiana/scura
catturata; corretta la falsa sottolineatura attiva su hover. La candidata .13 aggiunge pannelli
tabella/simboli/data/frontespizi e geometria fisica esplicita.96 Node attivati,102 Core
layout/export, 224 nativi headless selezionati e2 API mirati verdi; probe distinti in
PROJECT_STATUS.md. Review statica e diagnostiche pacchetto in lettura non qualificano l'interfaccia
reale. Nessuna GUI, Window/CEF/browser o input desktop.

Prossima accettazione: un appunto di test, tabella2righe×3colonne, Annulla, un simbolo. Basta esito
testuale, immagine solo per un difetto preciso. Per il layout fisico potrà bastare poi un PDF, senza
fotografare ogni scheda. Restano tastiera/focus/popup/overflow reali, IT/EN/DPI/contrasto/
tecnologie assistive e stampa; programma completo ancora aperto.

## Preview.14 — targeted text acceptance / Accettazione mirata testo

EN: Aa opens five case modes and visual format capture/application.19 new PM cases pass; the whole
145-case Node run includes30 future object-model cases, which are not activated commands.316
selected native cases, build, TypeScript/Vite and static integration review pass. No real UI was
started on the owner's computer. One small acceptance is sufficient: select mixed-case text in a
test note, uppercase it, Undo; report the result in text, image only on a defect. Copy/apply format
intentionally transfers paragraph alignment/spacing as well as visual marks and preserves links.
Real focus, announcements, keyboard/overflow/DPI and PDF/consumer layout remain pending.

IT: Aa apre cinque modi maiuscole/minuscole e copia/applica formato visivo.19 nuovi PM verdi; i145
Node comprendono30 casi modelli futuri, non comandi attivati.316 nativi selezionati, build,
TypeScript/Vite e review statica verdi; nessuna GUI sul PC del proprietario. Basta una prova:
selezione mista in appunto di test, maiuscolo, Annulla; esito testuale e immagine solo con difetto.
Copia/applica trasferisce intenzionalmente anche allineamento/interlinea e conserva i link. Restano
focus/annunci/tastiera/overflow/DPI reali e impaginazione PDF/consumer.

### Owner text check and menu correction — 2026-12-02

EN: The owner confirmed in text that preview.14 uppercases the selected phrase and Undo restores it.
That verifies those two observed actions only. The supplied Aa screenshot then shows the expanded
inline utility occupying the toolbar/paper area and clipping its lower controls. The owner
explicitly requested a compact menu instead. The redesign moves five case choices into an anchored
overlay and format capture/application into separate ribbon controls; actual .15 visual acceptance
remains pending. No new screenshot set is requested.

IT: Conferma testuale del proprietario: nella .14 il maiuscolo funziona e Annulla ripristina la
frase. Sono confermate solo queste due azioni. Lo screenshot Aa mostra poi il pannello nel flusso
che occupa l'area della barra/documento e taglia i controlli inferiori; richiesto esplicitamente un
menu compatto. La correzione porta cinque voci in un menu ancorato e Copia/Applica formato nella
barra. Accettazione visiva reale della .15 ancora pendente; nessuna nuova serie di screenshot.

### Owner compact-menu acceptance / Accettazione menu — 2026-12-02

EN: The owner confirmed the .15 Aa menu is compact, next to its button and does not move or clip the
document. No additional image was required for that observation. The subsequent four crops identify
the same inline-surface defect in Link, Table and Cover. Conversion of all expanding surfaces
remains open; targeted popup verification follows that next candidate rather than asking for every
application screen. Keyboard/assistive technology, DPI, both languages and print remain separate
qualification.

IT: Confermato il menu Aa .15 compatto, vicino al pulsante, senza spostare/tagliare il documento.
Nessuna altra immagine necessaria per questa osservazione. Quattro ritagli successivi individuano lo
stesso difetto in Link/Tabella/Frontespizio; resta aperta la conversione di tutti i pannelli
espandibili. Prova mirata dei popup nella prossima candidata, senza ripetere tutte le schermate.
Tastiera/tecnologie assistive, DPI, entrambe le lingue e stampa restano qualifiche distinte.

### Preview.16 floating forms / Moduli flottanti — 2026-12-02

EN: All active expanding ribbon forms use bounded body portals.129 active editor tests and316
selected headless native tests pass; the clean-source Windows build is0 warnings/errors. The
previous published43284bb passes CI46770499819, including actual CEF/autosave; that smoke does not
test the new popup controls. No .16 live rendering or complete accessibility claim is made. One
requested check only: in a test note open Insert → Table, confirm it floats near the button without
moving the paper, then press Escape. A text result is enough; send an image only if broken.

IT: Tutti i moduli espandibili attivi sono portali body limitati alla finestra.129 test editor e316
nativi selezionati verdi, build pulita0/0. Il precedente43284bb passa CI46770499819 con CEF/
autosalvataggio reali; la smoke non prova i nuovi controlli popup. Nessuna qualifica visiva .16 o
accessibilità completa dichiarata. Una sola prova: in un appunto di test apri Inserisci → Tabella,
controlla che il popup resti vicino al pulsante senza spostare il foglio, poi premi Escape. Basta
esito testuale; immagine solo in caso di difetto.

### Preview.17 shortcut follow-up / Seguito scorciatoie — 2026-12-02

EN: Static review identified and closed queued toolbar-scroll dismissal and stale Escape reopening
while Find was being prepared. Open after instant scrolling on the next animation frame; cancel
pending work on context/tool/read-only/pointer/Escape.129 existing editor cases and strict checks
pass; no local graphical test is claimed. The single .16 Table-popup observation remains applicable
because that surface is unchanged; no new screenshot set is requested. Narrow-window Ctrl+F/H is an
additional remaining live keyboard check.

IT: Review statica chiude la ricerca richiusa dallo scroll in coda e la riapertura residua dopo
Escape. Apertura al frame dopo scroll istantaneo, cancellabile da contesto/strumenti/sola lettura/
puntatore/Escape.129 casi esistenti e controlli rigorosi verdi, nessuna prova grafica locale. La
singola osservazione Tabella .16 resta valida sul modulo invariato; nessuna nuova serie di immagini.
Ctrl+F/H in finestra stretta resta una prova tastiera da osservare dal vivo.

### Real CEF popup regressions / Regressioni popup CEF — 2026-12-02

EN: Runtime.Tests now requires ribbonPopupsVerified after actual CEF popup/form interactions in both
languages. It checks body/fixed/clamp geometry, retained invalid input and focus, Escape, overflow
shortcuts, result scroll, context/readonly cancellation before frames, a600px layout form in a short
test viewport, and real table insertion plus one Undo. The harness restores state and never sends
Windows input. Local qualification is compilation/script parsing only; execution is restricted to
the CI runner. This does not certify screen-reader editing, physical keyboard use, high-DPI
appearance or printed output. The user's single Table/Escape observation remains useful; no new
screenshot series is requested.

IT: Runtime.Tests richiede ribbonPopupsVerified dopo interazioni reali CEF in entrambe le lingue:
popup body/fixed/limitati, raw/focus/errori, Escape, scorciatoie in overflow, scroll risultati,
cancellazione contesto/readonly prima dei frame, form pagina600px in viewport basso, inserimento e
singolo Annulla. Ripristina lo stato e non invia input Windows. In locale solo build/parsing;
esecuzione riservata alla CI. Non certifica lettore schermo, tastiera fisica, DPI o stampa. Resta
utile la singola osservazione Tabella/Escape del proprietario, senza nuova serie di immagini.

### CEF-discovered search correction / Fix ricerca emerso in CEF — 2026-12-02

EN: The first new popup workflow did not pass: CI46892650881 stopped at IT result scrolling, after
the preceding popup/input/locale stages. The editor now explicitly scrolls the paper to current
selection while preserving input focus; six pure geometry cases bring active coverage to135. The
same real CEF assertion stays mandatory. Substages and failure-only typed diagnostics make Enter
delivery, focus, match count and scroll offsets distinguishable without logging note text. The .18
observation is separate from the earlier green .17 basic smoke; neither replaces physical keyboard,
DPI, assistive-technology or print qualification.

IT: La nuova prova non era verde: CI46892650881 si ferma sul risultato IT, dopo i precedenti popup/
errori/lingua. Ora il foglio raggiunge esplicitamente la selezione conservando il focus in Trova; 6
casi geometrici portano a135 gli attivi. La stessa assertion CEF resta obbligatoria. Fasi e
diagnostica tipizzata distinguono Invio, focus, conteggio e scroll senza testo degli appunti. Esito
.18 distinto dalla vecchia smoke .17; restano tastiera fisica, DPI, tecnologie assistive e stampa da
qualificare.
