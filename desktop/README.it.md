# StudyDesk Desktop

[English](README.md)

StudyDesk è un'applicazione Windows per appunti personali utilizzabile offline. Questa
implementazione è stata scritta con l'assistenza dell'AI ed è in fase di verifica progressiva; non è
una versione definitiva.

## Interfaccia e lingua

La Home presenta conteggi locali reali, appunti recenti e spazi di studio selezionabili. La barra
superiore riunisce menu a scomparsa, logo StudyDesk cliccabile, ricerca, **Nuovo elemento**, tema e
lingua. La barra laterale apre Home, tutti gli appunti, cestino e singoli spazi. Gli appunti
mantengono cinque schede: Editor, Dettagli, Avanzamento, Fonti e Azioni secondarie. I comandi server
restano nel fondo della barra laterale. La toolbar editor compare soltanto in modifica; il foglio A4
resta bianco.

La barra di modifica presenta icone SVG e gruppi titolati distanziati in Testo, Inserisci, Studio e
Layout. Tabella compare quando il cursore è in una tabella; nelle finestre strette i gruppi scorrono
orizzontalmente. La nuova barra richiede ancora verifica visiva e da tastiera dal vivo.

Il tema predefinito è scuro ardesia con accenti menta. La barra superiore permette di scegliere
**Scuro**, **Chiaro** o **Sistema**; la preferenza locale non modifica il contenuto degli appunti.
Il selettore della lingua cambia interfaccia nativa, finestre, messaggi, nomi accessibili ed editor
tra italiano e inglese. **Auto** sceglie italiano quando la cultura dell’interfaccia Windows è
italiana, altrimenti inglese. Testi e titoli scritti dall’utilizzatore non vengono tradotti.

La finestra iniziale è centrata e limitata all'area di lavoro del monitor primario nelle unità WPF;
anche i minimi si riducono quando serve per uno schermo portatile con ridimensionamento Windows.
Restano disponibili ridimensionamento della finestra e scorrimento del documento. I passaggi tra
monitor con densità diverse richiedono ancora verifica manuale.

Il gestore di accessibilità CefSharp incluso è sperimentale e di sola lettura. Sono implementati
focus da tastiera, etichette e controlli nativi. Le prove storiche della fondazione precedente
coprono 1320×860, 1280×800 e 1024×768 in entrambe le lingue. La prima struttura ridisegnata è stata
osservata a 1320×860 e 1024×768 prima delle aggiunte attuali a Home, navigazione, temi, Avanzamento,
Fonti, date e ricerca: questi nuovi flussi richiedono ancora verifica interattiva. Non sono state
aperte nuove finestre mentre il PC deve restare indisturbato. Vedi il
[registro di verifica UI](../docs/DESKTOP_UI_VERIFICATION.md). Restano da verificare modifica con
lettore di schermo, schermi ad alta densità e finestre native per i file. I soli test automatici non
costituiscono una dichiarazione di conformità accessibile.

Inserisci offre griglia tabella da tastiera/misure scelte, simboli, data testuale e frontespizi
originali modificabili. Layout comprende18 formati, misure custom e quattro margini indipendenti.
Applicare una geometria diversa attiva il formato documento2: la sincronizzazione richiede un centro
aggiornato con capability `rich-document-layout-v2`; altrimenti le modifiche locali restano
disponibili. La candidata ricca sotto aggiunge il formato 3 esplicito, senza aggiornare
automaticamente le note. Il [programma completo](../docs/EDITOR_FEATURE_PROGRAM.md) elenca il lavoro
aperto.

Il pannello Aa modifica maiuscole/minuscole della selezione e copia/applica il formato visivo,
compresi allineamento/interlinea del paragrafo, conservando i link senza usare la clipboard OS.

Aa è un menu compatto ancorato. Il gruppo Formato separato copia/applica il formato visivo;
l’apertura di Aa non ridimensiona il documento. Gli altri moduli espandibili attivi ora usano popup
flottanti limitati alla finestra; la verifica visiva mirata .16 resta aperta.

## Preview.19: equazioni, forme e caselle di testo

La preview portabile .19 è pronta in `artifacts/StudyDesk-0.2.0-preview.19-20261202`, qualificata
dalla [CI 21 / run 46928382766](https://github.com/sup3r93/StudyDesk/actions/runs/46928382766)
Windows isolata sul commit `6c2c56f6e00ab0acd51ef240fecd74431161b7ba` e da staging valido. Non è
rilascio, installazione, merge, distribuzione o completamento del programma Word. In modifica,
Inserisci offre **Equazione**, **Forma**, **Casella di testo** e **Modifica oggetto selezionato**,
con icone originali e popup limitati. Anteprima/Annulla conservano la nota. Errori o selezioni
diventate obsolete mantengono i valori da correggere; il modulo conferma il successo soltanto se la
modifica resta nel documento. Testo, titolo e nome accessibile Inserisci/Aggiorna seguono modalità e
lingua; i nomi DOM reali IT/EN sono verificati nel run Runtime isolato con esito positivo. Il
comportamento con lettore di schermo resta un gate manuale separato.

Le equazioni usano grammatica inerte limitata: operatori/confronti, gruppi, frazioni, radici,
apici/pedici, simboli previsti, fattoriale e sin/cos/tan/log/ln/exp a un argomento. Nessuna
esecuzione, moltiplicazione implicita, comando arbitrario o compatibilità LaTeX/Word completa. La
vista genera MathML controllato con testo di riserva. Le forme sono rettangolo, ellisse, triangolo,
linea e freccia nel flusso, con testo completo nella didascalia: non SVG importati o forme flottanti
con avvolgimento. La casella cresce con il corpo; modificarne misure/aspetto conserva i figli. Per
una nuova casella usa il cursore senza selezionare testo. Equazione/forma possono sostituire testo
ordinario selezionato; con un oggetto selezionato il nuovo viene aggiunto dopo.

Il primo inserimento ricco trattenuto attiva il formato 3 con sei campi geometrici e un solo
Annulla. Anteprima, errori, apertura, lingua e zoom non migrano note. Cambiare geometria in 3
conserva 3. I client vecchi conservano il raw non supportato senza semplificarlo silenziosamente;
per modificarlo serve un client compatibile. Limiti: documento raw 1 MiB e profondità 48; solo il 3
aggiunge il totale 10.000 tra nodi documento e occorrenze AST. Per formula: 2.048 byte UTF-8, 256
nodi AST e profondità 12; testo forma massimo 2.000 scalari Unicode.

Ricerca nativa e grafo comprendono il contenuto supportato; Trova/Sostituisci nell'editor lavora sul
testo ordinario, non sugli attributi delle equazioni/forme. Host/Runtime compilano con zero
avvisi/errori; 696 xUnit selezionati precedenti e 194 Node distinti sono evidenze separate, non un
nuovo run completo.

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

Restano aperti verifica visiva, alta densità, tastiera fisica, lettori di schermo, Word/LibreOffice,
stampa/PDF e vero riavvio CEF. Il programma completo ispirato a Word resta aperto. Questa anteprima
portabile non è rilascio, installazione, merge o distribuzione; nessuna nuova dipendenza esterna o
migrazione automatica. Sezioni, intestazioni/piè di pagina, campi e il programma Word restante non
sono completati da questo incremento.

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

## Base implementata

- Creazione immediata di spazi locali e appunti, senza registrazione né server.
- Navigazione dei dati reali da Home, tutti gli appunti, singolo spazio e cestino. La Home conta
  appunti/spazi attivi, elementi completati e appunti segnati da ripassare o con data
  odierna/scaduta. I metadata incompatibili sono esclusi dalle statistiche di studio con un
  messaggio esplicativo.
- Editor Tiptap open source incluso nell'applicazione: formattazione di base, titoli, elenchi,
  tabelle, annulla/ripeti e immagini PNG/JPEG incorporate.
- Presentazione in layout di stampa A4. L'impaginazione riguarda la visualizzazione e non inserisce
  elementi artificiali nel documento salvato.
- Salvataggio durevole di appunti e operazioni di sincronizzazione in SQLite. Il salvataggio
  automatico viene confermato dopo la transazione locale. La chiusura acquisisce prima l'ultima
  versione del testo dall'editor.
- Apertura degli appunti esistenti in lettura, con attivazione esplicita della modifica.
- Stato dello studio, percentuale, data del prossimo ripasso e registrazione esplicita del ripasso
  nella scheda Avanzamento.
- Creazione, modifica e rimozione delle fonti inserite dall’utilizzatore, anteprima e copia della
  bibliografia testuale, apertura esplicita di collegamenti HTTP(S) validati o DOI nel browser.
- Avanzamento e fonti salvati separatamente dal testo. Le date non valide restano visibili per la
  correzione; i formati metadata incompatibili sono conservati e non modificabili dal client meno
  recente. Le scritture usano lo stesso gate del testo e il confronto atomico della base metadata
  per rifiutare aggiornamenti concorrenti senza sovrascriverli.
- Cestino reversibile, ripristino, esportazione JSON strutturata ed esportazione PDF mediante il
  motore di stampa Chromium locale.
- Associazione facoltativa a un proprio server e sincronizzazione manuale. In caso di errore di rete
  gli appunti locali restano disponibili. Identità e generazione impediscono la sincronizzazione
  silenziosa verso un server sostituito.
- **Segnala un problema** apre il modulo GitHub nel browser di sistema. L'app non invia
  automaticamente appunti, registri, credenziali o altri dati diagnostici.

## Compilazione e avvio

Questa è una compilazione di sviluppo dipendente dal runtime, non un installer o una distribuzione
autosufficiente. Per compilarla servono Windows x64, un SDK .NET capace di usare .NET 10/C# 14 e
Node.js/npm compatibili con gli strumenti editor fissati nel progetto. La prima compilazione scarica
le dipendenze; l'editor completo è locale e l'uso offline ordinario non richiede Node.js o npm.

Per avviare una copia su un altro PC Windows x64 serve
[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), comprensivo di
WPF: il solo runtime console non basta. Il pacchetto .NETCore di CefSharp richiede anche un runtime
Visual C++ x64 compatibile, come indicato dalla
[documentazione di ridistribuzione](https://github.com/cefsharp/CefSharp/wiki/Output-files-description-table-%28Redistribution%29).
Microsoft distribuisce il
[Visual C++ v14 Redistributable](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/)
compatibile attuale. Questi prerequisiti non vengono inclusi o installati automaticamente.

Windows 10/11 fornisce il componente facoltativo `d3dcompiler_47.dll`: StudyDesk esclude la copia
locale dagli output di compilazione, pubblicazione e test, senza disattivare la GPU. I controlli di
compilazione e pubblicazione rifiutano output precedenti che contengono ancora quella DLL. Il
distinto componente open source `dxcompiler.dll` resta incluso con gli altri file Chromium. L'avvio
esegue lo stesso controllo completo delle dipendenze ufficiale e ammette soltanto quel percorso
locale mancante dopo aver verificato il modulo caricato dal percorso assoluto di sistema Windows. Il
modulo resta caricato fino alla chiusura di Chromium. La prova reale di editor e salvataggio passa
sul PC Windows attuale senza FXC locale; altre versioni Windows e installazione su PC pulito restano
non qualificate.

L'intera cartella di output, le dipendenze Chromium native e gli avvisi `ThirdParty/` devono restare
insieme. Installazione e rilevamento dei prerequisiti su PC pulito non sono qualificati. Non vengono
dichiarati installer firmato, configurazione automatica, distribuzione autosufficiente o
compatibilità verificata su macchina pulita.

Dalla radice della repository:

```powershell
npm --prefix desktop/editor ci --ignore-scripts --no-audit --no-fund
npm --prefix desktop/editor run build
dotnet build desktop/src/StudyDesk.Desktop/StudyDesk.Desktop.csproj
dotnet run --project desktop/src/StudyDesk.Desktop/StudyDesk.Desktop.csproj --no-build
```

L'eseguibile attuale viene creato in
`desktop/src/StudyDesk.Desktop/bin/Debug/net10.0-windows/win-x64/`. La compilazione e la
pubblicazione includono l'editor e gli avvisi di licenza in `ThirdParty/`. Per distribuire l'app
serve l'intera cartella di output, comprensiva dei file Chromium.

Test mirati sui confini di sicurezza nativi:

```powershell
dotnet test desktop/tests/StudyDesk.Desktop.Ui.Tests/StudyDesk.Desktop.Ui.Tests.csproj
```

La [prova reale Chromium](tests/StudyDesk.Desktop.Runtime.Tests/README.md) separata avvia la
finestra nativa e l'editor su dati sintetici, verificando IPC, salvataggio, chiusura e rilettura. È
un comando eseguibile: il solo `dotnet test` non esegue questa prova.

## Pacchetto ordinato di anteprima

La radice del pacchetto preparato contiene solo README.md, StudyDesk.exe, Updater.exe e
Uninstaller.exe, oltre a runtime/. Il publish completo WPF/CEF/editor rimane sotto
runtime/app/versione; librerie gestite e native non vanno spostate singolarmente. Gli avvisi
originali restano allegati. Avvia StudyDesk.exe della radice. I comandi di sviluppo sopra producono
output del compilatore, diverso da questo pacchetto ordinato.

Updater usa per ora un pacchetto firmato offline, una chiave pubblica esterna e l'impronta ottenuta
indipendentemente; non cerca o scarica automaticamente aggiornamenti GitHub. Entrambi gli strumenti
mostrano anteprima/conferma e consentono recupero esplicito. Il disinstallatore conserva dati
privati e file ignoti; rimangono dichiarati il suo eseguibile e il gate vuoto. La
[guida bilingue al pacchetto](packaging/README.md) descrive comportamento e limiti. Il profilo final
non equivale a installer qualificato o rilascio applicativo firmato.

## Configurazione privata e primo avvio offline

Al primo avvio StudyDesk crea `%LOCALAPPDATA%/StudyDesk/.env` con percorsi assoluti per lo spazio
locale e l'associazione protetta al server. Per l'uso locale non servono nome utente, password o
token. Crea uno spazio, crea un appunto e inizia a scrivere. Puoi collegare un server in seguito.

La configurazione viene letta dal file `.env` privato; le variabili del processo hanno precedenza.
Le variabili supportate sono:

| Variabile                                   | Scopo                                                                                             |
| ------------------------------------------- | ------------------------------------------------------------------------------------------------- |
| `STUDYDESK_DESKTOP_ENV_FILE`                | Percorso assoluto facoltativo di un altro `.env` privato, utile per installazioni o test isolati. |
| `STUDYDESK_DESKTOP_DATA_DIR`                | Cartella assoluta con `workspace.sqlite3` e i file locali del browser.                            |
| `STUDYDESK_DESKTOP_TOKEN_FILE`              | Percorso assoluto dell'associazione al server protetta per l'utente Windows.                      |
| `STUDYDESK_DESKTOP_CONNECTION_FILE`         | Percorso assoluto della copia JSON consultiva e non segreta dell'identità del server.             |
| `STUDYDESK_DESKTOP_THEME`                   | `dark` (predefinito), `light` o `system`; il selettore conserva il tema locale.                   |
| `STUDYDESK_DESKTOP_LANGUAGE`                | `auto`, `it` oppure `en`; il selettore conserva la preferenza locale.                             |
| `STUDYDESK_DESKTOP_ALLOW_INSECURE_LOOPBACK` | `false` predefinito; eccezione esplicita solo per HTTP di sviluppo su IP loopback letterale.      |

Le nuove cartelle private ricevono permessi per l'utente Windows corrente, SYSTEM e gli
amministratori locali. Le cartelle esistenti accessibili ad altri utenti vengono rifiutate, compresi
i permessi solo ereditabili che esporrebbero i nuovi file. File di configurazione, database e
associazione già esistenti vengono verificati per permessi estranei e reparse point prima
dell'utilizzo. Scegli un percorso locale privato, evitando cartelle condivise e giunzioni del
filesystem. Questa milestone non cifra gli appunti SQLite; protegge invece le credenziali del server
tramite Windows DPAPI per l'utente Windows corrente.

## Server dati facoltativo

Scegli **Connetti un server dati**, inserisci l'origine HTTPS e il token del dispositivo di 64
caratteri, quindi conferma che lo spazio locale debba essere sincronizzato con quel server. La
finestra verifica l'identità con una richiesta autenticata leggera prima di salvare l'associazione;
l'associazione non deve scaricare tutti gli appunti. Destinazione e token sono protetti insieme in
un unico file sostituito atomicamente. Il JSON consultivo non viene mai usato per scegliere dove
inviare la credenziale. I token restano nel trasporto C# nativo e non entrano nell'editor
incorporato.

**Sincronizza** invia le operazioni in ordine e scarica uno snapshot aggiornato. Il trasferimento
avviene a blocchi con identici server, generazione e cursore. Un download interrotto o una
cronologia cambiata non vengono applicati né usati per confermare operazioni locali. Ogni risposta è
limitata a 32 MiB; questa versione supporta snapshot fino a 256 MiB di JSON e 100.000 elementi per
sincronizzazione. Raccolte superiori richiedono un futuro trasferimento incrementale; gli appunti
locali restano disponibili quando viene raggiunto un limite. Questa milestone usa versioni server e
aggiornamenti condizionati; non offre ancora collaborazione CRDT o fusione automatica dei conflitti.
Le modifiche locali in conflitto vengono conservate invece di essere sovrascritte silenziosamente.
Azioni secondarie elenca i problemi durevoli e permette una scelta esplicita tra riprovare la
propria versione e usare quella del server; in questo secondo caso crea prima un JSON locale di
recupero. La sincronizzazione può essere annullata senza eliminare le operazioni locali non
confermate. L'associazione non crea un servizio centrale di account condivisi.

In produzione è richiesto HTTPS con verifica ordinaria del certificato. Il trasporto nativo non
segue reindirizzamenti e non usa proxy. HTTP di sviluppo richiede contemporaneamente
`STUDYDESK_DESKTOP_ALLOW_INSECURE_LOOPBACK=true` e un'origine su IP loopback letterale, per esempio
`http://127.0.0.1:5091`; l'eccezione non accetta nomi DNS, incluso `localhost`.

Le informazioni di studio richiedono la capacità server `page-study-data-v1`, anche quando non ci
sono operazioni locali da inviare. Un server precedente interrompe la sincronizzazione prima di
congelare operazioni o applicare uno snapshot; appunti e informazioni locali restano disponibili.
L’interfaccia chiede di aggiornare il server invece di perdere metadata. Le fonti sono riferimenti
inseriti dall’utilizzatore, non verifiche cliniche automatiche; l’app non ne scarica il contenuto.

Il formato 2 richiede `rich-document-layout-v2`; il 3 richiede entrambe questa capability e
`rich-document-objects-v3`. La pagina corrente salvata è controllata prima di congelare la coda;
ogni altro intento viene controllato prima del proprio POST e, se rifiutato, resta integro e non
confermato. Prove raw limitate verificano ricevute e snapshot completi prima di import/conferme
atomici. Nessun aggiornamento automatico del centro o migrazione di note/profili.

## Limiti attuali

L'editor nativo accetta documenti fino a 1 MiB e immagini PNG/JPEG incorporate fino a 256 KiB
ciascuna; gli stessi controlli precedono il caricamento dei documenti salvati o sincronizzati. In
questa base non sono accettate immagini remote, SVG forniti dall’utente o incorporamenti attivi. Le
forme della candidata generano SVG controllati da dati inerti validati. Le risorse dell'editor
provengono esclusivamente dal pacchetto installato e non accedono alla rete esterna. La
registrazione nativa deve riuscire prima del caricamento dell'indirizzo locale; ogni richiesta
locale disabilita inoltre il caricatore di rete ordinario e riceve sempre una risposta file/errore.
Il messaggio del bridge è limitato a 2 MiB UTF-8 prima della creazione dell'evento e ricontrollato
dal subscriber; resta più restrittivo il limite dei singoli documenti.

Sono implementate esportazioni PDF, JSON strutturato, Markdown, HTML autonomo e DOCX. La candidata
aggiunge equazioni/forme/caselle limitate come sopra, non disegno libero/grafici, sezioni,
intestazioni/piè di pagina o Word completo. Import DOCX, allegati/media, controlli stampa più
ricchi, ulteriori blocchi di studio, scale cliniche, spazi condivisi, Windows Hello, installer
firmato e migrazione Studiario restano attività distinte. Studiario non viene eliminato o
modificato. La cronologia locale sotto è consultabile ma non offre ripristino/applicazione. Copie
locali e sincronizzazione non sostituiscono backup indipendenti verificati.

## Componenti open source

L'host usa CefSharp 156.0.300 (licenza in stile BSD), Chromium Embedded Framework 156.0.30 (licenza
CEF in stile BSD e avvisi Chromium) e Tiptap 3.35.1 (MIT), basato su ProseMirror. Gli avvisi di
ridistribuzione dei pacchetti installati sono conservati in `src/StudyDesk.Desktop/ThirdParty/`;
`Editor.NOTICES.txt` include le licenze delle dipendenze di produzione dell'editor. Non sono
richieste estensioni Tiptap proprietarie né servizi ospitati.

Consulta [architettura](../docs/ARCHITECTURE.md), [roadmap](../docs/ROADMAP.md) e
[standard di sviluppo](../docs/CODING_STANDARDS.md) per il piano complessivo.

Le modifiche attuali ad Avanzamento e Fonti hanno verifiche di compilazione e test non visivi su
date e riferimenti. La prova ampliata con WPF/Chromium reale è preparata ma ancora da eseguire,
insieme ai controlli interattivi dei moduli, degli errori data e dell’alta densità. Le osservazioni
precedenti su editor e layout non qualificano automaticamente questi moduli nuovi.

## Ricerca locale nella raccolta

Usa il campo della raccolta o Ctrl+K per cercare nei titoli, nel testo salvato e nei campi delle
fonti supportate dello spazio, di tutti gli appunti o del cestino correnti. Dalla Home la ricerca
salva prima il documento conservato e poi apre la raccolta completa. La ricerca è cancellabile e
lavora fuori dal thread grafico. La query vuota ripristina l'intera raccolta; la ricerca limitata
dichiara i primi 100 risultati senza fingere un conteggio totale. Il filtro non salva né chiude il
documento aperto, anche quando esce dai risultati. Esc svuota il filtro. La verifica interattiva
della nuova ricerca resta da eseguire insieme alla prova ampliata dei flussi di studio.

La selezione nativa delle immagini legge al massimo 256 KiB più un byte sentinella, controlla la
firma PNG/JPEG e invia all’editor soltanto un data URL. La richiesta è limitata alla pagina e alla
sessione attualmente in modifica; il percorso del file rimane nel processo nativo.

## Albero, elementi e collegamenti interni

La barra laterale presenta gli spazi come radici di un albero reale: cartelle, sottocartelle e
documenti conservano le proprie identità e relazioni. Il comando **+** di uno spazio o di una
cartella e **Nuovo elemento** aprono lo stesso modulo per Cartella, Pagina, Procedura, Schema e
Appunto, con destinazione esplicita e modelli iniziali vuoti. Le cartelle mostrano solo i figli; non
aprono editor, Avanzamento o Fonti. Le relazioni precedenti con un documento padre restano visibili,
mentre i nuovi elementi possono avere come padre soltanto una cartella reale.

**Grafo** mostra i documenti locali e i collegamenti interni salvati. In modifica, **Azioni
secondarie → Inserisci collegamento a un appunto** permette di cercare documenti disponibili e
scegliere un testo fino a 200 caratteri. Il collegamento conserva l'identità della destinazione.
L'inserimento mantiene occupata la navigazione fino alla risposta effettiva dell'editor e al
salvataggio locale; dopo cinque secondi compare uno stato di attesa senza abbandonare l'operazione.
Home, raccolte, selezioni dell'albero, risultati di ricerca e nodi del grafo salvano il documento
corrente prima di cambiare destinazione. Il filtro di una raccolta già aperta non cambia documento.

Il grafo limita la visualizzazione a 400 documenti e 4.000 collegamenti e offre una lista nativa
alternativa. Compilazione e test non visivi non qualificano ancora questi nuovi flussi per tastiera,
lettore di schermo, proporzioni o alta densità: la verifica interattiva resta da eseguire.

## Attività personali, calendario e libretto

Le destinazioni globali **TO-DO**, **Calendario** e **Libretto** usano la finestra e la barra
superiore esistenti. Restano locali finché **Collega strumenti personali** non viene confermato
esplicitamente per il centro del proprietario già configurato. **Sincronizza strumenti personali**
trasferisce il loro archivio privato separatamente dagli appunti e da eventuali bozze invalide. La
ricerca contestuale filtra lo strumento corrente (il giorno selezionato nel Calendario); **Nuova
attività/evento/esame** e Ctrl+N creano il corrispondente elemento personale. Ctrl+K porta alla
ricerca. Seleziona una riga e usa Modifica o Invio; Esc annulla un modulo. La barra laterale può
essere nascosta quando serve più spazio orizzontale.

TO-DO comprende note, priorità esplicita, scadenze facoltative di sole date, filtri per stato,
ordinamento, completamento, riapertura e storico delle transizioni confermate. Ogni strumento ha una
vista del proprio cestino reversibile con ripristino. La modifica usa la versione aperta: se un
altro processo cambia il record, il modulo conserva l'input e offre un comando esplicito di
ricaricamento che scarta le modifiche del modulo. Un salvataggio fallito lascia il modulo aperto.
Scritture accettate e aggiornamento successivo terminano prima di sbloccare la navigazione.

Il Calendario combina un selettore mensile nativo e l'elenco degli eventi del giorno selezionato.
Per la giornata intera mostra una fine inclusa: dal 10 al 12 salva il termine esclusivo al 13. Gli
eventi con orario distinguono fuso originale e campi in formato 24 ore. I buchi dell'ora legale
restano errori correggibili; gli orari ripetuti richiedono scelte separate dell'offset UTC di inizio
e fine e mostrano la durata effettiva prima del salvataggio. Il fuso di visualizzazione cambia
soltanto la vista. Istanti UTC, offset e identificativi originali non più disponibili restano
visibili; un fuso assente o un offset salvato non più coerente richiede una modifica valida
esplicita, senza spostamenti automatici. Annulla conserva l'evento salvato.

Il Libretto comprende CFU decimali positivi, esiti pianificato/superato con voto/idoneità/
convalidato/non superato, voti 18–30 e lode solo con 30. Usa il separatore decimale della lingua
selezionata, senza separatori delle migliaia. I voti convalidati entrano nella media soltanto dopo
una scelta esplicita. CFU acquisiti e CFU usati nella media sono distinti; la media indicativa è
arrotondata solo per mostrarla e non costituisce un calcolo ufficiale dell'ateneo.

Il database personale separato si inizializza al primo accesso. Un archivio personale incompatibile
o non leggibile non viene azzerato e non impedisce l'accesso agli appunti. La sincronizzazione delle
pagine non trasferisce attività, eventi o esami personali. Sono disponibili test non visivi su
parsing, culture, sicurezza delle destinazioni, archivio futuro reale, query e localizzazione; i
flussi reali dei moduli, tastiera/lettore di schermo, layout compatti e alta densità richiedono
ancora verifica interattiva.

## Esportazioni leggibili Markdown, HTML e DOCX

Nelle **Azioni secondarie** della nota, usa **Esporta Markdown…**, **Esporta HTML…** o **Esporta
DOCX…**. Restano disponibili PDF e JSON strutturato. L'app salva prima la nota, rilegge la versione
persistita più recente e la elabora in un worker mantenendo la prenotazione della navigazione
nativa. Cartelle e formati documento non supportati non diventano silenziosamente appunti esportati.

Le opzioni includono esplicitamente **fonti e tutte le note dei riferimenti** per impostazione
iniziale. **L'avanzamento privato è disattivato inizialmente** e richiede una scelta deliberata; può
comprendere stato, percentuale e date di ripasso. Le intestazioni generate usano la lingua corrente
dell'app, senza tradurre i testi dell'utilizzatore. Verifica gli avvisi localizzati prima di
scegliere la destinazione. Annullare la verifica o il dialogo del file non crea output. Eventuali
stili/layout semplificati, riferimenti interni inattivi, metadata omessi e stato nel cestino sono
indicati esplicitamente.

La prima versione conservativa crea soltanto un **nuovo file locale `.md`, `.html` o `.docx`**, con
estensione esatta e limite di 8 MiB (UTF-8 per il testo, ZIP per DOCX). Non sovrascrive file
esistenti, database o configurazioni e rifiuta nomi dispositivo, flussi alternativi e percorsi di
rete. Il successo viene confermato solo dopo scrittura e flush completati. Se un errore lascia un
nuovo file parziale, l'app lo conserva, segnala l'esportazione non riuscita e non cancella
automaticamente percorsi. Non considerare completo quel file parziale.

Sono formati di lettura e scambio, non backup nativi o riproduzioni con stampa garantita. Tabelle,
schemi e stampa possono avere una presentazione diversa; le immagini incorporate dipendono anche dal
lettore Markdown. Non vengono eseguite richieste di rete dal renderer o aperture automatiche del
file esportato. Dialoghi nativi, tecnologie assistive e layout compatti/ad alta densità richiedono
ancora verifica interattiva; i controlli attuali coprono opzioni/avvisi, culture, sequenza di
scrittura ed errori su file temporanei reali senza avviare finestre.

DOCX usa i writer XML/ZIP del framework, senza incorporare Word o un SDK Office. Conserva titoli,
liste ordinarie e tabelle semplici; le strutture complesse sono semplificate con avvisi. Le immagini
sono rappresentate da un avviso e dai testi alternativi/titoli/dimensioni salvati, senza
incorporarle. I collegamenti restano testo inerte. XML complessivo e ZIP hanno ciascuno limite 8
MiB. La revisione degli avvisi indica queste differenze; resa, paginazione e tecnologie assistive in
Word/LibreOffice restano da qualificare. Vedi il
[contratto del componente export](src/StudyDesk.Desktop.Core/Export/README.md).

Per le equazioni 3, Markdown conserva testo leggibile, HTML genera MathML controllato con testo di
riserva e DOCX scrive OMML strutturale più testo/sorgente. Le forme DOCX conservano testo completo
etichettato, non una forma Word modificabile; le caselle conservano il corpo con avviso di
semplificazione di cornice/layout. Verifica tutti gli avvisi prima del nuovo file: niente geometria
identica, round-trip Word o fedeltà di stampa garantiti.

## Modifiche concorrenti e copie delle bozze

Il salvataggio confronta titolo, testo e gerarchia caricati originariamente nella stessa transazione
SQLite, separatamente dalle revisioni di metadati/sincronizzazione. Un'altra modifica non viene
sovrascritta silenziosamente. Il banner persistente sospende l'autosalvataggio e offre **Conserva
bozza e ricarica**. L'app raccoglie titolo grezzo, contenuto, input Fonti/Avanzamento e testo esatto
della data prima di creare un nuovo JSON privato. La ricarica è consentita soltanto dopo copia
completa e flush. Un'identità non disponibile non viene ricreata; il cestino resta in sola lettura.

Sono file di recupero inerti, non appunti importati automaticamente o modifiche integrate. Errori e
copie parziali conservano la bozza corrente e non vengono dichiarati recuperi riusciti. Il limite di
dimensione è esplicito e non tronca input. L'interfaccia futura di recupero/import resta aperta.

## Backup locale e recupero inerte

Il comando globale **Backup** offre **Crea**, **Verifica** ed **Estrai**. La creazione raccoglie la
bozza grezza di questa finestra e riserva temporaneamente l'area di lavoro, senza forzare input
invalidi nel salvataggio della nota. Se la cattura non è disponibile, proseguire con i soli dati
salvati richiede una scelta esplicita. Alla chiusura del dialogo torna lo stato precedente di
autosave. Verifica ed estrazione non attivano profili, non associano server e non inviano code.

Scegli un nuovo nome ZIP. Per estrarre servono un padre privato esistente e un nuovo nome, senza
riutilizzare una destinazione esistente. Gli archivi sono in chiaro: conservali in un percorso
privato. Si verifica integrità, non autenticità. Ogni database ha una copia coerente, ma la coppia
non è un'istantanea atomica unica. Credenziali/configurazioni sono escluse; appunti, dati personali
supportati, storico, code e recuperi riconosciuti restano. L'annullamento può attendere la copia
nativa in corso. Output pubblicati incerti o staging trattenuto vengono segnalati e conservati,
senza essere dichiarati successi verificati. Nessun file o cartella viene aperto automaticamente.

L'estrazione produce snapshot inerti: non equivale a ripristino del profilo o import automatico
delle bozze. Resa, tastiera, scalabilità e chiusura della finestra reale richiedono ancora collaudo.

## Cronologia locale in sola lettura

Apri **Azioni secondarie → Cronologia revisioni** per consultare le revisioni salvate su questo PC
senza salvare, catturare o sostituire la bozza aperta. Revisioni precedenti cambia la pagina
mostrata; Aggiorna torna alle recenti. La registrazione locale include l'offset UTC e non identifica
l'istante della modifica originale sul server.

L'anteprima Markdown è testo selezionabile, con link inattivi, dati immagine omessi e limite
esplicito di 128 KiB. Fonti e Avanzamento privato restano nella revisione, ma sono esclusi dalla
sola anteprima. Formati o dimensioni non visualizzabili vengono dichiarati non disponibili. La
chiusura attende le letture in corso. Non ci sono ripristino/applicazione/export dalla cronologia né
pulizia automatica per retention. Tastiera/focus, scala e resa dei dialoghi reali restano da
qualificare. Vedi il [contratto dello storico locale](src/StudyDesk.Desktop.Core/Storage/README.md).

### Popup barra .16

Tabella, frontespizio, simboli, data, collegamento, ricerca/sostituzione e impaginazione custom ora
usano moduli flottanti non modali e limitati alla finestra. Aa conserva il menu compatto.
Escape/chiusura esterna conserva la selezione; validazioni fallite conservano i valori digitati.
Nessun pannello spinge il foglio in basso. Verifica visiva reale dei popup ancora da completare.

### Navigazione nei risultati di ricerca

Invio in Trova raggiunge il risultato letterale successivo mantenendo il focus nella query. Il
foglio porta a vista il testo selezionato indipendentemente dal focus editor. Maiusc+Invio torna
indietro; Escape chiude senza modificare l'appunto. Sostituzione conserva il singolo Annulla.
