# Launcher events and errors

## Events

| Line from the program | Event | English | Italian |
|---|---|---|---|
| `rooms` | `Rooms`: id, name, players, max | Rooms open: 3 / No room is open. | Stanze aperte: 3 / Nessuna stanza aperta. |
| `ready` | `Ready`: node, server, room, code | Room open. Code: ROOMCODE / You are in the room. | Stanza aperta. Codice: ROOMCODE / Sei nella stanza. |
| `guest` | `Guest`: seat, joined or left (host only) | Player on seat 1 joined. / Player on seat 1 left. | Il giocatore al posto 1 è entrato. / Il giocatore al posto 1 è uscito. |
| `room` | `Room`: id, code (host only; the game goes on) | The room has a new code: ROOMCODE | La stanza ha un nuovo codice: ROOMCODE |
| `error` | `Error`: code, detail | see below | see below |
| `stopped` | `Stopped`: exit code | Online play has ended. | Il gioco online è terminato. |

Unknown events and fields are ignored, so a newer program does not break an older Hub.

## Errors

`ErrorText(code, italian)` returns these texts. Show the detail too for `missing_file`, `edited_server`, `config` and `io`: it says which file. An unknown code gives a general text with the code in it.

| Code | When | English | Italian |
|---|---|---|---|
| `usage` | wrong or missing arguments | The Hub and the online program do not match. Install the latest Hub. | L'Hub e il programma online non corrispondono. Installa l'ultima versione dell'Hub. |
| `missing_file` | game folder or a server file missing (detail: which) | A game file is missing. | Manca un file del gioco. |
| `edited_server` | HOST: a server file is not the original, and `Studio\Originali\` has no original either (detail: which) | A server file is not the original. Go back to the normal calendar, or restore the original game in Player Studio, then host again. | Un file del server non è l'originale. Torna al calendario normale, oppure ripristina il gioco originale in Player Studio, poi ospita di nuovo. |
| `already_running` | a 2005-06 server, or this program's HOST or JOIN, already runs | A WCCF 2005-06 server or online game is already open on this PC. Close it, then try again. | Su questo PC c'è già un server o un gioco online di WCCF 2005-06 aperto. Chiudilo, poi riprova. |
| `already_hosting` | the room server has a live room for this host | The room server still shows an open room for this PC. Wait a minute, then host again. | Per il server delle stanze questo PC ha ancora una stanza aperta. Aspetta un minuto, poi ospita di nuovo. |
| `config` | `wccfd.conf` or `control.conf` not as expected | A game server settings file was not recognised. | Un file di configurazione del server di gioco non è stato riconosciuto. |
| `io` | a file could not be read or written (detail: which) | A file could not be read or written. Check the free disk space and the folder's permissions. | Impossibile leggere o scrivere un file. Controlla lo spazio libero e i permessi della cartella. |
| `tunnel` | the connection could not be set up | The online connection could not start. Check your internet connection. | Impossibile avviare la connessione online. Controlla la connessione a internet. |
| `seat_taken` | the host has no free seat, although the room server gave one | The host has no free seat for you. Try again later, or join another room. | L'host non ha un posto libero per te. Riprova più tardi o entra in un'altra stanza. |
| `host_unreachable` | no answer from the host, or it refused | The host does not answer. The host may have closed the game. | L'host non risponde. Potrebbe aver chiuso il gioco. |
| `host_lost` | after `ready`: the host stopped (at once), or the link stayed down for 80 s | The connection to the host was lost. The host may have closed the game. | La connessione con l'host si è interrotta. L'host potrebbe aver chiuso il gioco. |
| `server_start` | the server ended, or was not up in 60 s | The game server did not start. | Il server di gioco non si è avviato. |
| `server_stopped` | after `ready`: the game server ended or no longer listens | The game server has stopped, so the room is closed. Host again to go on. | Il server di gioco si è fermato e la stanza è chiusa. Ospita di nuovo per continuare. |
| `lobby_unreachable` | no answer from the room server | The room server does not answer. Try again later. | Il server delle stanze non risponde. Riprova più tardi. |
| `lobby_old` | the room server does not know 2005-06 rooms | The room server does not support WCCF 2005-06 yet. | Il server delle stanze non supporta ancora WCCF 2005-06. |
| `lobby_busy` | too many requests from this address | The room server got too many requests from your connection. Try again in a moment; after several wrong codes, in 10 minutes. | Il server delle stanze ha ricevuto troppe richieste dalla tua connessione. Riprova tra poco; dopo vari codici sbagliati, tra 10 minuti. |
| `lobby` | an answer that makes no sense, or the room was lost before `ready` | The room server gave an unexpected answer. Try again. | Il server delle stanze ha dato una risposta inattesa. Riprova. |
| `not_in_room` | the host does not find this guest in its room | The host did not find you in the room. Join again from the room list or with the code. | L'host non ti ha trovato nella stanza. Entra di nuovo dall'elenco o con il codice. |
| `room_full` | no free seat | That room is full. | Quella stanza è piena. |
| `room_closed` | the room is gone, or no room has that id or code | That room is closed, or the code is wrong. | Quella stanza è chiusa, oppure il codice è sbagliato. |
| `cannot_start` | **from the class:** the program is missing or blocked | The online program could not start. Check that wccf0506-link.exe is installed. | Impossibile avviare il programma online. Controlla che wccf0506-link.exe sia installato. |
| `link_died` | **from the class:** it ended without an `error` line | The online program closed unexpectedly. | Il programma online si è chiuso all'improvviso. |
| `bad_answer` | **from the class:** `ready` without a usable node or server | The online program gave an answer the Hub does not understand. Install the latest Hub. | Il programma online ha dato una risposta che l'Hub non capisce. Installa l'ultima versione dell'Hub. |
