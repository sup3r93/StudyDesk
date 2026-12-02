# StudyDesk Personal Core

[English](README.md)

Questa libreria autonoma .NET 10 implementa attività personali, eventi di calendario ed esami in
`personal-study.sqlite3`. L'host passa la cartella dati applicativa esistente a
`PersonalStudyStore(string dataDirectory, TimeProvider? timeProvider = null)`. Non servono nuove
variabili d'ambiente. La cartella deve essere assoluta, priva di segmenti di risalita e di passaggi
attraverso reparse point. Il database personale fisso è separato da `workspace.sqlite3`, dai DTO
condivisi delle pagine e dal protocollo server.

L'interfaccia desktop usa questa libreria per tutti e tre gli strumenti. È implementato un contratto
privato facoltativo fra dispositivi del proprietario; la sincronizzazione delle pagine non
trasferisce questi record. Il primo collegamento richiede accesso owner personale verificato e
consenso esplicito, senza account centrale o servizio ospitato dal progetto. Vedi il
[protocollo personale](../../../docs/PERSONAL_SYNC_DESIGN.md) per API, migrazione e limiti. I
riepiloghi del libretto restano indicativi, non calcoli accademici approvati da un ateneo.

## API pubbliche

| Operazione                                                     | Contratto                                                                                                                                                                                         |
| -------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `InitializeAsync`                                              | Crea lo schema offline 1 o riconosce lo schema 2 già migrato esplicitamente; non migra automaticamente i dati v1.                                                                                 |
| `SaveTaskAsync(PersonalTaskDraft, expectedVersion)`            | La versione 0 crea; un record esistente richiede la propria versione corrente esatta. Date e transizioni di completamento/riapertura sono assegnate nella transazione.                            |
| `SaveEventAsync(PersonalCalendarDraft, expectedVersion)`       | Applica lo stesso controllo CAS a un intervallo di sole date o a orari con fuso esplicito.                                                                                                        |
| `SaveExamAsync(PersonalExamDraft, expectedVersion)`            | Applica lo stesso controllo CAS ai dati d'esame inseriti esplicitamente.                                                                                                                          |
| `GetTaskAsync`, `GetEventAsync`, `GetExamAsync`                | Restituisce una copia immutabile tipizzata, incluso il cestino, oppure null. Un'identità di tipo diverso è rifiutata.                                                                             |
| `GetTasksAsync`, `GetEventsAsync`, `GetExamsAsync`             | Restituisce i record attivi; `includeTrashed: true` comprende il cestino reversibile.                                                                                                             |
| `SetTaskTrashAsync`, `SetEventTrashAsync`, `SetExamTrashAsync` | Richiede la versione corrente e conserva contenuti/revisioni. Prima di modificare contenuti nel cestino occorre ripristinarli. Non implementa eliminazione definitiva o conservazione a scadenza. |
| `GetTaskHistoryAsync`                                          | Restituisce tutti i completamenti e le riaperture confermati; la riapertura azzera solo la data di completamento corrente.                                                                        |
| `GetRevisionsAsync`                                            | Restituisce snapshot JSON locali completi e immutabili per il recupero, contenenti dati personali.                                                                                                |
| `GetExamSummaryAsync`                                          | Ricalcola il riepilogo indicativo dagli esami attivi persistiti.                                                                                                                                  |
| `PersonalQueries.Tasks`                                        | Filtra e ordina gli snapshot senza modificare lo stato delle attività.                                                                                                                            |
| `PersonalQueries.EventsOnDate`                                 | Usa estremi di sole date per gli eventi a giornata intera e un fuso di visualizzazione esplicito per gli eventi con orario.                                                                       |
| `PersonalQueries.Exams`                                        | Ricalcola un riepilogo dalle versioni attive più recenti fornite.                                                                                                                                 |

Le operazioni dello store accettano token di annullamento. Le scritture obsolete generano
`DBConcurrencyException`; gli input non validi generano un'eccezione di argomento; i contratti
persistiti corrotti o non supportati generano `InvalidDataException`. Attendere le operazioni
accettate prima di disporre lo store. L'host deve tradurre gli errori tecnici nell'interfaccia senza
esporre gli snapshot personali nei dati diagnostici.

## Attività e calendario

Le attività contengono titolo obbligatorio, note testuali, priorità `None/Low/Medium/High`, scadenza
facoltativa `DateOnly` e stato `Open/Completed`. La data di completamento è UTC. Modificare
un'attività completata conserva tale data; riaprirla la azzera mantenendo lo storico delle
transizioni.

`AllDaySchedule(Start, EndExclusive)` contiene solo date e richiede un intervallo crescente.
`TimedSchedule(LocalStart, LocalEnd, TimeZoneId, StartOffset, EndOffset)` richiede orari locali con
tipo unspecified. Devono crescere sia l'intervallo locale sia quello UTC risultante. Le nuove
scritture usano le regole `TimeZoneInfo` installate per identificativi IANA o Windows: i buchi
dell'ora legale sono rifiutati, gli orari ripetuti richiedono offset validi scelti esplicitamente e
gli altri offset forniti devono corrispondere alle regole effettive. Lo store non sposta
automaticamente un orario non valido. In lettura conserva offset e istanti UTC salvati anche se le
regole installate cambiano o il vecchio fuso non è più disponibile. La modifica richiede comunque un
fuso disponibile e regole correnti valide. Gli eventi di sole date non acquisiscono istanti UTC.

Titoli e identificativi di fuso sono limitati a 200 unità UTF-16, le note a 10.000 e ogni snapshot
persistito a 128 KiB UTF-8. Unicode o controlli non validi, enum sconosciuti, proprietà JSON
duplicate, campi mancanti o sconosciuti, date non valide e versioni di formato non supportate sono
rifiutati.

## Calcoli indicativi del libretto

I CFU sono decimali positivi espliciti. `Passed` richiede un voto da 18 a 30 e partecipa alla media
indicativa. La lode richiede 30 e non inventa un voto 31. `PassFail` non ha voto. `Recognized` può
avere un voto esplicito, ma `IncludeRecognizedInAverage` è false per impostazione iniziale e
richiede un voto quando selezionato. `Planned` e `Failed` non assegnano CFU acquisiti e non hanno
voto.

I CFU acquisiti comprendono i record attivi superati, con idoneità e riconosciuti. La media
ponderata è la somma dei prodotti voto × CFU inclusi divisa per i CFU inclusi, senza arrotondamenti
intermedi. Se il denominatore è vuoto restituisce null. L'aritmetica è controllata: totali non
rappresentabili come decimal generano un errore anziché risultati inventati. Modifica, cestino e
ripristino cambiano i riepiloghi successivi. Sono calcoli indicativi dell'applicazione, non
regolamenti ufficiali d'ateneo.

## Persistenza e verifica

SQLite usa WAL, sincronizzazione FULL, chiavi esterne e scritture transazionali di record, revisioni
e transizioni. Condizioni CAS SQL e una transazione di scrittura immediata proteggono istanze
indipendenti. Ogni modifica riuscita incrementa la versione locale e conserva una revisione completa
per il recupero. Le letture richiedono la versione JSON/schema supportata esatta. Non sono presenti
pulizie automatiche o scadenze di conservazione simulate.

Il progetto di test è `desktop/tests/StudyDesk.Personal.Tests/StudyDesk.Personal.Tests.csproj`. Le
prove non visive coprono persistenza al riavvio, scrittori concorrenti, rollback SQL reale dopo
l'aggiornamento del record, rifiuto di percorsi/database estranei, contratti rigorosi, cestino
reversibile, storico delle attività, buchi/ripetizioni dell'ora legale a Roma, estremi di sole date
e riepiloghi ricalcolati dai CFU. Usano cartelle temporanee trasparenti con dati sintetici e non
aprono WPF, Chromium o altre finestre.

## Letture persistite con limiti

Liste, record singoli, revisioni e timestamp delle transizioni verificano tipo SQLite e dimensioni
fisiche prima di richiedere i byte nello stesso snapshot. Il decoder rigoroso rispetta la codifica
UTF-8/UTF-16le/UTF-16be esistente; restano limiti logici UTF-8 di 128 KiB per snapshot e 64 byte per
timestamp dello storico. Testo valido, UTC e spazi del JSON originale sono conservati. Dati
malformati, sovradimensionati o di tipo errato vengono rifiutati senza riscrivere o azzerare
l'archivio. Le letture usano transazioni deferred e le modifiche mantengono la propria transazione.
Il limite è per record, non per intero archivio o heap nativo SQLite. Schema e formato restano 1:
questa modifica non attiva sincronizzazione o migrazione personali.

L'unica referenza aggiunta è al progetto StudyDesk.Contracts già esistente, per la policy BCL
originale, senza librerie esterne nuove. Il comportamento SQLite è descritto nelle
[regole CAST ufficiali](https://sqlite.org/lang_expr.html#castexpr).
