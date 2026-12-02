# Roadmap

Unchecked items are not implemented. Repository preparation does not imply a working application.

## Repository foundation

- [x] Separate `desktop/` and `server/` boundaries.
- [x] English and Italian root READMEs and explicit AI disclosure.
- [x] Architecture, coding standards, contribution and security guidance.
- [x] Pinned formatter, CI definitions, Dependabot configuration and ruleset definitions.
- [x] Confirm effective GitHub branch/security settings after bootstrap checks pass.

## Windows application

- [x] Save local spaces and notes immediately offline in SQLite, with durable outgoing operations.
- [x] Persist the Italian/English interface preference without translating user content.
- [x] Store study progress and references separately from the editor body, preserving both on
      updates.
- [ ] Qualify the revised visual design and the complete Progress/Sources native UI walkthrough.
- [x] Implement and test offline note search over actual document text and source references.
- [ ] Qualify the new library/search navigation visually and with the keyboard.
- [x] Add persisted dark/light/system appearance and real offline Home statistics.
- [x] Add the tested four-panel editor ribbon, table/find commands and blank study templates.
- [x] Persist basic paper format/orientation/margins and manual breaks; keep zoom presentation-only.
- [ ] Qualify the new themes, ribbon, pagination and complete Home navigation in the real window.
- [ ] Complete attachments/media and their dedicated views.
- [x] Add bounded editable guided diagrams, question/answer blocks and internal note links.
- [ ] Complete free drawing/charts, formulas, advanced cross-references and other study blocks.
- [ ] Complete advanced page objects and columns with accessible reading order.
- [ ] Complete print settings and verify multi-page tables/media at representative display scaling.
- [x] Add reviewed Markdown and standalone HTML exports with explicit fidelity/privacy choices.
- [x] Connect bounded DOCX exchange to the same native review/new-file flow, with explicit fallback
      warnings.
- [x] Protect text saves with atomic loaded-baseline comparison and durable draft copies before
      reload.
- [x] Close the recovery serializer memory-bound finding with segmented output and follow-up audit.
- [x] Add the optional responsive document outline in editing and reading modes.
- [ ] Qualify outline focus/scroll, keyboard, scaling and printed exclusion in the real editor.
- [ ] Implement a complete native import/export format and verified PDF/DOCX exports.
- [x] Connect verified backup creation, verification and inert extraction to native UI.
- [ ] Qualify the real backup dialogs and implement safe recovery activation separately.
- [x] Add bounded read-only consultation of local note revisions, without touching the open draft.
- [ ] Qualify the real history dialog and implement restoration/retention separately.
- [ ] Add optional Windows Hello with recovery.
- [ ] Implement the remaining academic and clinical tools with verified, licensed source material.

## Library, graph and personal study tools

- [x] Replace the space selector with a real space/folder/subfolder/item tree and contextual
      creation.
- [x] Keep folders as noneditable containers and preserve existing item identities and hierarchy.
- [x] Add internal note links and an offline global/per-space graph with zoom, search and node
      opening.
- [x] Add a personal TO-DO list with priorities, due dates and completion.
- [x] Add a personal calendar for deadlines, study sessions and examinations.
- [x] Add an examination record with grades, credits and a correctly weighted average.
- [x] Keep personal study tools local/offline and outside shared-space data by default.

## Libreria, grafo e strumenti personali

- [x] Albero di spazi/cartelle/sottocartelle/elementi con creazione contestuale.
- [x] Cartelle come contenitori senza testo modificabile, preservando identità e gerarchie.
- [x] Collegamenti interni e grafo offline globale/per spazio con ricerca, zoom e apertura dei nodi.
- [x] TO-DO personale con priorità, scadenze e completamento.
- [x] Calendario personale per scadenze, sessioni di studio ed esami.
- [x] Libretto degli esami con voti, CFU e media ponderata corretta.
- [x] Strumenti personali offline e separati dai dati degli spazi condivisi per impostazione
      iniziale.

- [x] Implement a separate tested personal archive with reversible trash and local revisions.
- [x] Connect all three personal tools to native navigation with local-only status and guarded
      writes.
- [x] Implement opt-in private owner-device synchronization with immutable operations, bounded
      staging, explicit whole-record decisions and compatible schema-two backups in the local draft.
- [ ] Visually qualify personal forms and validate pairing on the owner's real
      desktop/laptop/server.

## Data server and synchronization

- [x] Generate runtime tokens, protect device credentials, and support owner-device revocation.
- [x] Persist retryable operations, original receipts, conditional versions and bounded snapshots.
- [x] Preserve progress/references across legacy migration, retries, conflicts and restarts.
- [x] Stop synchronization to older servers before nonempty local study metadata can be lost.
- [ ] Integrate real-time text collaboration and offline reconciliation.
- [ ] Enforce owner/editor/reader capabilities on all transport paths before scoped sharing.
- [ ] Protect owner-private progress in snapshots, receipts, conflicts and every history path before
      sharing.
- [ ] Implement resumable attachments, selective/full-space downloads and synchronization-center UI.
- [ ] Implement 30-day trash, 90-day version history and tested recovery/retention UI.

## Distribution and transition

- [x] Implement and test a real launcher and structured development staging/validation.
- [x] Implement real updater/uninstaller executables and validate the four-file root preview layout.
- [ ] Package and test the Windows installer and self-hosted server.
- [ ] Verify secure upgrades and recovery of keys and unsynchronized work.
- [ ] Migrate and compare authorized Studiario data.
- [ ] Prove restore, then retire the previous application and its scoped resources.

No deployment to the existing VPS is authorized by this repository bootstrap. AI functionality and
automated off-VPS backups are outside the agreed application scope.

## Italiano — stato delle attività

Le voci selezionate rappresentano funzioni implementate e provate, non una versione pubblicata. Sono
verificati salvataggio offline, preferenza di lingua, operazioni durevoli e sincronizzazione di
Avanzamento/Fonti, comprese compatibilità precedente e conservazione delle bozze. La nuova
interfaccia, i temi e il percorso completo dei moduli restano in verifica; Home reale, ribbon,
formattazione/tabelle, modelli vuoti, layout base e pacchetto ordinato di sviluppo sono implementati
e provati senza GUI. Indice titoli e scambio Markdown/HTML sono implementati; focus/stampa reali e
la fedeltà PDF/DOCX restano da qualificare; DOCX è collegato al flusso nativo. Il backup dispone ora
di Crea/Verifica/Estrai, con recupero ancora inerte e attivazione separata. Updater/disinstallatore
e producer firmato sono implementati in bozza e in qualificazione; installer finale e prove reali
restano aperti. Il motore di ricerca è provato e collegato alla libreria, mentre il suo controllo
visivo rimane aperto. Condivisione, collaborazione, allegati, strumenti clinici, esportazioni
complete, recupero/retention e installer non sono dichiarati conclusi. Nessuna migrazione o
rimozione dei servizi esistenti.

La cronologia locale ora dispone di consultazione paginata e anteprima limitata in sola lettura, con
protezione della bozza aperta. Test e audit non sostituiscono la verifica della finestra reale;
ripristino, retention e migrazione restano aperti. La sincronizzazione personale facoltativa è
implementata in bozza e verificata con archivi sintetici; collaudo visivo e collegamento dei PC
reali restano aperti. Il piano bilingue di [accettazione della migrazione](MIGRATION_READINESS.md)
richiede confronto, recupero provato e decisione esplicita del proprietario prima di dismettere
Studiario.
