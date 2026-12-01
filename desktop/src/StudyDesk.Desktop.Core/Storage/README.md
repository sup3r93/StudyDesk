# Local note revisions / Revisioni locali degli appunti

## English

`SqliteLocalWorkspaceStore` retains complete local entity revisions independently of the latest
outgoing operation. The new history APIs only read this existing archive; they do not restore,
prune, migrate, initialize missing storage or create synchronization work.

- `GetPageRevisionsAsync(Guid pageId, long? beforeVersion = null, int limit = 50, CancellationToken cancellationToken = default)`
  returns `Task<PageRevisionPage>`. The immutable `Items` collection contains
  `PageRevisionSummary(Version, RecordedAtUtc)` newest first. Limits are 1–100. `NextBeforeVersion`
  is an exclusive cursor, present only when older records remain. An absent cursor includes the
  complete Int64 range, including `long.MaxValue`. Summary queries do not load document payloads or
  scan all revisions into memory.
- `GetPageRevisionAsync(Guid pageId, long version, CancellationToken cancellationToken = default)`
  returns `Task<PageRevisionDetail?>`. The result contains its `Revision`, a preview `Page` DTO and
  exact `PayloadJson`. SQLite type/physical byte length is checked before fetching the payload. The
  logical JSON limit remains 16 MiB of UTF-8 text; UTF-16 storage has a conservative physical limit
  of 32 MiB. Strict database-encoding-aware decoding and envelope/identity/version checks reject
  malformed or ambiguous data with a content-free error. Unknown envelope fields and supported
  opaque future metadata/categories remain in the original payload without normalization.

The entity must be a page rather than a space. Missing database/page/revision yields no records;
invalid arguments and unreadable/corrupt storage remain errors. Optional legacy metadata/category
fields receive their documented default only when absent, not when malformed or null. Each query
uses a separate deferred read transaction: paging is not a globally frozen history snapshot. SQLite
may maintain transient WAL read marks/sidecars; no persistent SQL mutation is requested and
`immutable=1` is deliberately not used because it could ignore live WAL content.

Versions identify local revisions, not authors or authoritative server versions. A recording time is
the local store's UTC instant, including when a server state was imported; it is not proof of the
original edit time. Metadata-only changes, moves and trash transitions can also produce revisions.
There is no automatic 90-day pruning in the current draft.

The native viewer keeps the current unsaved draft separate. Its selectable text preview uses the
strict Markdown exporter, without interpreting markup or opening links. Preview text omits image
data and is limited to 128 KiB with explicit warnings. A valid stored body can exceed the exporter's
1 MiB limit (the store permits 2 MiB); an unavailable preview does not delete or rewrite that
revision. Sources and private progress remain in the original revision but are excluded from the
preview. No restore/apply command or export from history is provided by this increment.

## Italiano

`SqliteLocalWorkspaceStore` conserva revisioni locali complete, separate dall'ultima operazione in
uscita. Le nuove API leggono soltanto l'archivio esistente: non ripristinano, eliminano per
retention, migrano, inizializzano archivi assenti o producono sincronizzazioni.

`GetPageRevisionsAsync` restituisce una pagina immutabile di versione/data UTC, in ordine
decrescente, senza leggere i contenuti. Il limite accettato è 1–100, predefinito 50; il cursore
`NextBeforeVersion` è esclusivo e compare solo se restano revisioni precedenti. Senza cursore è
incluso anche `long.MaxValue`. `GetPageRevisionAsync` legge una sola versione e restituisce
riepilogo, DTO per anteprima e JSON originale. Tipo e lunghezza dei byte SQLite sono verificati
prima della lettura. Il limite logico resta 16 MiB di testo UTF-8; lo storage UTF-16 ha un tetto
fisico conservativo di 32 MiB. Decoder rigoroso secondo la codifica del database, envelope, identità
e versione impediscono di reinterpretare dati malformati o ambigui. I campi futuri e i
metadati/categorie opachi supportati restano nel payload originale senza normalizzazione.

L'identità deve appartenere a una pagina, non a uno spazio. Database/pagina/revisione assenti non
producono risultati; argomenti invalidi e archivi illeggibili/corrotti producono errori. I default
legacy valgono solo per proprietà assenti, non nulle o malformate. Ogni richiesta usa una propria
transazione di lettura: le pagine non costituiscono uno snapshot storico globale. SQLite può gestire
read mark o sidecar WAL transitori; non si richiedono scritture SQL persistenti e non si usa
`immutable=1`, che potrebbe ignorare il WAL.

Le versioni sono locali e non identificano autori o revisioni autorevoli del server. La data UTC è
quella della registrazione locale, anche per import da server, non una prova dell'istante della
modifica originale. Metadati, spostamenti e cestino possono creare revisioni. La pulizia automatica
a 90 giorni non è implementata.

Il visualizzatore tiene separata la bozza non salvata. L'anteprima testuale selezionabile usa il
parser Markdown rigoroso senza eseguire markup o aprire collegamenti. Omette i dati immagine e
limita il testo a 128 KiB, con avvisi espliciti. Una revisione valida può superare il limite di 1
MiB dell'exporter (lo store accetta 2 MiB): anteprima non disponibile non significa contenuto
cancellato o riscritto. Fonti e Avanzamento privato restano nella revisione ma non nell'anteprima.
Questa fase non offre comandi di ripristino/applicazione né esportazione dalla cronologia.

SQLite stores TEXT in the database encoding; a BLOB cast is not necessarily UTF-8. The shared
`SqliteTextEncoding` policy reads the actual UTF-8/UTF-16le/UTF-16be choice, bounds physical bytes
before fetching and verifies the original logical UTF-8 quota after strict decoding. Fixed ASCII
GUID/timestamp widths are encoding-aware. It does not convert a database or strip BOMs. See the
[official SQLite CAST rules](https://sqlite.org/lang_expr.html#castexpr) and
[encoding pragma](https://sqlite.org/pragma.html#pragma_encoding).

Il BLOB di un campo TEXT usa la codifica del database, non necessariamente UTF-8. La policy
condivisa riconosce UTF-8/UTF-16le/UTF-16be, limita i byte fisici prima della lettura e verifica la
quota logica UTF-8 dopo il decoder rigoroso. Anche GUID e timestamp ASCII hanno larghezze fisiche
coerenti con l'encoding. Nessun database viene convertito e nessun BOM viene rimosso; le regole
ufficiali SQLite sono collegate sopra.
