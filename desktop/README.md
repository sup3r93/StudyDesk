# StudyDesk Desktop

[Italiano](README.it.md)

StudyDesk is a Windows desktop application for personal, offline notes. This implementation was
written with AI assistance and is being validated incrementally; it is not a finished release.

## Interface and language

Home presents actual local counts, recent notes and selectable study spaces. The top bar groups a
collapsible navigation menu, a clickable StudyDesk logo, search, **New item**, appearance and
language. The sidebar opens Home, all notes, trash and individual spaces. Notes retain five tabs:
Editor, Details, Progress, Sources and Secondary actions. Server controls remain in the sidebar
footer. The editor toolbar appears only in text-edit mode; A4 paper stays white in every appearance.

The editing ribbon has SVG icons and named, spaced groups under Text, Insert, Study and Layout. A
contextual Table tab appears inside a table; narrow windows scroll command groups horizontally. The
current ribbon still needs live visual and keyboard qualification. The Aa palette changes selected
text case and captures/applies visual formatting plus paragraph alignment/spacing, without copying
links, content or using the OS clipboard.

Insert offers a keyboard table grid/custom dimensions, literal symbols, date text and original
editable covers. Layout offers18 paper presets, custom sizes and four independent margins. Applying
a different physical geometry opts the note into document format2; synchronization requires an
updated data server advertising `rich-document-layout-v2`. Local changes remain available if it is
missing. The rich-document candidate below adds explicit format 3, without automatically upgrading
existing notes. See the [complete feature program](../docs/EDITOR_FEATURE_PROGRAM.md) for unfinished
work.

The default appearance is slate dark with mint accents. Choose **Dark**, **Light** or **System** in
the top bar; the preference is local and does not modify note contents. The language selector
switches the native interface, dialogs, messages, accessible labels and editor between Italian and
English. **Auto** selects Italian for an Italian Windows UI culture and English otherwise.
User-authored notes and titles are never translated.

The first window is centered and limited to the primary Windows work area in WPF units; its minimum
size also shrinks when necessary to fit a scaled laptop desktop. Native resizing and document
scrolling remain available. Mixed-DPI monitor transitions still require manual qualification.

The bundled CefSharp accessibility handler is experimental and read-only. Keyboard focus, labels and
native controls are implemented. Historical checks of the earlier foundation covered 1320×860,
1280×800 and 1024×768 in both languages. The initial redesigned shell was observed at 1320×860 and
1024×768, before the current Home/navigation/theme/Progress/Sources/date/search additions; those
newer workflows still require interactive verification. No new windows were opened while the owner
needed an undisturbed PC session. See the
[UI verification record](../docs/DESKTOP_UI_VERIFICATION.md). Screen-reader editing, high-DPI
behavior and native file dialogs remain release-validation work. No accessibility compliance is
claimed from automated tests alone.

Aa is a compact anchored case menu. The separate Format group captures/applies visual formatting;
opening the case menu does not resize the paper viewport. Table, cover, symbols, date, link,
find/replace and custom physical page settings now use bounded nonmodal floating forms.
Escape/outside dismissal retains the document selection; validation refusals retain typed values.
Targeted live popup qualification remains open.

## Preview.19: equations, drawings and text boxes

Portable preview.19 is ready at `artifacts/StudyDesk-0.2.0-preview.19-20261202`, qualified by
isolated Windows CI 21 and valid staging. It is not a release, installation, merge, deployment or
completed Word feature program. In editing mode, Insert adds **Equation**, **Drawing**, **Text box**
and **Edit selected object**, with original icons and bounded popups. Previewing/canceling keeps the
note unchanged. Invalid/stale input remains available for correction; only a retained change closes
the form as successful. Insert/Update text, title and accessible name follow mode and language;
actual IT/EN DOM names passed in the actual isolated Runtime check. Screen-reader behavior remains a
separate manual gate.

Equations use a limited inert grammar: arithmetic/comparisons, grouping, fractions, roots, scripts,
supported symbols, factorial and one-argument sin/cos/tan/log/ln/exp. There is no evaluation,
implicit multiplication, arbitrary command or full LaTeX/Word compatibility. The view generates
controlled MathML with readable text fallback. Drawings offer rectangle, ellipse, triangle, line and
arrow in flow; their complete text stays in a caption. They are not imported SVG, floating shapes or
text-wrapping layout. A text box grows with its body; editing dimensions/appearance preserves that
body. For a new box, place the caret without selecting text. Equation/drawing insert can replace
ordinary selected text; inserting beside a selected object adds after it.

The first retained rich insertion explicitly upgrades to format 3 with all six page-layout fields
and one Undo step. Preview, invalid input, opening, language and zoom never migrate notes. Changing
geometry keeps a format-3 note in version 3. Older clients preserve unsupported raw data rather than
silently simplifying it; use a compatible client to edit it. Limits: raw 1 MiB, document depth 48
and, only for format 3, 10,000 document nodes plus equation AST occurrences. Each formula allows
2,048 UTF-8 source bytes, 256 AST nodes and depth 12; drawing text allows 2,000 Unicode scalars.

Native library search and the internal-link graph understand supported rich content. Editor
Find/Replace still addresses ordinary text, not equation/drawing payload attributes. Host/Runtime
compile passes with zero warnings/errors; earlier 696 selected xUnit and 194 distinct Node results
are separate historical evidence.

[CI 21 / run 46928382766](https://github.com/sup3r93/StudyDesk/actions/runs/46928382766) passed on
`6c2c56f6e00ab0acd51ef240fecd74431161b7ba`. All eleven `richFlags`, `richObjectsVerified`,
`richRowsReopenedVerified`, `richCloseLifecycleVerified`, `autosaveVerified` and `reopenedVerified`
are true in the ordinary isolated Windows run. The separate `--reject-editor-factory` scenario also
passed. This covers actual format-3 CEF rendering, IT/EN object names, popup behavior, autosave,
oversized IPC rejection, native close and a new SQLite connection. CEF keyboard/mouse events are not
Windows input; `richProcessRestartExecuted=false` remains explicit.

All four mandatory jobs passed. CI 21 used `workflow_dispatch` because PR `synchronize` did not
start a run, so Dependency review was skipped as expected. That job passed in preceding PR CI 20
(run `46925100847`); CI 20 overall failed on the drawing Undo comparison. Only two Runtime files
changed afterwards, with no dependency change. Root verified CI 21 logs: Node 194, Core 747, UI 582
and the remaining mandatory suites passed. These are separate counts, not a combined total or
additional cases added to earlier runs.

Staging validates 285 files and 438,223,465 bytes; launcher/updater/uninstaller diagnostics and
uninstall plan each exit 0. These are static layout/hash and read-only CLI checks, not installation
or maintenance qualification; hashes do not authenticate a release. Source binding compared 579
files and ties product Host `79412fd27e74216583d9e8802c74a3d96c6ddbc1` to qualification head
`6c2c56f6e00ab0acd51ef240fecd74431161b7ba`, with only test/import differences and unchanged lock
content with different line endings. Preview.18 remains unchanged; its green run
[46896954760](https://github.com/sup3r93/StudyDesk/actions/runs/46896954760) excludes rich objects.

Visual appearance, high-DPI, physical keyboard, screen readers, Word/LibreOffice, print/PDF and true
CEF process restart remain manual or separate qualification gates. The complete Word-reference
program remains open. This portable preview is not a release, installation, merge or deployment; no
new external dependency or automatic migration is introduced. Sections, headers/footers, page fields
and the remaining Word-reference program are not implemented by this increment.

The separate server depth correction follows Daybreak audit `01a237a8-ea9f-7e72-9858-a9ce3bbf997f`
and static closure `01a237bd-85d6-73b0-8ec8-e6269bd81ca3`. The generic syntax reader now explicitly
permits JSON depth 128, including legacy/generic JSON, while retaining the two-MiB UTF-8 limit,
object root and exact raw note strings. Before publication, strict builds and 13 SQLite cases plus
three pure native policy cases passed separately. They cover supported deep documents, lifecycle
receipts/snapshots, depth/byte refusals without cursor/version changes, the exact byte limit and
immutable earlier invalid receipts. Reusing an earlier rejected operation still returns that
rejection; an eligible retry needs a new operation identity. Full repository CI remains a merge
gate. This server source correction changes no preview.19 Host binary, installed profile or running
server.

## Implemented foundation

- Create local spaces and rich-text notes immediately, without registration or a server.
- Navigate actual local data from Home, all notes, a space or trash. Home counts active
  notes/spaces, completed study items and notes explicitly marked for review or due today/earlier.
  Unsupported study metadata is excluded from study-specific statistics, with an explanatory
  message.
- Edit with the locally bundled, open-source Tiptap editor: basic formatting, headings, lists,
  tables, undo/redo and embedded PNG/JPEG images.
- Use A4 print layout as the editor presentation. Pagination is display-only and does not add page
  artifacts to the saved document.
- Save notes and pending synchronization operations durably in SQLite. Autosave acknowledges
  completion only after a local transaction. Closing requests a final editor snapshot first.
- Open existing notes in viewing mode, then explicitly enable editing.
- Track local study status, completion, next review date and explicit review timestamps in Progress.
- Add, edit and remove user-supplied references in Sources, preview plain-text references, copy a
  bibliography and explicitly open a validated HTTP(S) link or DOI in the system browser.
- Retain progress and source metadata separately from the editor body. Invalid date text remains
  visible for correction; incompatible metadata formats are preserved and cannot be edited by an
  older client. Native metadata writes share the body-save gate and use an atomic metadata-base
  comparison to reject a concurrently changed reference/progress document.
- Move notes to reversible trash, restore them, export structured note JSON or export PDF through
  the local Chromium print engine.
- Optionally pair a chosen data server and synchronize manually. A failed network request leaves
  local notes available. Generation and server identity checks stop a replaced-server sync.
- Open **Report an issue** in the system browser at the project's GitHub issue form. The application
  does not upload notes, logs, credentials or any other diagnostic data automatically.

## Build and run

This is a framework-dependent development build, not an installer or a self-contained release.
Building requires Windows x64, a .NET SDK capable of targeting .NET 10/C# 14, and Node.js/npm
compatible with the pinned editor tools. The first build downloads packages; the finished editor
bundle is local and normal offline use does not need Node.js or npm.

Running a copied build on another Windows x64 PC requires the matching major-version
[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), including WPF;
the plain console runtime alone is insufficient. CefSharp's .NETCore package also requires a
compatible x64 Visual C++ runtime, according to its
[redistribution documentation](https://github.com/cefsharp/CefSharp/wiki/Output-files-description-table-%28Redistribution%29).
Microsoft supplies the current compatible
[Visual C++ v14 Redistributable](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/).
These prerequisites are not bundled or installed automatically by the current build. Windows 10/11
provides the optional `d3dcompiler_47.dll` component: StudyDesk deliberately excludes the app-local
copy from build, publish and test outputs, without disabling GPU rendering. Build/publish checks
reject stale output directories containing that DLL. The separate open-source `dxcompiler.dll`
remains included with the other required Chromium assets. Startup runs the same full upstream
dependency check and permits only that exact missing app-local compiler when the module loaded from
the absolute Windows system path has been verified. Its handle is retained until after Chromium
shutdown. The real renderer/autosave test passes on the current Windows test PC with no app-local
FXC; other Windows versions and clean-machine setup remain unqualified.

The complete output folder, native Chromium dependencies and all `ThirdParty/` notices must stay
together. Installation and prerequisite detection on a clean PC have not been qualified. No signed
installer, automatic setup, self-contained deployment or clean-machine compatibility is claimed.

From the repository root:

```powershell
npm --prefix desktop/editor ci --ignore-scripts --no-audit --no-fund
npm --prefix desktop/editor run build
dotnet build desktop/src/StudyDesk.Desktop/StudyDesk.Desktop.csproj
dotnet run --project desktop/src/StudyDesk.Desktop/StudyDesk.Desktop.csproj --no-build
```

The current executable is created under
`desktop/src/StudyDesk.Desktop/bin/Debug/net10.0-windows/win-x64/`. The build and publish output
include `editor/index.html`, its `editor/assets/` files and `ThirdParty/` license notices. Builds
and publishing fail with clear npm instructions when the bundle is absent or incomplete; a
regression test checks every copied script/stylesheet reference. Do not distribute only the
executable: the complete output directory is needed for Chromium.

For the focused native boundary tests:

```powershell
dotnet test desktop/tests/StudyDesk.Desktop.Ui.Tests/StudyDesk.Desktop.Ui.Tests.csproj
```

The separate [real Chromium runtime check](tests/StudyDesk.Desktop.Runtime.Tests/README.md) runs the
native window and packaged editor against synthetic data, covering IPC, autosave, close and
rereading. It is an executable command, so `dotnet test` alone does not run that smoke check.

## Structured preview package

The staged package root contains only README.md, StudyDesk.exe, Updater.exe and Uninstaller.exe,
plus runtime/. The complete WPF/CEF/editor publish remains together under runtime/app/version;
managed/native libraries must not be rearranged individually. Original notices accompany it. Start
the root StudyDesk.exe rather than the internal host. The development build commands above produce
compiler output, not this arranged package.

Updater currently consumes an offline signed bundle, an external public-key file and an
independently obtained fingerprint. It does not discover or download GitHub updates automatically.
Both maintenance tools show verified preview/confirmation and support explicit recovery. Uninstall
preserves private and unknown files; its own executable and the empty installation gate
intentionally remain. See the [bilingual package and maintenance guide](packaging/README.md) for
exact behavior and limitations. A structured final profile does not mean a qualified installer or a
signed application release.

## Private configuration and first offline start

On first launch StudyDesk creates `%LOCALAPPDATA%/StudyDesk/.env` with absolute paths for the local
workspace and protected association file. No username, password or token is required for local use.
Create a space, create a note and begin writing. A server can be connected later.

Configuration is read from that private `.env` file, with process environment variables taking
precedence. The supported variables are:

| Variable                                    | Purpose                                                                                       |
| ------------------------------------------- | --------------------------------------------------------------------------------------------- |
| `STUDYDESK_DESKTOP_ENV_FILE`                | Optional absolute path to a separate private `.env`, useful for isolated installations/tests. |
| `STUDYDESK_DESKTOP_DATA_DIR`                | Absolute directory containing `workspace.sqlite3` and local browser files.                    |
| `STUDYDESK_DESKTOP_TOKEN_FILE`              | Absolute path to the Windows-user-protected server association.                               |
| `STUDYDESK_DESKTOP_CONNECTION_FILE`         | Absolute path to an advisory, non-secret JSON copy of the server identity.                    |
| `STUDYDESK_DESKTOP_THEME`                   | `dark` (default), `light` or `system`; the selector persists the local appearance.            |
| `STUDYDESK_DESKTOP_LANGUAGE`                | `auto`, `it` or `en`; the selector persists the chosen local preference.                      |
| `STUDYDESK_DESKTOP_ALLOW_INSECURE_LOOPBACK` | `false` by default; explicit development-only allowance for literal loopback HTTP addresses.  |

New private directories receive permissions for the current Windows user, SYSTEM and local
administrators. Existing directories granting sensitive access to unrelated users, including
inherit-only permissions that expose newly created files, are rejected. Existing environment,
database and association files are checked for foreign access grants and reparse points before use.
Choose a private local path, rather than a shared directory or filesystem junction. The local SQLite
notes are not encrypted by this milestone; the server credential is protected using Windows DPAPI
for the current Windows user.

## Optional data server

Choose **Connect a server**, enter the HTTPS server origin and its 64-character device token, then
confirm that this workspace should synchronize there. The dialog verifies server identity and a
lightweight authenticated access check before saving the association; pairing does not download the
workspace. The origin and token are protected together in a single atomically replaced file.
Advisory JSON metadata is never used to choose a credential destination. Credentials stay in native
C# transport and never enter the embedded editor.

Choose **Synchronize** to send queued operations in order and download a current snapshot. Snapshots
are assembled from bounded chunks with the same server identity, generation and cursor. A changed
history or interrupted download is never applied or used to acknowledge local operations. Each
response is limited to 32 MiB; this version supports at most 256 MiB of snapshot JSON and 100,000
entities per synchronization. Larger workspaces require a later incremental-download implementation;
local notes remain available when a limit is reached. This milestone uses server versions and
conditional updates; it does not yet provide CRDT collaboration or automatic conflict merging.
Conflicting local work is retained instead of silently overwritten. Secondary actions lists durable
issues and offers explicit retry or server-version choices. Choosing the server version writes a
local recovery JSON before replacing anything. Synchronization can be canceled without discarding
unacknowledged local operations. Pairing the first workspace does not create a shared central
account service.

Study information requires the server's `page-study-data-v1` capability, even when the current
outbox is empty. An older server stops synchronization before pending operations are frozen or a
snapshot is applied; local notes and study information stay available. The UI requests a server
update rather than silently dropping metadata. Sources are user-supplied references, not automatic
clinical verification, and the application does not fetch their contents.

Production connections require ordinary HTTPS certificate validation. Redirects and proxies are
disabled for the native synchronization transport. Development HTTP additionally requires both
`STUDYDESK_DESKTOP_ALLOW_INSECURE_LOOPBACK=true` and a literal loopback origin such as
`http://127.0.0.1:5091`; DNS names including `localhost` are not accepted for that exception.

Format 2 requires `rich-document-layout-v2`; format 3 requires both that capability and
`rich-document-objects-v3`. The current saved page is checked before pending work is frozen; every
other queued intent is checked before its own POST and remains intact/unacknowledged on refusal.
Bounded raw witnesses validate lifecycle receipts and complete snapshots before atomic import/ack.
This does not upgrade an existing data server or automatically migrate notes/profiles.

## Current boundaries

The native editor accepts documents up to 1 MiB and embedded PNG/JPEG images up to 256 KiB each; the
same checks cover saved or synchronized documents before loading. Native image selection reads at
most 256 KiB plus one sentinel byte and validates the PNG/JPEG signature before passing only a data
URL to the renderer; image requests are restricted to the current editing page/session. Remote
images, user-supplied SVG and active document embeds are not accepted. The candidate drawings
generate their own controlled SVG from validated inert data. Editor resources come exclusively from
the installed bundle and cannot fetch external network resources. Native factory registration must
succeed before the packaged address is loaded; local requests also disable the ordinary network
loader and always receive a file/error response. Bridge envelopes are limited to 2 MiB of UTF-8
before event creation and checked again by the subscriber; document limits remain stricter.

PDF, structured JSON, Markdown, standalone HTML and DOCX exports are implemented. The candidate adds
the bounded equations/drawings/text boxes above, not free drawing/charting, sections,
headers/footers or a complete Word feature set. DOCX import, attachments/media tabs, richer print
controls, further study blocks, clinical scales, shared spaces, Windows Hello, a signed installer
and Studiario migration remain separate work. Studiario is not retired or altered. The local
revision browser below is read-only and has no restore/apply command. A local replica and
synchronization are not substitutes for independently verified backups.

## Open-source components

The host uses CefSharp 156.0.300 (BSD-style license), Chromium Embedded Framework 156.0.30
(BSD-style CEF license plus upstream Chromium notices) and Tiptap 3.35.1 (MIT), built on
ProseMirror. Redistributable notices from the installed packages are retained under
`src/StudyDesk.Desktop/ThirdParty/`; bundled editor production dependency licenses are included in
`Editor.NOTICES.txt`. No proprietary Tiptap extension or hosted service is required.

See the project [architecture](../docs/ARCHITECTURE.md), [roadmap](../docs/ROADMAP.md) and
[coding standards](../docs/CODING_STANDARDS.md) for the broader plan.

The current Progress/Sources form changes have build and nonvisual date/reference checks. Their
expanded real WPF/Chromium workflow probe has been prepared but remains pending execution, along
with interactive checks of source forms, date errors and high-DPI behavior. Earlier editor and
layout observations do not establish that these newer forms have passed interactive validation.

## Local library search

Use the library search field or Ctrl+K to search titles, saved note text and supported source fields
inside the current space, all-notes or trash collection. Searching from Home opens the all-notes
collection after saving the retained document. Search is cancellable and runs away from the UI
thread. An empty query restores the full library; a bounded search labels the first 100 results
without claiming a total count. Filtering does not save or close the current document, even when
that note disappears from the results. Escape clears the filter. Interactive verification of the new
search UI remains pending together with the expanded study workflow probe.

## Tree, typed items and internal links

The sidebar presents real spaces as tree roots: folders, subfolders and documents keep their
identities and relationships. A space/folder **+** command and **New item** open the same form for
Folder, Page, Procedure, Diagram and Note, with an explicit destination and empty starting
templates. Folders show their children only; they never open the editor, Progress or Sources. Legacy
document-parent relationships stay visible, while newly created items can select only a real folder
as their parent.

**Graph** displays local documents and saved internal relationships. While editing, **Secondary
actions → Insert note link** searches available documents and accepts a label up to 200 characters.
The link retains the target identity. Insertion keeps navigation reserved through the actual editor
response and the durable local save; after five seconds a pending status appears without abandoning
the operation. Home, collections, tree selections, search results and graph nodes save the current
document before changing destination. Filtering an already open collection does not change
documents.

The graph displays at most 400 documents and 4,000 relationships and provides an alternative native
list. Builds and nonvisual checks do not qualify these new workflows for keyboard use, screen
readers, layout or high-density screens; interactive verification remains pending.

## Personal tasks, calendar and exams

The global sidebar destinations **TO-DO**, **Calendar** and **Exams** use the existing window and
top bar. They stay local until **Connect personal tools** is explicitly confirmed for the owner's
configured server. **Synchronize personal tools** transfers their private archive independently from
notes and any invalid open note draft. The contextual search filters the current tool (the selected
date for Calendar); **New task/event/exam** and Ctrl+N create the corresponding personal item.
Ctrl+K focuses search. Select a row and use Edit or Enter; Escape cancels a dialog. The sidebar can
collapse when more horizontal space is needed.

TO-DO supports notes, explicit priority, optional calendar-date deadlines, state/order filters,
completion, reopening and committed transition history. Each tool has its own reversible trash view
with restore. Edits use the version that was opened: if another writer changes the record, the form
keeps your input and offers an explicitly labelled reload that discards form changes. Failed saves
leave the form open. Accepted writes and the following refresh finish before native navigation can
resume.

Calendar combines a native month selector and the selected day's event list. All-day input shows an
inclusive end date: from the 10th through the 12th stores an exclusive end on the 13th. Timed events
use a separate original time-zone identifier and 24-hour clock fields. Daylight-saving gaps remain
correctable errors; overlapping times require separate start/end UTC-offset choices and show the
real elapsed duration before saving. The display time zone only changes the calendar view. Saved UTC
instants, offsets and unavailable original zone identifiers remain visible; an unavailable zone or
changed saved offset requires an explicit valid edit rather than automatic movement. Cancel keeps
the saved event intact.

Exams supports positive decimal CFU, planned/graded-pass/pass-fail/recognized/failed outcomes,
grades 18–30 and honors only with 30. Use the selected UI language's decimal separator, without
thousands separators. Recognized grades enter the average only after an explicit opt-in. Earned CFU
and CFU used by the average are shown separately; the indicative average is rounded only for display
and is not an official university calculation.

The separate personal database initializes lazily on first access. An incompatible or unreadable
personal archive does not reset itself or prevent access to notes. Page synchronization does not
transfer personal tasks, events or exams. Nonvisual parsing, culture, route-safety, real future-
archive, query and localization checks are available; the actual dialog workflows, keyboard/screen-
reader behavior, compact layouts and high-DPI rendering still require interactive verification.

## Readable Markdown, HTML and DOCX exports

In a note's **Secondary actions**, use **Export Markdown…**, **Export HTML…** or **Export DOCX…**.
Existing PDF and structured JSON actions remain available. The app first saves and reads the latest
persisted note, then renders it on a worker while retaining the native navigation reservation.
Folders and unsupported document schemas cannot silently become exported notes.

The options explicitly include **sources and all reference notes** by default. **Private study
progress is off by default** and requires a deliberate choice; it may include state, percentage and
review dates. Generated headings use the current app language while user text stays unchanged.
Review the localized warnings before choosing a destination. Canceling the warning review or file
dialog creates no output. Simplified styles/layout, inert internal references, omitted metadata and
trash status are disclosed when applicable.

The conservative writer creates only a **new local `.md`, `.html` or `.docx` file**, with the exact
selected extension and an 8 MiB output limit (UTF-8 for text, ZIP for DOCX). It never overwrites an
existing file, database or configuration, and rejects device aliases, alternate streams and network
paths. Success is reported only after writing and flushing finish. If an error leaves a new partial
file, the app keeps it, identifies the failed export and does not delete paths automatically. Do not
treat that partial file as complete.

These are readable exchange formats, not native backups or guaranteed print-faithful reproductions.
Table/diagram and print presentation may differ; embedded images also depend on Markdown-reader
support. No renderer network request or automatic opening of the exported file is performed. Native
dialogs, assistive technology and compact/high-DPI layouts still require interactive verification;
current checks cover nonvisual options/warning policy, culture, write sequencing and real
temporary-file failures.

DOCX uses framework XML/ZIP writers, not an embedded copy of Word or an Office SDK. It includes
headings, ordinary lists and simple tables; complex structures are explicitly simplified. Images are
represented by an omission notice and saved alternative text/title/dimensions, rather than embedded.
Links remain readable inert text. The combined XML and ZIP each have an 8 MiB limit. The warning
review discloses these differences; rendering, pagination and assistive technologies in
Word/LibreOffice remain unqualified. See the
[export component contract](src/StudyDesk.Desktop.Core/Export/README.md).

For format-3 equations, Markdown retains readable text, HTML generates controlled MathML with text
fallback, and DOCX writes structural OMML plus readable text/source. DOCX drawings retain labelled
full text rather than an editable Word shape; text boxes preserve their body with a frame/layout
simplification warning. Review every warning before creating the new file. These outputs do not
promise identical geometry, round-trip Word editing or print fidelity.

## Concurrent text edits and draft copies

A text save compares the exact originally loaded title, body and hierarchy within its SQLite
transaction, independently of metadata/synchronization revision numbers. A conflicting writer is not
silently overwritten. The persistent banner pauses autosave and offers **Keep draft and reload**.
The app captures raw title, content, references/progress input and the exact review-date text before
creating a new private recovery JSON. Only a complete flushed copy permits reloading the latest
item. An unavailable identity is not recreated; a trashed note remains read-only.

These are inert recovery files, not automatically imported notes or merged changes. Errors and
partial copies retain the current draft and are not reported as successful recovery. The size limit
is explicit and never truncates input. A later recovery/import UI remains open scope.

## Local backup and inert recovery

Use the global **Backup** command for **Create**, **Verify** or **Extract**. Creation captures this
window's raw draft and temporarily reserves the workspace; it does not force invalid input into a
note save. If capture is unavailable, choosing saved data only requires explicit confirmation. The
previous autosave state is restored after the modal closes. Verification and extraction do not
activate a profile, associate a server or send queued work.

Choose a new ZIP name. Extraction requires an existing private parent and a new leaf name, not an
existing destination. Archives are unencrypted; keep them in private storage. The checks establish
integrity, not authenticity. Each database has a coherent snapshot; the pair is not one atomic
snapshot. Credentials/configuration are excluded, while notes, supported personal records, history,
queued work and supported recovery files are retained. Cancel may wait for a native copy boundary.
An uncertain published output or retained staging is reported and kept, rather than claimed as a
verified success. No exported file or folder is automatically opened.

Extraction produces inert snapshots only. It is not a completed profile restore or automatic draft
import. Visual, keyboard, scaling and real window-close behavior still need interactive validation.

## Read-only local note history

Open **Secondary actions → Revision history** to browse saved revisions from this device without
saving, capturing or replacing the draft currently open. Older pages replace the displayed page;
Refresh returns to recent revisions. Recording times include the local UTC offset and are not a
claim about original server edit times.

The selectable Markdown preview is plain text, with inactive links, omitted embedded image data and
an explicit 128 KiB limit. Sources and private progress remain in the revision but are excluded from
this preview. A format/size that cannot be rendered is reported as unavailable. Closing waits for
pending reads. There is no restore/apply/history-export command or automatic retention cleanup. Real
keyboard/focus, scaling and dialog rendering remain unqualified. See the
[local history contract](src/StudyDesk.Desktop.Core/Storage/README.md).

### Search result navigation

Enter in Find moves to the next literal match while keeping the query focused. The paper scrolls to
the selected text independently of editor focus. Shift+Enter moves backwards; Escape closes the form
without changing the note. Replacement keeps its existing single-Undo behavior.
