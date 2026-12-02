# Dependencies and reused components / Dipendenze e componenti riutilizzati

## English

StudyDesk combines open-source libraries with its own application code. Dependencies are restored
through pinned NuGet/npm lockfiles; complete existing applications are not copied into StudyDesk.
The owner-directed application code is primarily AI-generated, as explained in
[AI_DISCLOSURE.md](../AI_DISCLOSURE.md).

| Component                                           | Locked version                                  | Role                                                                              | License evidence                                                                                                                                                  |
| --------------------------------------------------- | ----------------------------------------------- | --------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| .NET / WPF / ASP.NET Core                           | Target .NET 10                                  | Native Windows controls, platform services and synchronization HTTP server        | [Runtime notices](../desktop/src/StudyDesk.Desktop/ThirdParty/Runtime.NOTICES.txt)                                                                                |
| CefSharp.Wpf.NETCore                                | 156.0.300                                       | Hosts the local editor inside a native WPF window                                 | [BSD-style license](../desktop/src/StudyDesk.Desktop/ThirdParty/CefSharp.LICENSE.txt)                                                                             |
| CEF runtime                                         | 156.0.30                                        | Bundled Chromium engine, subprocess, resources and language files                 | [CEF license](../desktop/src/StudyDesk.Desktop/ThirdParty/CEF.LICENSE.txt), [Chromium notices](../desktop/src/StudyDesk.Desktop/ThirdParty/Chromium.NOTICES.html) |
| Tiptap core, StarterKit, table and image extensions | 3.35.1                                          | Locally bundled rich-text editing, ProseMirror schema/commands, tables and images | [Exact editor dependency notices](../desktop/src/StudyDesk.Desktop/ThirdParty/Editor.NOTICES.txt)                                                                 |
| Microsoft.Data.Sqlite / Core                        | 10.0.15                                         | Managed SQLite access for both stores                                             | [SQLite dependency notices](../desktop/src/StudyDesk.Desktop/ThirdParty/SQLite.NOTICES.txt)                                                                       |
| SQLitePCLRaw packages                               | 2.1.13                                          | Native SQLite loading and interop                                                 | [Apache-2.0 license](../desktop/src/StudyDesk.Desktop/ThirdParty/SQLitePCLRaw.LICENSE.txt)                                                                        |
| SQLite engine                                       | Bundled through the locked native package above | Embedded database and durable transactions                                        | Public-domain upstream engine; package notices distinguish the wrapper licenses                                                                                   |

The four distributed native .NET apphosts use SDK pack 10.0.15. Their embedded source revision is
recorded with exact original license and third-party notices in Runtime.NOTICES.txt; the preceding
.NET 6 Ijwhost section is retained unchanged. The globally installed framework is not included in
this development package.

The application's navigation, offline save workflow, synchronization, progress/source data models,
custom editor commands and study templates are StudyDesk code built on those libraries. The editor
runs from packaged files; it does not load Tiptap from a CDN. CefSharp includes its own Chromium
engine and does not require an installed Chrome or Brave browser.

**Development/testing only:** TypeScript 7.0.2, Vite 8.4.0, Prettier 3.10.1, xUnit 2.9.3,
Microsoft.NET.Test.Sdk 18.12.0, Microsoft.NET.ILLink.Tasks 10.0.15 and their locked tooling
dependencies. TypeScript compiles the browser-delivered JavaScript; application editor source is
authored in TypeScript. The test runner, formatter and development server are not shipped as
application features. ILLink.Tasks is an MIT-licensed SDK build tool required to publish the small
single-file launcher and maintenance tools; it is not an additional application runtime library.

No paid editor extension or cloud AI service has been added. This report lists the components
actually present in the dependency graphs; product references and future proposals are outside that
inventory.

The [machine-readable package inventory](dependency-inventory.json) records 131 unique package
identities/versions from the current lockfiles, including optional build-platform packages. Of
those, 54 appear in production dependency graphs. This is package-level evidence, not a complete
binary SBOM or proof that every package contributes code after tree shaking. Native Chromium
components have additional upstream notices. License identifiers come from exact package metadata;
file-based licenses are linked to their bundled copies. Missing metadata is explicitly marked for
upstream notice review rather than assigned an invented identifier.

Windows itself, installed platform components and system fonts are operating-system prerequisites;
the app does not redistribute a proprietary font. The optional Windows FXC compiler is loaded from
the verified system directory rather than bundled. A clean-PC prerequisite/installer walkthrough is
still a release gate. The first structured package remains framework-dependent until a private
runtime and every child process have been qualified.

Maintenance, the backup engine, signed-package producer, typed hierarchy, internal-link graph and
personal study tools are StudyDesk C# code using the framework and the already listed SQLite
library. They do not embed a separate updater, graph application or calendar product. The publisher
tool is not part of the installed desktop runtime. No additional external application library was
introduced for this block. All current lockfile paths are recorded in the JSON inventory.

## Italiano

StudyDesk integra librerie open source tramite NuGet/npm, con versioni bloccate nei lockfile. Il
codice applicativo è prevalentemente generato con AI sotto la direzione del proprietario; non è
stato inserito un programma completo di terzi.

- **.NET 10, WPF e ASP.NET Core:** finestra Windows, servizi della piattaforma e server HTTP.
- **CefSharp 156.0.300 e CEF 156.0.30:** motore Chromium incorporato che visualizza l'editor locale;
  comprende DLL, processo secondario, risorse e lingue. Non richiede Chrome o Brave installati.
- **Tiptap 3.35.1 e ProseMirror:** motore dell'editor, schema e comandi di testo, tabelle e
  immagini. I file vengono inclusi nel pacchetto, senza scaricarli da un CDN.
- **Microsoft.Data.Sqlite 10.0.15, SQLitePCLRaw 2.1.13 e SQLite:** accesso al database e salvataggio
  durevole sul PC e sul server. Il motore SQLite è di pubblico dominio; i wrapper hanno licenze
  distinte, documentate negli avvisi collegati nella tabella.
- **TypeScript, Vite, Prettier e xUnit:** strumenti di sviluppo, compilazione, formato e test; non
  sono funzionalità dell'applicazione. Il sorgente dell'editor è TypeScript, compilato in JavaScript
  necessario al motore incorporato. Microsoft.NET.ILLink.Tasks 10.0.15 (MIT) serve alla
  pubblicazione del launcher e degli strumenti di manutenzione a file singolo: è uno strumento SDK,
  non una libreria aggiunta al runtime distribuito.

I quattro avviatori nativi .NET distribuiti derivano dal pacchetto SDK 10.0.15. Runtime.NOTICES.txt
conserva revisione, licenza e avvisi originali esatti, insieme alla precedente sezione Ijwhost .NET
6 invariata. Il framework installato nel sistema non viene incluso in questo pacchetto di sviluppo.

Navigazione, salvataggi offline, sincronizzazione, Avanzamento/Fonti, comandi personalizzati e
modelli di studio sono codice StudyDesk costruito su queste librerie. Nessuna estensione editor a
pagamento o servizio AI esterno è stato aggiunto. Il rapporto elenca le dipendenze realmente
presenti; riferimenti grafici e proposte future non appartengono all'inventario.

L'inventario JSON riporta 131 identità/versioni di pacchetti, comprese dipendenze opzionali degli
strumenti; 54 appartengono ai grafi di produzione. È un inventario dei pacchetti, non una SBOM
completa dei binari di Chromium né una certificazione delle licenze. Gli avvisi originali sono
conservati nel pacchetto. Windows, componenti di sistema e font di sistema restano prerequisiti: non
viene ridistribuito un font proprietario. Il compilatore FXC facoltativo viene caricato dalla
cartella di sistema verificata. Il primo pacchetto ordinato richiede ancora il runtime .NET Desktop;
un'installazione completamente autonoma va provata prima del rilascio.

Manutenzione, motore backup, producer dei pacchetti firmati, gerarchia tipizzata, grafo e strumenti
personali sono codice C# StudyDesk basato sul framework e sulla libreria SQLite già elencata. Non
incorporano un altro programma di aggiornamento, grafo o calendario. Il producer non è incluso nel
runtime desktop installato. Questo blocco non introduce nuove librerie applicative esterne; i
lockfile correnti sono elencati nell'inventario JSON.
