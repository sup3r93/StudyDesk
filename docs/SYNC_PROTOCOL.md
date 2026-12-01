# StudyDesk synchronization protocol

Status: first implementation milestone. This document describes the current single-owner,
multiple-device contract. Scoped sharing, attachments, CRDT text merging, and realtime collaboration
are not implemented by this milestone.

## Authority and local durability

The Windows client saves an edit and its outgoing operation locally before reporting it as saved.
The owner's server assigns entity versions and a monotonic workspace cursor when it accepts
operations. An HTTP response alone does not replace the client's durable local receipt processing.

Each client/server association has its own device identity and secret. The server authenticates
protected endpoints and authorizes operations. The installation has a stable `ServerId` and a
`Generation` identifying its current synchronization history. A client must preserve local drafts
when that generation no longer matches.

## HTTP endpoints

| Endpoint                                      | Access               | Purpose                                                      |
| --------------------------------------------- | -------------------- | ------------------------------------------------------------ |
| `GET /v1/server`                              | Public               | Minimal server and protocol information.                     |
| `GET /v1/access`                              | Owner authentication | Small authenticated server identity response.                |
| `GET /v1/snapshot/chunks?offset=0[&cursor=N]` | Owner authentication | Read a bounded snapshot, one chunk at a time.                |
| `POST /v1/sync/push`                          | Owner authentication | Submit up to 100 operations and receive individual receipts. |
| `GET /v1/devices`                             | Owner authentication | List device associations.                                    |
| `POST /v1/devices/{id}/revoke`                | Owner authentication | Revoke a device association.                                 |

The push endpoint limits the HTTP request to 16 MiB and page content to 2 MiB. These are limits, not
recommended batch sizes. Development HTTP exposure requires an explicit flag and is restricted to
loopback IP addresses. Production access requires validated TLS.

The former `GET /v1/snapshot` route is retired: authorized owners receive a small HTTP `410`
response directing them to the chunk endpoint. It must never materialize the complete snapshot.
Anonymous and non-owner calls still fail authentication or authorization.

## Snapshot chunks

A chunk contains `ServerId`, `Generation`, `Cursor`, `NextOffset` (nullable), `Spaces`, and `Pages`.
The server bounds each chunk to at most 64 spaces and one page. A client follows `NextOffset` until
it is null.

Before applying a downloaded snapshot, the client must verify that **every** chunk has the same
`ServerId`, `Generation`, and `Cursor`. It then applies the complete snapshot atomically. If the
server cursor changes during the download, HTTP `409` requires a restart of the snapshot download;
the client must not acknowledge or replace its local state with the partial result. Local drafts and
outgoing operations remain recoverable.

Large-workspace tests exercise approximately 38 MiB in the store and a 34,007,225-byte HTTP
snapshot. The largest HTTP chunk in that scenario was 2,000,628 bytes. These checks do not establish
unlimited capacity: the desktop caps each response at 32 MiB and an assembled snapshot at 256 MiB
and 100,000 entities.

## Push operations and receipts

An operation has an `OperationId`, kind, entity ID, expected entity version, and payload. The server
identifies a prior submission by `(DeviceId, OperationId)` and compares its payload digest.

| Receipt status | Meaning on first submission                   | Identical retry                                         |
| -------------- | --------------------------------------------- | ------------------------------------------------------- |
| `accepted`     | The operation was committed.                  | `duplicate`, referring to the original accepted result. |
| `conflict`     | Expected version did not match current state. | The original `conflict` receipt.                        |
| `invalid`      | The request or operation was invalid.         | The original `invalid` receipt.                         |
| `forbidden`    | Reserved for a scoped authorization failure.  | Preserve the original failure if issued.                |

This owner-only milestone rejects unauthorized requests with HTTP 401/403 before applying
operations; it does not currently emit per-operation `forbidden` receipts.

`duplicate` is a positive confirmation **only** when the original receipt was `accepted`. Reusing an
operation ID with different content returns `invalid`; it cannot change or replace the stored
receipt. The same operation ID may be used independently by different devices.

A generation mismatch returns HTTP `409`. It is not an acknowledgment of queued operations: the
client keeps its drafts and reconciles against the current server generation.

## Immutable outgoing operations and issue resolution

`GetPendingOperationsAsync` freezes selected outgoing operations for transmission. A later local
edit creates a separate outbox operation; it must not rewrite the ID, payload, or expected version
of an operation already selected for sending. Retries transmit the same operation content.

A failed operation remains a durable sync issue requiring an explicit decision. It must not silently
become `accepted`, and an issue affecting one entity does not prevent independent entities from
progressing.

`ResolveSyncIssueAsync` records an explicit choice within a local transaction. A new operation uses
the version of the current local server shadow as its expected server version. The server's
conditional update rejects an intervening remote edit rather than silently overwriting it. Choosing
`UseServer` retains the rejected local work through the recovery path rather than discarding it
without a recoverable copy. Resolution creates new work with a new operation ID when another server
submission is needed; it never alters the stored receipt of the failed operation.

## Native progress and sources extension

`PageDto.StudyDataJson` carries versioned native metadata outside `ContentJson`. The current
editable format contains study status, percentage, optional next-review date and last-reviewed
instant, plus up to 64 user-supplied references. A reference does not certify clinical accuracy or
official translation. The server does not fetch reference URLs or resolve their DNS names.

`StudyDataCodec` rejects unknown editable fields/versions, duplicate fields, invalid
status/percentage combinations and unsafe URL schemes. The object envelope is limited to 64 KiB of
UTF-8 at depth 12. The empty canonical state is `{}`. An unsupported envelope remains opaque during
ordinary local text edits and trash operations; metadata editing requires a supported format.
Invalid typed dates must remain visible for correction rather than being saved as a different date.

Body and metadata updates share one page version, local transaction, revision history and outgoing
operation stream. Concurrent device edits use the existing explicit conflict/recovery path, not an
automatic merge. The local metadata save rereads the body under the store gate. Native UI saves
serialize text and study drafts through the same save gate.

Servers advertise `page-study-data-v1` in `GET /v1/server` and `GET /v1/access`. Before freezing
outgoing work and before applying a snapshot, the desktop checks all retained local metadata
(including clean entities, unsent/sent operations and server shadows). Nonempty metadata blocks
synchronization to a server missing the extension, even if no operation is waiting. Local work and
receipts remain recoverable. Positive metadata receipts must prove retention of the submitted data;
a capable server must include the metadata field in every page snapshot.

A legacy page payload without the property preserves the server's existing metadata for upsert,
trash and restore. An explicit empty object clears supported metadata. Null values and duplicate
property aliases are invalid. A bounded opaque value identical to the existing server value is
retained using ordinal comparison under the normal version check; creating or changing metadata
still requires editable version one. The server adds its metadata column transactionally and
idempotently without resetting installation identity, generation, cursor, pages or existing
receipts. Replay uses the original operation payload digest; migration never rewrites historical
receipts.

**Sharing gate:** this extension currently serves owner devices only. Progress is owner-private.
Before reader/editor sharing is enabled, implement private projection or separate storage across
snapshots, positive receipts, conflicts, revisions and history downloads. Filtering only the visible
page or the snapshot is insufficient.

## Item categories and folder hierarchy

`PageDto.ItemKind` is serialized as exactly `itemKind`. Known writable values are `note`, `page`,
`procedure`, `diagram` and `folder`; a legacy omitted property means `note` on a new record and
preserves the existing kind on an existing server record. A kind cannot be converted after creation.
The server adds `item_kind` transactionally with the legacy `note` default. Nulls, wrong JSON types,
duplicate or case-alias fields, unknown writes and conversions are rejected. Well-formed future
kinds can be retained opaquely but cannot be edited by this client.

Folders have the canonical empty document and empty study metadata. They are containers, not
editable notes. New or moved children require an active folder in the same space; an unchanged
legacy page-parent relationship remains readable and editable without fabricating a conversion.
Cycles, cross-space parents, restoration below a trashed ancestor and trashing a folder with active
descendants are rejected independently by client and server.

A server advertises `page-item-kind-v1`. Before freezing work and before importing even a clean
snapshot, the client examines entities, outgoing/sent work and server shadows. Any retained non-note
or unsupported category blocks an incompatible server. Capable snapshots must include the exact raw
field; positive categorized receipts must retain it. Clean imports, dirty snapshots and explicit
use-server conflict choices cannot convert an existing local category. These checks occur inside the
local transaction before acknowledgments or server-shadow changes are committed.

## Personal tools are not page synchronization

The separate `personal-study.sqlite3` stores TO-DO, calendar and examination records offline. They
never enter `PageDto`, page snapshots, space exports or sharing. A separate owner-only
`personal-owner-sync-v1` protocol is implemented in the local draft with explicit personal consent,
independent archive/generation identity and whole-record conflict decisions. The server gate is
`STUDYDESK_SERVER_PERSONAL_SYNC_ENABLED=false` by default. See the bilingual
[personal protocol and operating limits](PERSONAL_SYNC_DESIGN.md). Snapshot format 1 remains
unchanged; local database schema 2 is an explicit migration with compatible backup support and
legacy-write fences. Retention, hard deletion and activation of extracted backups are not added.

## What convergence does not guarantee

The current milestone synchronizes versioned entities through the server. It does not provide
simultaneous CRDT editing or realtime collaboration. Future text convergence must remain separate
from authorization, durable receipts, deletion rules, and draft recovery. A merged text state can
still require human review.

## Italiano — riepilogo operativo

Il client salva prima in locale. `accepted` conferma una modifica registrata dal server; `duplicate`
è una conferma positiva solo se la prima ricevuta era `accepted`. I retry di `conflict`, `invalid` e
`forbidden` conservano il loro esito iniziale. La chiave della ricevuta comprende dispositivo e ID
dell'operazione; riusare lo stesso ID con contenuto diverso è `invalid`.

Le operazioni selezionate per l'invio restano immutabili. Le modifiche successive entrano in una
nuova voce della coda. Un errore di sincronizzazione rimane visibile e durevole finché l'utente non
sceglie come risolverlo; nel frattempo le altre entità possono continuare a sincronizzarsi. In caso
di `409` per generation o cursor, il client conserva bozze e operazioni locali e riparte dal
recupero dello stato server, senza applicare snapshot parziali.

### Avanzamento e Fonti — estensione nativa

I nuovi dati restano separati dal documento editor e usano la stessa versione della pagina. Il
server annuncia `page-study-data-v1`; il desktop controlla la compatibilità prima della coda e prima
di applicare uno snapshot. Un server precedente non può cancellare metadati locali ignorandoli,
anche quando non ci sono modifiche da inviare. Testo, bozze e coda restano recuperabili.

Le operazioni dei client precedenti prive della proprietà conservano i metadati già presenti sul
server; un oggetto vuoto esplicito rappresenta invece la cancellazione. La migrazione aggiunge la
colonna senza azzerare il database o riscrivere le vecchie ricevute. I metadati futuri restano
opachi nei normali salvataggi locali, mentre la loro modifica è disabilitata. Le fonti sono
riferimenti inseriti dall'utilizzatore: non vengono recuperate automaticamente né dichiarate
clinicamente verificate. L'Avanzamento è privato del proprietario; condivisione bloccata finché
tutti i percorsi (snapshot, ricevute, conflitti e cronologia) non proteggono tale separazione.

### Tipi di elemento, cartelle e strumenti personali

`itemKind` distingue appunto, pagina, procedura, schema e cartella senza convertire le identità già
esistenti. Le cartelle hanno corpo vuoto e non aprono un editor. I nuovi figli richiedono una
cartella attiva nello stesso spazio; le relazioni precedenti già presenti vengono conservate. Client
e server rifiutano cicli, spostamenti fra spazi non validi, ripristino sotto antenati nel cestino e
cestinamento di cartelle con discendenti attivi.

`page-item-kind-v1` protegge anche archivi puliti senza operazioni da inviare. Snapshot, ricevute e
risoluzione dei conflitti non possono trasformare una cartella in un appunto. Campi nulli, alias,
duplicati e tipi non supportati in scrittura sono rifiutati; le categorie future leggibili restano
opache e non modificabili.

TO-DO, calendario e libretto restano personali in un database offline separato. Non entrano nelle
pagine, negli snapshot delle pagine o negli spazi condivisi. La bozza implementa il protocollo
owner-only `personal-owner-sync-v1`, con consenso personale esplicito e identità indipendenti di
archivio/generation; il gate server resta spento per default. Vedi il
[contratto personale bilingue](PERSONAL_SYNC_DESIGN.md). Il formato JSON resta 1; lo schema database
2 richiede migrazione esplicita, backup compatibile e blocco dei vecchi writer. Nessuna retention,
cancellazione definitiva o attivazione dei backup estratti viene introdotta.
