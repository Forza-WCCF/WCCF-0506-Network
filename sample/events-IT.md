# Eventi ed errori del launcher

## Eventi

| Riga del programma | Evento | Inglese | Italiano |
|---|---|---|---|
| `rooms` | `Rooms`: id, nome, giocatori, massimo | Rooms open: 3 / No room is open. | Stanze aperte: 3 / Nessuna stanza aperta. |
| `ready` | `Ready`: nodo, server, stanza, codice | Room open. Code: ROOMCODE / You are in the room. | Stanza aperta. Codice: ROOMCODE / Sei nella stanza. |
| `guest` | `Guest`: posto, entrato o uscito (solo host) | Player on seat 1 joined. / Player on seat 1 left. | Il giocatore al posto 1 è entrato. / Il giocatore al posto 1 è uscito. |
| `room` | `Room`: id, codice (solo host; il gioco continua) | The room has a new code: ROOMCODE | La stanza ha un nuovo codice: ROOMCODE |
| `error` | `Error`: codice, dettaglio | vedi sotto | vedi sotto |
| `stopped` | `Stopped`: codice di uscita | Online play has ended. | Il gioco online è terminato. |

Gli eventi e i campi sconosciuti vengono ignorati: un programma più nuovo non blocca un Hub più vecchio.

## Errori

`ErrorText(code, italian)` restituisce questi testi. Per `missing_file`, `edited_server`, `config` e `io` mostra anche il dettaglio: dice quale file. Un codice sconosciuto dà un testo generico che contiene il codice.

| Codice | Quando | Inglese | Italiano |
|---|---|---|---|
| `usage` | argomenti sbagliati o mancanti | The Hub and the online program do not match. Install the latest Hub. | L'Hub e il programma online non corrispondono. Installa l'ultima versione dell'Hub. |
| `missing_file` | manca la cartella del gioco o un file del server (dettaglio: quale) | A game file is missing. | Manca un file del gioco. |
| `edited_server` | OSPITA: un file del server non è l'originale, e l'originale non c'è nemmeno in `Studio\Originali\` (dettaglio: quale) | A server file is not the original. Go back to the normal calendar, or restore the original game in Player Studio, then host again. | Un file del server non è l'originale. Torna al calendario normale, oppure ripristina il gioco originale in Player Studio, poi ospita di nuovo. |
| `already_running` | un server 2005-06, oppure OSPITA o ENTRA di questo programma, è già attivo | A WCCF 2005-06 server or online game is already open on this PC. Close it, then try again. | Su questo PC c'è già un server o un gioco online di WCCF 2005-06 aperto. Chiudilo, poi riprova. |
| `already_hosting` | il server delle stanze ha già una stanza attiva di questo host | The room server still shows an open room for this PC. Wait a minute, then host again. | Per il server delle stanze questo PC ha ancora una stanza aperta. Aspetta un minuto, poi ospita di nuovo. |
| `config` | `wccfd.conf` o `control.conf` non è come previsto | A game server settings file was not recognised. | Un file di configurazione del server di gioco non è stato riconosciuto. |
| `io` | errore di lettura o scrittura (dettaglio: quale file) | A file could not be read or written. Check the free disk space and the folder's permissions. | Impossibile leggere o scrivere un file. Controlla lo spazio libero e i permessi della cartella. |
| `tunnel` | la connessione non si è potuta creare | The online connection could not start. Check your internet connection. | Impossibile avviare la connessione online. Controlla la connessione a internet. |
| `seat_taken` | l'host non ha posti liberi, anche se il server delle stanze ne ha dato uno | The host has no free seat for you. Try again later, or join another room. | L'host non ha un posto libero per te. Riprova più tardi o entra in un'altra stanza. |
| `host_unreachable` | l'host non risponde o rifiuta | The host does not answer. The host may have closed the game. | L'host non risponde. Potrebbe aver chiuso il gioco. |
| `host_lost` | dopo `ready`: l'host si è fermato (subito), o il collegamento è mancato per 80 s | The connection to the host was lost. The host may have closed the game. | La connessione con l'host si è interrotta. L'host potrebbe aver chiuso il gioco. |
| `server_start` | il server si è chiuso o non è partito in 60 s | The game server did not start. | Il server di gioco non si è avviato. |
| `server_stopped` | dopo `ready`: il server di gioco si è chiuso o non risponde più | The game server has stopped, so the room is closed. Host again to go on. | Il server di gioco si è fermato e la stanza è chiusa. Ospita di nuovo per continuare. |
| `lobby_unreachable` | il server delle stanze non risponde | The room server does not answer. Try again later. | Il server delle stanze non risponde. Riprova più tardi. |
| `lobby_old` | il server delle stanze non conosce le stanze 2005-06 | The room server does not support WCCF 2005-06 yet. | Il server delle stanze non supporta ancora WCCF 2005-06. |
| `lobby_busy` | troppe richieste da questo indirizzo | The room server got too many requests from your connection. Try again in a moment; after several wrong codes, in 10 minutes. | Il server delle stanze ha ricevuto troppe richieste dalla tua connessione. Riprova tra poco; dopo vari codici sbagliati, tra 10 minuti. |
| `lobby` | una risposta senza senso, o la stanza persa prima di `ready` | The room server gave an unexpected answer. Try again. | Il server delle stanze ha dato una risposta inattesa. Riprova. |
| `not_in_room` | l'host non trova questo ospite nella stanza | The host did not find you in the room. Join again from the room list or with the code. | L'host non ti ha trovato nella stanza. Entra di nuovo dall'elenco o con il codice. |
| `room_full` | nessun posto libero | That room is full. | Quella stanza è piena. |
| `room_closed` | la stanza non c'è più, o nessuna ha quell'id o codice | That room is closed, or the code is wrong. | Quella stanza è chiusa, oppure il codice è sbagliato. |
| `cannot_start` | **dalla classe:** il programma manca o è bloccato | The online program could not start. Check that wccf0506-link.exe is installed. | Impossibile avviare il programma online. Controlla che wccf0506-link.exe sia installato. |
| `link_died` | **dalla classe:** si è chiuso senza una riga `error` | The online program closed unexpectedly. | Il programma online si è chiuso all'improvviso. |
| `bad_answer` | **dalla classe:** `ready` senza nodo o server validi | The online program gave an answer the Hub does not understand. Install the latest Hub. | Il programma online ha dato una risposta che l'Hub non capisce. Installa l'ultima versione dell'Hub. |
