# StudyDesk offline backup engine

## English

This Windows-only engine creates a private, **unencrypted** archive, verifies it, and extracts inert
recovery data into a new explicit directory. The desktop connects this engine through a worker
service and its Create/Verify/Extract Backup dialog; the engine itself has no UI or command-line
entry point. It does not activate a restored profile, modify desktop configuration, load a device
token, associate a server or send an outbox.

### APIs and honest coverage

- `BackupPlan.Create(sourceDirectory, archivePath, drafts: null, cancellationToken)` previews a
  private quiescent source and an absent output physically outside it. `ApplyAsync` publishes only a
  new archive.
- `BackupDraftCapture.FromJson` accepts exact bounded UTF-8 data shaped as
  `{ "formatVersion": 1, "drafts": [ ... ] }`. The caller must collect the actual live drafts.
  Omission produces `PersistedDataOnly`; supplied drafts produce `CapturedDraftsIncluded`. Neither
  result claims the current UI has collected every in-memory edit.
- `BackupArchive.Verify` checks all actual bytes, ZIP CRC, manifest SHA-256, and closed SQLite
  snapshot copies using private owned scratch files.
- `RecoveryExtractionPlan.Create(archivePath, newDirectory).ApplyAsync()` publishes only verified
  inert files. `ActivationAvailable` is always false.

A published result with `Uncertain=true` means publication occurred but post-publication privacy,
identity, byte or cleanup checks did not complete successfully. The published output is retained.
Results also expose `RetainedStagingDirectory` when owned staging could not be safely removed.
Before publication, failures and cancellation remove only unchanged newly owned files by verified
handle; if safe cleanup cannot be established, `BackupException.RetainedStagingDirectory` identifies
the private staging retained for inspection. No production cleanup is recursive.

### Content and consistency

The archive preserves the workspace database, its revisions, outbox, immutable in-flight operations,
issues, server shadows and synchronization provenance, plus the separate personal database when
present. An absent personal database is recorded and is never initialized. Exact recognized
`recovery/*.json` files and explicitly supplied drafts are included. Recovery recognizes version-one
conflict envelopes and editor-draft envelopes (`format`, `formatVersion`, canonical UTC
`capturedAtUtc`, and opaque `draft` object); their original bytes are preserved without activating
or interpreting the editor draft. Unexpected, changed, linked or oversized recovery entries fail the
operation rather than being skipped. Opaque supported data payloads are copied without a lossy DTO
conversion.

Only fixed known data files are read. Browser cache, `editor-startup.json`, `.env`, association
files, DPAPI credentials and arbitrary configuration are excluded. User-authored content and
personal data remain present in plaintext; SHA-256 and CRC provide integrity checks, **not
authenticity or encryption**. Source, staging, input archive and output storage must be ordinary
private Windows paths. Each owner must be the current user, SYSTEM or local administrators, with a
present, non-null, canonical DACL that grants no sensitive access to unrelated users. Existing
source permissions are checked without modification.

Source SQLite connections use `ReadOnly`, never `ReadWriteCreate` or store initialization. Snapshot
destinations are newly owned files. SQLite Backup API produces a coherent snapshot **per database**;
the pair is not a shared atomic transaction. Capture windows and `consistencyMode="per-database"`
are explicit. Sources must be quiescent; a surviving external writer can prevent admission, and
detected main/WAL or recovery changes invalidate the plan. The engine does not claim atomic
protection against a hostile process running as the same owner.

Read-only WAL access can create an empty WAL or change SHM read marks. These transient cache files
are not archived; ordinary/private/single-link checks still apply. Main database bytes and nonempty
WAL/journal data remain strictly checked. See
[SQLite WAL read-only rules](https://www.sqlite.org/wal.html#read_only_databases). The synchronous
`SqliteConnection.BackupDatabase` call cannot be interrupted with a cancellation token; cancellation
is checked at boundaries before and after native work and before publication.

### Version-one format and limits

The archive is ZIP32, single-disk, **STORED-only**. DEFLATE, encryption, ZIP64 including unnecessary
extra field `0x0001`, links, aliases, traversal, alternate streams and unaccounted local data are
rejected by the shared bounded reader and backup path policy.

| Limit                                        | Version one |
| -------------------------------------------- | ----------: |
| Each SQLite snapshot                         |       1 GiB |
| All uncompressed payloads including manifest |       3 GiB |
| ZIP entries including manifest               |      10,004 |
| Manifest                                     |       4 MiB |
| Each recovery JSON                           |       4 MiB |
| Captured draft envelope                      |      64 MiB |

Limits fail explicitly without truncation. The exact versioned manifest records database presence,
recognized schemas, independent capture windows, draft coverage, historical server/generation/cursor
and canonical paths with actual lengths and SHA-256. Device identity is absent because the current
local database does not store it; the engine does not decrypt credentials to infer it.

Extraction uses `snapshots/workspace.snapshot.sqlite3` and optional
`snapshots/personal.snapshot.sqlite3`, recovery/draft files and the manifest. There are no live
`workspace.sqlite3` or `personal-study.sqlite3` names at the destination root. Existing
destinations, including empty directories, are rejected. Before directory publication, all payload
bytes are verified; exact supported table/column schemas and known SQL definitions are checked
before SQLite integrity and foreign-key evaluation. Workspace legacy schema has no invented
application marker; personal schema requires application ID `1398034481` and version `1`. Future
schemas and unexpected executable schema objects fail closed, without initializing or downgrading
the source.

## Italiano

Questo motore, solo Windows, crea un archivio privato **in chiaro**, lo verifica ed estrae dati di
recupero inerti in una nuova directory esplicita. Il desktop lo collega tramite un servizio worker e
il dialogo Backup con Crea/Verifica/Estrai; il motore resta privo di UI o CLI autonoma. Non attiva
profili ripristinati, non modifica la configurazione, non carica token dispositivo, non associa
server e non invia la coda.

### API e copertura dichiarata

- `BackupPlan.Create(sourceDirectory, archivePath, drafts: null, cancellationToken)` prepara la
  verifica di una sorgente privata e quiescente e di un output inesistente, fisicamente fuori dalla
  sorgente. `ApplyAsync` pubblica soltanto un nuovo archivio.
- `BackupDraftCapture.FromJson` accetta byte UTF-8 limitati con struttura
  `{ "formatVersion": 1, "drafts": [ ... ] }`. Il chiamante deve raccogliere le bozze effettive.
  Senza bozze il risultato è `PersistedDataOnly`; con bozze fornite è `CapturedDraftsIncluded`.
  Nessuno dei due stati promette che la UI abbia raccolto tutte le modifiche in memoria.
- `BackupArchive.Verify` controlla byte effettivi, CRC ZIP, SHA-256 del manifest e copie SQLite
  chiuse mediante file temporanei privati e posseduti.
- `RecoveryExtractionPlan.Create(archivePath, newDirectory).ApplyAsync()` pubblica soltanto file
  inerti verificati. `ActivationAvailable` è sempre false.

Un risultato pubblicato con `Uncertain=true` indica che la pubblicazione è avvenuta ma i controlli
successivi su privacy, identità, byte o pulizia non sono terminati correttamente. L'output
pubblicato viene conservato. I risultati espongono anche RetainedStagingDirectory quando lo staging
posseduto non è rimovibile in sicurezza. Prima della pubblicazione, errori e cancellazione rimuovono
soltanto nuovi file posseduti e invariati mediante handle verificato; se la pulizia sicura non è
dimostrabile, `BackupException.RetainedStagingDirectory` indica lo staging privato conservato. La
pulizia di produzione non è ricorsiva.

### Contenuti e consistenza

L'archivio conserva il database workspace con revisioni, outbox, operazioni immutabili in volo,
problemi, shadow server e provenienza sync, oltre al database personale separato quando presente.
L'assenza del personale è dichiarata e non ne provoca l'inizializzazione. Sono inclusi gli esatti
`recovery/*.json` riconosciuti e le bozze fornite esplicitamente. Sono riconosciuti gli envelope di
conflitto e di bozza editor versione uno (`format`, `formatVersion`, `capturedAtUtc` UTC canonico e
oggetto `draft` opaco); i byte originali vengono conservati senza attivare o interpretare la bozza
editor. Recuperi inattesi, modificati, collegati o troppo grandi fanno fallire l'operazione: non
vengono saltati. I payload opachi supportati vengono copiati senza conversioni DTO che possano
perdere dati.

Vengono letti soltanto file dati noti. Browser cache, `editor-startup.json`, `.env`, associazioni,
credenziali DPAPI e configurazioni arbitrarie sono esclusi. I contenuti scritti dall'utente e i dati
personali restano in chiaro; SHA-256 e CRC controllano l'integrità, **non autenticità o cifratura**.
Sorgente, staging, archivio selezionato e output devono usare percorsi Windows ordinari e privati.
Il proprietario deve essere utente corrente, SYSTEM o amministratori locali; la DACL deve essere
presente, non nulla e canonica, senza accessi sensibili concessi a utenti estranei. I permessi
esistenti delle sorgenti vengono controllati senza modificarli.

Le connessioni SQLite sorgenti usano `ReadOnly`, mai `ReadWriteCreate` o l'inizializzazione degli
store. Le destinazioni degli snapshot sono nuovi file posseduti. SQLite Backup API produce uno
snapshot coerente **per database**; la coppia non è una transazione atomica comune. Finestre di
cattura e `consistencyMode="per-database"` sono espliciti. Le sorgenti devono essere quiescenti; un
writer esterno superstite può bloccare l'accesso e modifiche rilevate a main/WAL o recuperi
invalidano il piano. Non viene promessa protezione atomica contro un processo ostile dello stesso
proprietario.

La lettura WAL può creare un WAL vuoto o modificare i segnalibri SHM. Queste cache transitorie non
vengono archiviate; restano obbligatori i controlli ordinary/private/single-link. Database
principale e WAL/journal non vuoti restano verificati rigorosamente. Si vedano le
[regole SQLite per WAL in sola lettura](https://www.sqlite.org/wal.html#read_only_databases). La
chiamata sincrona `SqliteConnection.BackupDatabase` non è interrompibile con cancellation token: la
cancellazione viene verificata prima e dopo il lavoro nativo e prima della pubblicazione.

### Formato e limiti della versione uno

Il formato è ZIP32, su singolo disco, **solo STORED**. DEFLATE, cifratura, ZIP64 anche con extra
`0x0001` superfluo, link, alias, traversal, stream alternativi e dati locali non contabilizzati sono
rifiutati dal lettore condiviso e dalla policy dei percorsi backup.

| Limite                                  | Versione uno |
| --------------------------------------- | -----------: |
| Singolo snapshot SQLite                 |        1 GiB |
| Payload non compressi, manifest incluso |        3 GiB |
| Entry ZIP, manifest incluso             |       10.004 |
| Manifest                                |        4 MiB |
| Singolo JSON di recupero                |        4 MiB |
| Envelope delle bozze raccolte           |       64 MiB |

Il superamento genera un errore senza troncamento. Il manifest esatto e versionato dichiara presenza
dei database, schemi riconosciuti, finestre indipendenti, copertura bozze, server/generation/cursor
storici e percorsi canonici con lunghezze effettive e SHA-256. L'identità dispositivo è assente
perché non è presente nel database locale attuale; nessuna credenziale viene decriptata per
ricavarla.

L'estrazione usa `snapshots/workspace.snapshot.sqlite3` e l'eventuale
`snapshots/personal.snapshot.sqlite3`, recuperi/bozze e manifest. Alla radice non compaiono nomi
live `workspace.sqlite3` o `personal-study.sqlite3`. Destinazioni esistenti, anche vuote, sono
rifiutate. Prima della pubblicazione si verificano tutti i byte; schemi supportati esatti di
tabelle/colonne e definizioni SQL note vengono controllati prima della valutazione di integrità e
foreign key SQLite. Al workspace legacy non vengono attribuiti marker inventati; il personale
richiede application ID `1398034481` e versione `1`. Schemi futuri e oggetti schema eseguibili
inattesi sono rifiutati senza inizializzare o retrocedere la sorgente.
