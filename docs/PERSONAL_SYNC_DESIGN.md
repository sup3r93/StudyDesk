# Private personal synchronization / Sincronizzazione personale privata

## English

Status: implemented in the local development draft, with synthetic integration and migration tests.
The server gate remains disabled by default. This does not deploy a service, pair the owner's real
computers, activate an extracted backup or qualify the real interface. See
[PROJECT_STATUS.md](../PROJECT_STATUS.md) for the current audit/build checkpoint.

### Use on desktop and laptop

1. Keep using TO-DO, Calendar and Exams offline. Each installation retains its own SQLite archive.
2. Configure the same owner-controlled server on both PCs through the existing token pairing flow;
   use distinct device credentials. An Owner token grants access to the complete owner archive. A
   shared-space invitation is not personal authorization. Sharing/invitation roles remain a separate
   milestone; do not provision an Owner credential merely to share one space.
3. After server qualification, its operator can deliberately set
   `STUDYDESK_SERVER_PERSONAL_SYNC_ENABLED=true` in the private selected server environment file.
   The example stays `false`. The authenticated personal access route must advertise
   `personal-owner-sync-v1`; the public server response does not disclose the owner archive.
4. Select **Connect personal tools**, review the chosen center and explicitly allow existing local
   records to be uploaded. Cancel keeps them local. Migration alone never authorizes upload.
5. Select **Synchronize personal tools** on each PC to exchange committed personal changes. This is
   manual synchronization, independent from note saving and from an invalid open note draft. Saved
   on this PC, pending, synchronized and conflict refer specifically to personal records. A receipt
   from the center does not prove that the other PC has already downloaded the change.

First association combines distinct record IDs from both PCs. A collision on the same identity keeps
both whole records for explicit comparison. There is no clock-based winner or field merge. An
incompatible center, revoked token or different origin/server/archive/generation/device suspends
sending without deleting local work. Existing frozen operations cannot be relabeled to a new center;
changing associations is not an automatic migration/reset flow.

### Conflicts and history

The comparison shows the specific rejected local proposal and the displayed personal-server head.
Choose a complete version deliberately; neither choice is preselected. Confirmation covers the
chosen version and the earlier rejected changes from which it descends. Their original copies and
receipts stay in history. Later successors remain separate and are never silently acknowledged.

A decision gets a new operation/revision/decision identity and compares both the displayed server
version and revision ID under the full binding. If the server changes before acceptance, another
comparison is required. A rejected decision cannot be recycled as a newly confirmed decision.
Completion/reopening events remain distinct from resolutions: a resolution has no task transition,
even when it changes current task state. Accepted business history, legacy provenance and rejected
recovery are separately classified. Calendar wall times, original UTC instants, explicit offsets,
date-only ranges and examination credits/grade flags are not recomputed during import.

The recovery browser is read-only and paginated. It retains original pending/legacy/rejected facts;
it does not silently reapply a snapshot, promote a rejected action or send a newer local draft in
place of the rejected version shown. A blocked offline successor retains its own server proof and
can be reviewed as its own complete version. The selected record also offers read-only, paginated
server history with accepted/legacy/recovery categories. An accepted whole-record decision is
labeled as a decision, separately from task completion or reopening; history browsing changes no
local head and starts no upload.

### Persistence and boundaries

`personal-study.sqlite3` is separate from notes and shared-space data. Snapshot JSON remains format
1; opted-in database schema 2 uses separate canonical tables and keeps the three original legacy
tables behind nine SQLite INSERT/UPDATE/DELETE fences. An already-initialized actual v1 binary was
verified to fail its next write after migration. Compatible writes atomically retain a revision,
real task transition when present and one intent per mutation; edits are not coalesced.

The server's separately named personal tables share its private workspace database so archive
identity, heads, immutable history and original receipts commit together. `OwnerArchiveId` is common
to the owner's distinct device tokens; `DeviceId` identifies the actor and receipt namespace.
`PersonalGeneration` is independent of note generation. Every personal route requires Owner access;
uploads authenticate again after counted parsing under the same revocation gate, including errors.
Personal data never enters page snapshots, space exports or invited-space permissions.

Raw legacy JSON and UTC facts survive migration. Stable event IDs use full SHA-256 over strict-UTF-8
fields, each prefixed by its UInt32 little-endian byte length, including a domain. Enum fields use
invariant underlying integers; UTC uses round-trip spelling. Native identities include a separately
persisted nonce. Local CAS, source version and server version are distinct. Frozen operations and
original receipts are immutable across retries. The state-comparison hash omits only local Version;
it never replaces the raw source snapshot.

Downloads are staged privately before one validated atomic apply. Changed/incomplete/oversized
snapshots do not partially replace heads or advance the imported cursor. Pending local work and
unresolved issues prevent a remote head from replacing the local branch. A coherent local view reads
all three tools and synchronization status from one transaction. There are no database locks held
across HTTP. The native coordinator cancels and drains actual work before modal, backup, history,
pairing and close transitions; personal synchronization never forces note saving.

### Protocol and limits

| Route                                                | Purpose                                                                  |
| ---------------------------------------------------- | ------------------------------------------------------------------------ |
| `GET /v1/personal/access`                            | Fresh owner permission, binding, device and private capability           |
| `GET /v1/personal/snapshot/chunks`                   | Coherent bounded full archive with stable cursor/offset                  |
| `GET /v1/personal/changes`                           | Bounded immutable high-water change groups                               |
| `POST /v1/personal/sync/push`                        | Seed, conditional write, legacy import or explicit whole-record decision |
| `GET /v1/personal/receipts/{deviceId}/{operationId}` | Exact original owner-archive receipt                                     |
| `GET /v1/personal/items/{itemId}/history`            | Bounded accepted, legacy or recovery category                            |

The current desktop cycle uses a complete staged snapshot; incremental server/client primitives do
not imply an incremental local synchronization cycle. Limits are explicit: 128 KiB logical UTF-8 per
snapshot, 1 MiB serialized operation, 8 operations and 8 MiB per push/message, 64 entries per page,
and at most 100,000 staged entries. The local serialized stage is capped at 512 MiB; the transport
also bounds decoded content and total HTTP transfer. Exceeding a limit fails intact, without pruning
history or truncating input. Initial snapshot continuation rejects archive changes and may need
retry during sustained writes; starvation-free transfer is not claimed.

`PersonalStudyStore` exposes `EnableSynchronizationAsync`, `GetBindingPreviewAsync`,
`ConfirmBindingAsync`, `GetSyncViewAsync`, `FreezePendingAsync`, `ApplyReceiptsAsync`,
`BeginSnapshotStageAsync`/`AppendSnapshotChunkAsync`/`CommitSnapshotStageAsync`/`AbortSnapshotStageAsync`,
`ApplySnapshotAsync`, `GetSyncIssuesAsync`, `GetResolutionRemoteRecordAsync`,
`GetResolutionPreviewAsync`, `ResolveIssueAsync` and `GetRecoveryRevisionsAsync`.

Backup creation, verification and inert extraction recognize exact v1/v2 schema objects and the
legacy-write fences. Personal queues, receipts, history and incomplete stages are retained;
credentials/configuration remain excluded. Extraction does not associate a server or replay a queue.
Backup activation/import, retention, automatic hard deletion, actual multi-machine setup,
visual/DPI/keyboard/assistive-technology checks and Linux deployment qualification are separate
release gates. A replica is not a replacement for independently verified backups.

## Italiano

Stato: implementato nella bozza locale, con test sintetici di integrazione e migrazione. Il gate
server resta spento per default. Questo non distribuisce il servizio sulla VPS, non collega i PC
reali e non attiva backup estratti; lo stato verificato è in
[PROJECT_STATUS.md](../PROJECT_STATUS.md).

### Uso su fisso e portatile

1. TO-DO, Calendario e Libretto restano utilizzabili offline, con un archivio SQLite per PC.
2. Associa lo stesso centro del proprietario sui due PC con token distinti. Un token Owner accede
   all'intero archivio personale. Inviti e ruoli per condividere un solo spazio sono una fase
   separata: non creare un token Owner soltanto per condividere quello spazio.
3. Dopo la qualificazione del server, l'operatore può impostare deliberatamente
   `STUDYDESK_SERVER_PERSONAL_SYNC_ENABLED=true` nel file ambiente privato selezionato. L'esempio
   resta `false`; la capability personale arriva soltanto dall'accesso owner autenticato.
4. Usa **Collega strumenti personali**, verifica il centro e acconsenti esplicitamente all'invio dei
   dati già presenti. Annulla li mantiene locali; la sola migrazione non autorizza upload.
5. Usa **Sincronizza strumenti personali** su ciascun PC. È una sincronizzazione manuale,
   indipendente dal salvataggio delle note e dalle loro bozze invalide. Gli stati personali non
   dichiarano sincronizzati gli appunti e una ricevuta del centro non prova che l'altro PC abbia già
   scaricato la modifica.

Identità diverse dei due archivi vengono combinate. Sulla stessa identità si confrontano record
interi conservando entrambe le versioni, senza vincitore scelto dall'orologio o merge dei campi.
Centro incompatibile, revoca o binding cambiato fermano gli invii senza cancellare lavoro. Code
congelate non vengono rietichettate verso un nuovo centro e non esiste un reset automatico.

### Conflitti, cronologia e conservazione

Il confronto mostra esattamente la proposta locale respinta e la versione del centro visualizzata,
senza scelta predefinita. La decisione vale per quella versione completa e per gli avvisi delle sue
modifiche antenate; copie e ricevute restano nella cronologia. I successori più nuovi richiedono una
scelta separata. La nuova decisione confronta versione e ID della revisione remota dentro il binding
completo; se la head cambia serve un nuovo confronto e un nuovo ID di decisione.

Una risoluzione non genera completamenti o riaperture, anche quando cambia lo stato corrente del
TO-DO. Ledger accettato, provenienza legacy e recovery respinte restano distinti. Import e retry non
ricalcolano UTC, orari locali, offset, intervalli di sole date, CFU o flag dei voti. Il browser
recovery è paginato e in sola lettura: non reinvia copie né promuove azioni rifiutate. Un successore
offline bloccato mantiene una propria prova e può essere confrontato separatamente. Per il record
selezionato è disponibile anche la cronologia del centro, paginata e in sola lettura, nelle
categorie accepted/legacy/recovery. Una decisione accettata è etichettata separatamente da
completamento e riapertura; consultare lo storico non cambia head e non avvia upload.

Il formato JSON resta 1; lo schema database 2 è una migrazione esplicita e atomica. Nove trigger
rendono non modificabili le tre tabelle originali. Una prova con il vero binario v1 già
inizializzato ha verificato il rifiuto della sua scrittura successiva. Ogni modifica compatibile
conserva una revisione, l'eventuale azione reale e un intent, senza accorpare le modifiche. ID
SHA-256 stabili, nonce persistiti e ricevute originali rendono i retry immutabili; versione locale,
sorgente e server restano distinte. L'hash di confronto esclude soltanto Version e non sostituisce
il JSON originale.

OwnerArchiveId è comune ai dispositivi del proprietario; DeviceId identifica l'attore e le sue
ricevute, PersonalGeneration è indipendente dagli appunti. Le tabelle personali server sono separate
ma nella stessa transazione del database privato. Ogni route è owner-only e l'upload riautorizza
anche dopo lettura/parse limitati, sotto il gate di revoca. Questi dati non entrano negli snapshot
delle pagine, negli export degli spazi o nelle autorizzazioni degli invitati.

Lo staging privato viene applicato soltanto dopo convalida completa, atomicamente. Errori,
cambiamenti o limiti non producono import parziali o avanzamenti di cursor. Bozze e issue proteggono
le head locali; i tre moduli e il loro stato vengono letti nella stessa transazione. Nessun lock
SQLite attraversa la rete. Prima di modali, backup, cronologia, associazione e chiusura, il
coordinatore annulla e attende il lavoro effettivo, senza forzare salvataggi di note.

### API, limiti e verifiche aperte

Le route owner dedicate coprono accesso, snapshot a chunk, changes, push, ricevute e history nelle
categorie accepted/legacy/recovery, come elencato nella tabella inglese. Il client attuale scarica
uno snapshot completo in staging: le primitive incrementali non equivalgono a un ciclo locale
incrementale. Limiti: snapshot 128 KiB UTF-8, operazione 1 MiB, push/messaggio 8 MiB e 8 operazioni,
pagine 64 voci, staging massimo 100.000 voci e 512 MiB serializzati. Anche contenuto decodificato e
trasferimento HTTP hanno limiti. Il superamento fallisce senza eliminare storico o troncare input;
scritture continue possono richiedere un retry del primo snapshot.

Le API locali espongono migrazione/revisione/conferma, vista coerente, freeze/ricevute, staging
Begin/Append/Commit/Abort, apply completo, issue, confronto e decisione esplicita, recovery a
keyset; i nomi esatti sono riportati sopra. I backup riconoscono schema e trigger v1/v2, conservano
code, ricevute e staging incompleti, escludono credenziali/configurazione. L'estrazione è inerte:
non associa né invia. Attivazione del recupero, retention, cancellazioni definitive, prova sui PC
reali, resa/DPI/tastiera/tecnologie assistive e distribuzione Linux restano gate distinti. La
replica non sostituisce backup indipendenti verificati.
