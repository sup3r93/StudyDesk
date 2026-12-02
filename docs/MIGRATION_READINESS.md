# Migration readiness / Preparazione della migrazione

## English

This is an acceptance plan, not an importer or a completed transition. No source inventory has yet
been measured for this increment. Studiario and the VPS remain unchanged. Current backup extraction
produces inert files; it does not activate a recovered profile. Readable Markdown/HTML/DOCX exports
are not complete native backups.

1. **Inventory and mapping.** Record actual source spaces, folder hierarchy, document categories,
   identifiers, references, private progress, attachments and links. Define a destination and a
   reversible conversion rule for each supported field/type. Record unsupported data explicitly;
   never silently discard it. Obtain counts and sizes from the actual authorized source.
2. **Isolated import.** Use a separate destination outside the active workspace, retaining originals
   and stable identifier mappings. Do not copy server credentials or activate an association/outbox.
   A failed or unsupported item must appear in the report and prevent a claim of completeness.
3. **Comparison.** Compare hierarchy, content, references, progress, files and internal links.
   Classify each result as identical, transformed, missing or unverified; compare attachment hashes
   and open representative converted items offline. A readable document alone does not establish
   preservation of drafts, revisions or native recovery behavior.
4. **Recovery and multiple clients.** Preserve untouched source and pre-import destination copies.
   Test extraction in isolation and separately qualify safe activation and key/association handling.
   Select the authoritative device state explicitly. An older client must not replay stale queued
   operations or overwrite the validated result after reconnecting.
5. **Rollback and owner acceptance.** Define how to return to the previous state, including edits
   made during comparison. Present the report, remaining differences and recovery evidence to the
   owner. Retirement requires the owner's explicit acceptance of the verified transition; technical
   import completion alone does not authorize deletion of Studiario or its resources.

The future importer must publish machine-readable comparison results without note bodies, private
source notes, tokens or personal paths in public diagnostics. Test fixtures use synthetic data.
Retention cleanup and source removal remain separate from import and recovery qualification.

## Italiano

Questo è un piano di accettazione, non un importer né una transizione completata. In questa fase non
è stato misurato alcun inventario della sorgente. Studiario e VPS restano invariati. L'attuale
estrazione dei backup produce file inerti e non attiva profili recuperati. Gli export leggibili
Markdown/HTML/DOCX non sono backup nativi completi.

1. **Censimento e mapping.** Rilevare spazi, gerarchia delle cartelle, categorie, identificatori,
   Fonti, Avanzamento privato, allegati e collegamenti effettivamente presenti. Definire
   destinazione e conversione reversibile per ogni campo/tipo supportato. Dichiarare i dati non
   supportati senza eliminarli silenziosamente; conteggi e dimensioni provengono dalla sorgente
   autorizzata reale.
2. **Import isolato.** Usare una destinazione separata dal workspace attivo, mantenendo originali e
   mapping stabile degli identificatori. Non copiare credenziali server né attivare associazioni o
   code. Ogni errore o dato non supportato deve comparire nel report e impedire di dichiarare
   completa la migrazione.
3. **Confronto.** Verificare gerarchia, contenuti, Fonti, Avanzamento, file e collegamenti interni.
   Distinguere risultati identici, trasformati, mancanti e non verificati; confrontare gli hash
   degli allegati e aprire campioni convertiti offline. Un documento leggibile non dimostra che
   bozze, revisioni e comportamento di recupero nativo siano conservati.
4. **Recupero e più client.** Conservare copie intatte della sorgente e della destinazione
   precedente all'import. Provare l'estrazione isolata e qualificare separatamente attivazione e
   gestione di chiavi/associazioni. Scegliere esplicitamente lo stato autorevole; un vecchio client
   non deve reinviare operazioni superate o sovrascrivere il risultato verificato quando si
   riconnette.
5. **Rollback e accettazione.** Definire il ritorno allo stato precedente, comprese le modifiche
   prodotte durante i confronti. Presentare al proprietario report, differenze residue e prove di
   recupero. La dismissione richiede la sua accettazione esplicita della transizione verificata: il
   solo completamento tecnico dell'import non autorizza la rimozione di Studiario o delle risorse.

Il futuro importer deve produrre confronti strutturati senza contenuti degli appunti, note private
alle fonti, token o percorsi personali nelle diagnostiche pubbliche. Le prove usano dati sintetici.
Pulizia per retention ed eliminazione della sorgente restano separate da import e recupero.
