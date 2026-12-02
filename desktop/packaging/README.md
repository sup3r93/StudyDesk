# StudyDesk package layout and maintenance / Pacchetto e manutenzione

## English

The Python tools validate a quiescent package and copy an explicit publish into a **new output**.
They do not install or launch anything. The C# launcher and maintenance executables are separate
real implementations. A `final` layout is a staging profile, not a released installer.

The visible root contains exactly these four regular files, plus the runtime directory:

```text
StudyDesk/
  README.md
  StudyDesk.exe
  Updater.exe
  Uninstaller.exe
  runtime/
    app/<version>/                 # Complete WPF/CEF/editor publish kept together.
    state/install-manifest.json
    state/installation.lock        # Inventoried, empty cooperative gate.
```

The temporary `development` profile contains README and the launcher only. `final` requires all
three real executable inputs; no placeholder binaries are generated. The host, launcher, updater and
uninstaller currently require the globally installed **.NET 10 Desktop Runtime x64**. WPF/CEF
remains a multiple-file publish, including its subprocess, resources, locales and original notices.
A private runtime, clean-PC prerequisites and the final installer still require qualification.

### Static policy and staging

`validate_package.py` is read-only. It checks the exact manifest schema, exhaustive inventory,
SHA-256, version completeness, pinned WPF/CEF/SQLite/application filenames, local editor references,
IT/EN locales and eight notice files. It rejects case collisions, unsafe Windows paths, hard links,
symbolic links, reparse points, special files, unknown directories and private databases or tokens.
The selected root and all ancestors must be ordinary directories. This deliberately includes
junctions: resolve an artifact path to its real location before using it as a staging source.
`d3dcompiler_47.dll` is forbidden; the checked Windows system copy is used at runtime.

Every inventoried file must be nonempty except the **one exact empty gate**
`runtime/state/installation.lock`, whose inventory digest must match empty bytes. The manifest
itself is the only file excluded from its own inventory. Bounds are 10,000 files, 1,000 directories,
1 GiB per file, 4 GiB total and a 2 MiB manifest. Hash consistency does not authenticate a
publisher; the static Python check does not protect a concurrently writable source tree.

`stage_package.py` accepts absolute explicit inputs, preflights the complete publish and executable
headers, refuses overlap/existing output, copies files, writes the bilingual README/manifest/gate
and validates the copied result. On failure, copied output remains for inspection. It never
installs, starts executables or removes an existing directory.

Run from the repository root:

```powershell
python -B desktop/packaging/validate_package.py --root "C:\Absolute\NewPackage" --profile final
python -B desktop/packaging/stage_package.py --publish-root "C:\Absolute\Publish" --launcher "C:\Absolute\Launcher\StudyDesk.Launcher.exe" --updater "C:\Absolute\Updater\Updater.exe" --uninstaller "C:\Absolute\Uninstaller\Uninstaller.exe" --output "C:\Absolute\NewPackage" --version 0.2.0-preview.2 --profile final
python -B -m unittest discover -s desktop/tests/StudyDesk.Packaging.Tests -p "test_*.py"
```

Validation writes JSON to stdout. Exit codes are 0 for a valid package, 1 for rejected/unreadable
content and 2 for invalid CLI arguments. Test fixtures have inert PE headers; they are never
executed and are not distributable applications.

### Manifest and launch contract

`runtime/state/install-manifest.json` has exactly `formatVersion`, `applicationId`,
`installationId`, `profile`, `activeVersion` and `files`. Version one identifies application
`StudyDesk`, a nonzero canonical lowercase installation UUID and one safe version segment. Each
inventory entry has exactly a relative POSIX `path` and hexadecimal `sha256`. Duplicate/unknown
fields are invalid.

The shared Installation.Core parser is used by the launcher, host and maintenance. Normal launcher
invocation starts only the fixed validated host with an absolute working directory, no shell or
arbitrary forwarded command. `StudyDesk.exe --diagnose` validates without WPF startup. Launcher and
host retain shared installation leases through child/Chromium shutdown. Maintenance requires an
exclusive lease and a read-only Restart Manager check; it does not terminate applications.

### Update and uninstall behavior

Updater verifies a signed ZIP, an external public-key file and its complete independently obtained
SPKI SHA-256 fingerprint. Only single-disk stored/DEFLATE ZIPs are supported; ZIP64, SFX, encryption
and other codecs are rejected. Signature, manifest, inventory, extracted bytes and actual DEFLATE
expansion are bounded and checked. The publisher tool is documented in
[StudyDesk.PackageTool](../tools/StudyDesk.PackageTool/README.md); its private signing key is not
part of any package or desktop configuration.

Both tools show a verified preview and require a separate confirmation. Work runs asynchronously,
with cancellation and explicit journal recovery. `--diagnose` and `--plan` are read-only JSON modes;
a silent `--apply` switch is refused. See the executable's diagnostic usage for its accepted inputs.
No headless verification grants permission to apply a plan.

An update stages a complete new version, journals durable transitions, atomically selects the new
manifest and retains the previous binary version. Root tools and README remain immutable in this
first update protocol. Data compatibility is currently version one. Binary recovery does not rewind
personal data or reverse a schema migration. Ambiguous or altered state requires manual inspection;
it is never silently cleaned.

Uninstall removes only inventoried files whose identity and digest are still verified. Unknown files
and directories are retained and reported. User data belongs outside the installation; unknown
private files accidentally inside it are preserved too. `Uninstaller.exe` and the empty installation
gate intentionally remain. Empty directories alone may be removed; no recursive productive deletion,
self-delete shell or scheduled task is used. There is no delete-private-data option. Real
installation, real host/CEF shutdown, hard process interruption and recovery on a clean PC remain
distribution gates.

## Italiano

I due strumenti Python verificano un pacchetto fermo e preparano soltanto una **nuova cartella** da
input assoluti espliciti. Non installano né avviano programmi. Launcher, Updater e Uninstaller sono
implementazioni C# reali e distinte. Il profilo `final` descrive la struttura: non significa
installer o versione pubblicata.

La radice contiene solo README.md, StudyDesk.exe, Updater.exe e Uninstaller.exe, oltre alla cartella
runtime. Il publish WPF/CEF/editor resta completo sotto runtime/app/versione; manifest e gate vuoto
stanno sotto runtime/state. Il profilo temporaneo `development` ammette solo README e launcher.
Servono i veri eseguibili per lo staging finale, senza segnaposto. Rimane necessario **.NET 10
Desktop Runtime x64 globale**; prerequisiti offline, runtime privato e installer sono da
qualificare.

Il validatore controlla schema esatto, inventario, hash, moduli ammessi, editor locale, lingue e
avvisi originali. Rifiuta file o directory ignoti, collisioni, percorsi pericolosi, collegamenti,
reparse point, database e credenziali. Root e antenati devono essere ordinari: un percorso artefatto
con junction va risolto alla destinazione reale. L'unico file vuoto consentito è installation.lock
nel percorso fisso, con il digest dei byte vuoti; il manifest esclude solo se stesso. Limiti: 10.000
file, 1.000 directory, 1 GiB per file, 4 GiB totali, manifest 2 MiB. Gli hash dimostrano coerenza,
non autenticità del produttore o resistenza a modifiche concorrenti.

Lo staging rifiuta output esistenti e sovrapposizioni, copia il publish completo e i tre eseguibili,
crea README bilingue/manifest/gate e ricontrolla il risultato. Non sovrascrive né cancella cartelle.
L'output incompleto resta ispezionabile. Comandi e struttura sono mostrati nella sezione inglese.

Manifest v1 e parser sono condivisi da host, launcher e manutenzione. Il launcher ricava il solo
host fisso dalla propria root, con percorsi assoluti e senza shell; --diagnose non apre WPF. Host e
launcher tengono lease condivisi fino all'uscita; la manutenzione esige il lease esclusivo e
verifica i processi con Restart Manager, senza terminarli.

Updater richiede ZIP firmato, chiave pubblica esterna e impronta SPKI completa ottenuta da un canale
indipendente. Sono ammessi soltanto ZIP single-disk stored/DEFLATE, verificati e limitati anche nei
byte realmente espansi. Il producer ha un
[README dedicato](../tools/StudyDesk.PackageTool/README.md). La chiave privata non entra nel
pacchetto o nella configurazione desktop.

Entrambi gli strumenti mostrano anteprima e conferma separata, operano in modo asincrono e offrono
annullamento e recupero esplicito. --diagnose/--plan restituiscono JSON in sola lettura; --apply
silenzioso è rifiutato. L'aggiornamento conserva la vecchia versione binaria, con journal e
selezione atomica; root e strumenti rimangono immutabili nel primo protocollo. Recuperare binari non
riporta indietro dati personali o migrazioni. Stato ambiguo o alterato resta per ispezione manuale.

La disinstallazione rimuove solo file inventariati con identità/hash verificati. File e directory
ignoti, dati privati e configurazione esterna restano. Rimangono dichiarati anche Uninstaller.exe e
il gate vuoto. Si eliminano solo directory vuote, senza cancellazioni ricorsive, shell di
autoeliminazione o attività pianificate; non esiste un'opzione per cancellare i dati personali.
Installazione reale, arresto host/CEF, interruzione di processo e recupero su PC pulito restano gate
di distribuzione. I test usano esclusivamente fixture inerti e cartelle temporanee.
