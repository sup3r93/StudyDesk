# StudyDesk release package tool

## English

This Windows x64 .NET 10 CLI creates an offline application-update ZIP from an approved, quiescent
**final** StudyDesk package. It uses the BCL and the existing installation and maintenance
validators. It never installs software or executes packaged binaries.

Pass exactly
`--source ABSOLUTE_DIRECTORY --approved-manifest-sha256 HEX64 --output ABSOLUTE_NEW_ZIP`, optionally
followed by `--public-key-output ABSOLUTE_NEW_PEM`. All output parents must already exist, be
ordinary local directories and lie physically outside the source tree. Existing paths are never
overwritten. Device, UNC, redirected and ambiguous file paths are rejected. The resulting target
version is the source manifest's active version; there is no version relabel option.

Supply the private RSA PEM filename only through the **process** environment variable
`STUDYDESK_RELEASE_SIGNING_KEY_FILE`. The tool does not load a dotenv file, accept a key on the
command line, generate production keys or print the private filename/PEM. The private file must lie
physically outside the source tree, be ordinary, single-link and at most 64 KiB, with ordinary
ancestors, the current user as owner and a protected DACL granting access only to that user. RSA
keys must be 3072–8192 bits. One unencrypted PKCS#8 or PKCS#1 private PEM block is accepted.
Encrypted keys require a separate approved signing design.

The approval digest must be provided independently for the exact bytes of
`runtime/state/install-manifest.json`. Obtain it from your approved build process. The tool checks
it and validates every source file before obtaining the key path. This digest expresses build
approval; it does not establish the authenticity of a producer running in an untrusted environment.
Likewise, recipients must obtain the public key and complete SPKI SHA-256 fingerprint through an
independent trusted channel.

The ZIP contains only `update-manifest.json`, `update-manifest.sig` and regular
`app/<application-relative-path>` entries. The version-one manifest contains exactly
`formatVersion`, `applicationId`, `bundleId`, `targetVersion`, `dataCompatibilityVersion` and
`files` with `path`, `length`, `sha256`. Data compatibility is 1. The RSA-PSS SHA-256 signature
covers the original manifest bytes. Root executables, README, private keys and user data are
excluded. Limits are 10,000 payload files, 1 GiB per file, 4 GiB uncompressed payload and 2 MiB
manifest. The runtime verifier rejects ZIP64 and unsupported ZIP features; such output is never
published.

A shared installation lease is held throughout. Streamed copying rechecks baseline hashes and live
no-follow file identities. A new owner-only `.studydesk-package-*` staging directory is created
beside the requested ZIP. Owned incomplete writes are deleted only through their creation handle.
Durable complete staging is verified by the runtime `UpdatePackageVerifier` before an atomic move
with overwrite disabled. The published file is then reopened without following links and checked
against the verified staging identity, length and SHA-256. A mismatch or unreadable postcheck
returns `publication_uncertain`, never success, and leaves the output for manual review. Staging
directories and public verification material remain for conservative inspection; they contain no
private signing material. A requested public PEM can already exist after a later cancellation or
failed ZIP publication; the tool never deletes or rolls back user-visible outputs.

Standard output is JSON containing public result metadata and the SPKI fingerprint, or a generic
coded error. Exit codes are 0 for a published verified ZIP, 2 for rejected/failed requests and 3 for
cancellation. Ctrl+C requests cancellation. Approval, path/ACL, source mutation, collision,
cancellation and independent-verifier tests use only ephemeral keys and inert Temp fixtures.

## Italiano

Questa CLI Windows x64 per .NET 10 crea uno ZIP di aggiornamento offline da un pacchetto StudyDesk
**final** approvato e non modificato durante l'operazione. Usa la BCL e i validatori di
installazione e manutenzione esistenti. Non installa software e non esegue i binari del pacchetto.

Passa esattamente
`--source CARTELLA_ASSOLUTA --approved-manifest-sha256 HEX64 --output NUOVO_ZIP_ASSOLUTO`, con
l'opzione facoltativa `--public-key-output NUOVO_PEM_ASSOLUTO`. Le cartelle di destinazione devono
già esistere, essere locali e ordinarie e trovarsi fisicamente fuori dall'albero sorgente. I
percorsi esistenti non vengono sovrascritti. Sono rifiutati percorsi dispositivo, UNC, reindirizzati
e nomi di file ambigui. La versione di destinazione coincide con la versione attiva del manifest
sorgente; non esiste un'opzione per rietichettare i binari.

Fornisci il percorso del PEM RSA privato soltanto tramite la variabile d'ambiente del **processo**
`STUDYDESK_RELEASE_SIGNING_KEY_FILE`. Lo strumento non carica file dotenv, non accetta la chiave
dalla riga di comando, non genera chiavi di produzione e non stampa percorso o PEM privati. Il file
deve trovarsi fisicamente fuori dall'albero sorgente, essere ordinario, avere un solo collegamento e
dimensione massima di 64 KiB, con antenati ordinari, utente corrente proprietario e DACL protetta
che conceda accesso soltanto a tale utente. Le chiavi RSA devono avere 3072–8192 bit. È accettato un
singolo blocco PEM privato PKCS#8 o PKCS#1 non cifrato. Le chiavi cifrate richiedono un progetto di
firma approvato separatamente.

Il digest di approvazione deve provenire da una fonte indipendente e riferirsi ai byte esatti di
`runtime/state/install-manifest.json`. Ottienilo dal processo di build approvato. Lo strumento lo
controlla e verifica tutti i file sorgenti prima di ottenere il percorso della chiave. Il digest
esprime l'approvazione della build; non dimostra l'autenticità di un producer eseguito in un
ambiente non fidato. Anche i destinatari devono ottenere chiave pubblica e impronta SPKI SHA-256
completa tramite un canale fidato indipendente.

Lo ZIP contiene soltanto `update-manifest.json`, `update-manifest.sig` e file ordinari
`app/<percorso-relativo-applicazione>`. Il manifest versione uno contiene esattamente
`formatVersion`, `applicationId`, `bundleId`, `targetVersion`, `dataCompatibilityVersion` e `files`
con `path`, `length`, `sha256`. La compatibilità dati vale 1. La firma RSA-PSS SHA-256 copre i byte
originali del manifest. Sono esclusi eseguibili della root, README, chiavi private e dati utente. I
limiti sono 10.000 file payload, 1 GiB per file, 4 GiB di payload non compresso e 2 MiB di manifest.
Il verificatore runtime rifiuta ZIP64 e funzioni ZIP non supportate; tali risultati non vengono
pubblicati.

Un lease condiviso di installazione rimane attivo per tutta l'operazione. La copia in streaming
ricontrolla hash iniziali e identità dei file aperti senza seguire collegamenti. Una nuova cartella
di staging `.studydesk-package-*`, accessibile soltanto al proprietario, viene creata accanto allo
ZIP richiesto. Le scritture incomplete possedute dallo strumento vengono eliminate soltanto tramite
l'handle di creazione. Lo staging completo e salvato su disco viene verificato dal runtime
`UpdatePackageVerifier` prima dello spostamento atomico senza sovrascrittura. Il file pubblicato
viene poi riaperto senza seguire collegamenti e confrontato con identità, lunghezza e SHA-256 dello
staging verificato. Un risultato diverso o un controllo finale non leggibile restituisce
`publication_uncertain`, senza dichiarare successo, e lascia il risultato per una verifica manuale.
Cartelle di staging e materiale pubblico di verifica rimangono per un controllo conservativo; non
contengono materiale di firma privato. Un PEM pubblico richiesto può già esistere dopo un
annullamento successivo o una mancata pubblicazione dello ZIP; lo strumento non elimina né
ripristina gli output visibili all'utente.

L'output standard è JSON con metadati pubblici del risultato e impronta SPKI, oppure un errore
generico codificato. I codici di uscita sono 0 per uno ZIP verificato pubblicato, 2 per richieste
rifiutate o fallite e 3 per annullamento. Ctrl+C richiede l'annullamento. I test di approvazione,
percorsi/ACL, modifica sorgente, collisione, annullamento e verifica indipendente usano soltanto
chiavi effimere e fixture Temp inerti.
