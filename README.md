<div align="center">

<img src="src/IPTVISION/Assets/logo.png" width="96" alt="Logo D Vision" />

# D Vision

**Lettore IPTV per Windows, Android e Android TV: leggero e veloce, pensato per guardare la TV dal PC, dal telefono o dal divano.**

TV in diretta, film e serie da un account Xtream Codes, con guida TV, ricerca vocale e una modalità TV da usare con controller o telecomando.

[![Ultima versione](https://img.shields.io/github/v/release/carellice/IPTVISION?label=versione&color=3D7BFF)](https://github.com/carellice/IPTVISION/releases/latest)
[![Download](https://img.shields.io/github/downloads/carellice/IPTVISION/total?label=download&color=00C2FF)](https://github.com/carellice/IPTVISION/releases)
![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)
![Android 7+](https://img.shields.io/badge/Android%20%2F%20TV-7%2B-3DDC84)
![.NET 8](https://img.shields.io/badge/.NET-8-512BD4)

### [⬇ Scarica l'ultima versione](https://github.com/carellice/IPTVISION/releases/latest)

<img src="docs/screenshots/principale.png" alt="Finestra principale di D Vision" />

</div>

---

## Perché D Vision

Molti guardano i canali del digitale terrestre in streaming perché non hanno l'antenna collegata alla TV. D Vision serve proprio a questo: apri il programma e il canale riparte da dov'eri rimasto. Cambi canale con le frecce e la riproduzione si riprende da sola se la connessione salta.

- **Fluido:** motore video libVLC con decodifica hardware. Mentre guarda, il programma usa circa l'1–2% della CPU.
- **Affidabile:** se un flusso si blocca o si interrompe, D Vision lo riapre in automatico, aspettando un po' di più a ogni tentativo.
- **Semplice:** inserisci server, utente e password, oppure incolla il link M3U, e la lista è pronta.

> D Vision è solo un lettore e non contiene canali. Va usato con un servizio IPTV a cui si ha diritto di accedere.

## D Vision nel browser e server di casa (CasaOS)

D Vision si può installare anche sul proprio server di casa (CasaOS, Raspberry Pi o qualsiasi Linux con Docker):

- dal telefono o dal PC si usa **nel browser**, uguale all'app Android, con un account per ogni persona di casa;
- le app di Android e Windows si collegano al server da **Impostazioni → Server di casa**: l'account IPTV resta sul server e preferiti e "Continua a guardare" sono gli stessi su ogni dispositivo. Dentro casa basta l'indirizzo IP del server, fuori casa si usa Tailscale;
- nelle app canali, film e serie arrivano sempre dal provider direttamente sul dispositivo (flusso diretto), mentre il server resta per liste, preferiti, "La mia lista", playlist e "Continua a guardare";
- se all'apertura il server non risponde compare **Server non raggiungibile**: l'avviso non si chiude, sparisce da solo appena il server torna. Nel frattempo si possono guardare solo i titoli scaricati (Windows, telefoni e tablet Android).

```bash
curl -fsSL https://raw.githubusercontent.com/carellice/IPTVISION/main/PWA/casaos/installa.sh | sudo bash
```

Dettagli in [PWA/README.md](PWA/README.md).

## Funzioni

### 📺 TV in diretta
- Prima scegli la categoria, poi il canale. Ci sono anche i Preferiti e l'elenco Tutti. Con **Elenco unico dei canali** si parte da Tutti, e le categorie restano a portata nel menu.
- In quale categoria della lista si trova un canale: tienilo premuto (Android, PWA), clic destro (Windows, sull'elenco dei canali). Dallo stesso avviso lo aggiungi o lo togli dai preferiti.
- La guida TV indica il programma in onda e il successivo, con una barra di avanzamento. La guida viene da `xmltv.php`, oppure da `get_short_epg` se la prima non c'è.
- Cambi canale con le frecce, con PagSu/PagGiù o digitando il numero. Backspace torna al canale visto prima.
- Le righe tipiche dei canali 576i/1080i del digitale vengono tolte in automatico (deinterlacciamento).
- La lista canali è salvata sul PC: anche se il server è lento all'avvio, la visione parte subito.
- Se un canale è pubblicato in più qualità ("Rai 1 FHD", "Rai 1 HD", "Rai 1 4K"...) compare una volta sola, "Rai 1". Se il flusso si blocca e parte la riconnessione, D Vision passa da solo a un'altra qualità dello stesso canale.
- Con **Un canale per tutte le qualità** (Impostazioni → TV in diretta, accesa di base) la qualità si sceglie anche a mano nel player, dal menu di audio e sottotitoli. Spenta, ogni qualità ("Rai 1 FHD", "Rai 1 HD"...) resta un canale a sé.
- **Playlist di canali**: oltre ai preferiti, il pulsante **Playlist** nella scheda di un canale (nel browser e su Windows anche nella sua anteprima e nell'elenco) lo mette in una o più playlist col nome che vuoi: canali di tutti i giorni, Calcio, Notizie… Ognuna ha la sua riga in **Canali live** e in **Il mio D Vision**, si apre dalle **Categorie** come una categoria qualsiasi, e da lì i canali si scorrono nel player. Con il server di casa sono le stesse su ogni dispositivo.
- **Visto, da vedere, da rivedere**: ogni film, serie ed episodio si può anche segnare a mano, col pulsante **Segna come** della sua scheda. Un episodio si segna tenendolo premuto (col mouse anche col tasto destro, sulla TV con OK tenuto premuto). **Visto** vale come averlo guardato: per una serie tutti gli episodi, e **Continua a guardare** la ripropone quando ne esce uno nuovo. **Da vedere** lo mette in **La mia lista**, da capo se era già visto. **Da rivedere** ha la sua riga in **Il mio D Vision** e il titolo ne esce da solo quando lo si finisce di nuovo; un episodio da rivedere si vede segnato nell'elenco della serie. Con il server di casa valgono su ogni dispositivo; sui titoli di Jellyfin ci sono i primi due.

### 🎬 Film e serie TV
- Locandine, categorie, anno e voto.
- **Collezioni**: in Home, Film, Serie e Jellyfin una riga raccoglie le saghe di TMDB (Harry Potter, Hunger Games, Rocky, Fantozzi…) e gli universi e gli studi (Marvel Cinematic Universe, Universo DC, Classici Disney, Pixar, DreamWorks), coi titoli dal primo uscito. Ci sono solo quelle di cui hai almeno due titoli; **Vedi tutto** le elenca dalla A alla Z. Si trovano anche da **Cerca**, per nome o per iniziali («mcu»), prima degli altri risultati e con un bordo acceso; scrivendo «collezioni» escono tutte. Si aggiornano una volta a settimana e, come le classifiche, nel browser vogliono la chiave TMDB.
- **Trama completa**: se il provider la taglia ("…") D Vision mostra quella intera di TMDB. Le trame lunghe di episodi e programmi si aprono con **Altro**; in TV c'è **Trama completa e altre info** nella scheda, e su un episodio o un programma la freccia destra apre il suo testo intero.
- Il pulsante **Categoria** nella scheda di un film o di una serie dice in quale categoria della lista si trova (tutte, se le sue versioni stanno in categorie diverse).
- Se interrompi un film o un episodio, la volta dopo riparte da lì. La sezione **Continua a guardare** raccoglie tutto quello che hai lasciato a metà. Quando un episodio è praticamente finito (più o meno da quando compare **Prossimo episodio**) la serie passa all'episodio successivo, da iniziare; se hai visto l'ultimo uscito sparisce, e torna da sola quando esce il prossimo. Tenendo premuto un titolo (col mouse anche col tasto destro, sulla TV con OK tenuto premuto) lo togli da lì.
- Per le serie: stagioni ed episodi, con quelli già visti segnati. Nel player, in basso, ci sono i pulsanti per l'episodio precedente e il prossimo. **Prossimo episodio** compare da solo a 3 minuti dalla fine (più tardi negli episodi brevi: circa un minuto e mezzo su 22); usandolo, l'episodio risulta visto. Alla fine parte comunque il successivo dopo 10 secondi, e puoi annullarlo.
- Mentre scegli un altro punto del film (con le frecce sulla TV, trascinando la barra altrove) una piccola **anteprima** mostra il fotogramma a cui stai andando; finché non confermi il film aspetta, e **Indietro** lo riprende da dov'era.
- Se lo stesso titolo è pubblicato più volte (per esempio in FHD e in 4K), nelle liste compare una volta sola con l'indicazione "2 versioni". Con **Qualità automatica** accesa (Impostazioni → Riproduzione) parte da sola la versione che la connessione regge; spenta, prima di ogni film, episodio o canale in più qualità D Vision chiede quale: una di quelle che ci sono, oppure **Automatica**, che la sceglie dalla velocità della connessione. Passando da un canale o da un episodio all'altro con i pulsanti del player resta la qualità scelta, senza richiederla. Se il flusso si blocca passa da solo a un'altra versione, dallo stesso punto (per le serie, allo stesso episodio delle altre versioni). La misura della velocità vale 5 minuti, così i titoli e i canali dopo il primo partono subito; con il server di casa l'avviso mostra sia la velocità del server sia quella del dispositivo ("Server 80 · qui 45 Mb/s").
- **La mia lista** e **playlist**: il **+** mette un film o una serie in "La mia lista"; **tenendolo premuto** (su Windows anche col clic destro, in TV con OK tenuto premuto o il tasto Menu) si sceglie in quali playlist metterlo, o se ne crea una nuova col nome che vuoi: Marvel, Horror, Film da vedere insieme… Un titolo può stare in più playlist. In **Il mio D Vision** sotto **La mia lista** ogni playlist ha la sua riga, dove la matita la rinomina o la elimina, e in fondo **Altri titoli** raccoglie quelli che non stanno in nessuna playlist, così nessuno si vede due volte; un titolo finito esce da "La mia lista" ma resta nelle playlist. Con il server di casa sono le stesse su ogni dispositivo.
- **Visti**: i film e le serie finiti di guardare hanno una pagina tutta loro, come un album di ricordi: mese per mese, dall'ultimo visto. Quelli visti prima di questa versione, di cui non si conosce il giorno, stanno in fondo divisi per decennio di uscita. La casella in alto trova un titolo mentre lo scrivi, anche con un pezzo del nome e senza accenti; **Film** e **Serie** restringono l'elenco. È una voce della barra in alto; sul telefono si apre da **Il mio D Vision**. In TV il pulsante **Cerca tra i visti** apre **Cerca** già limitata a loro. I titoli visti su Jellyfin restano nella sua pagina.
- **Continua a guardare** si aggiorna ogni volta che apri film e serie: con il server di casa arrivano subito anche i titoli lasciati a metà sugli altri dispositivi.
- I film e le serie nuovi si cercano da soli, in sottofondo, quando entri nell'app (al massimo una volta l'ora): intanto usi la lista salvata, e i titoli nuovi si aggiungono senza avvisi. Con **Aggiorna** li cerchi subito e D Vision ti dice quanti sono.
- **Mi sento fortunato** (il pulsante 🎲 accanto a "Cosa guardo?", nella ricerca): scegli film o serie e da che anno in poi, e D Vision ne estrae uno a caso, prima tra quelli che non hai mai visto. **Un altro** rifà l'estrazione.

### 🪼 Jellyfin
Se hai già un server [Jellyfin](https://jellyfin.org), i suoi film e le sue serie si guardano da D Vision, in una pagina **Jellyfin** tutta loro con lo stesso aspetto del resto dell'app. D Vision è solo un client: le librerie restano sul tuo server Jellyfin, che si gestisce da lì come sempre.

- Si collega da **Impostazioni → Account e server → Jellyfin** con indirizzo, nome utente e password. La password serve solo per entrare e non viene salvata. Finché non è collegato, della pagina non c'è traccia.
- **Continua a guardare**, **La mia lista** (i preferiti di Jellyfin), titoli aggiunti di recente, una riga per ogni libreria e per i generi principali; ogni libreria si apre in una griglia da ordinare. Una serie tolta da **Continua a guardare** torna quando ne guardi un altro episodio, anche se Jellyfin continua a consigliarla.
- Episodi con stagioni e **Speciali**, titoli simili, tracce audio e sottotitoli (anche quelli in un file a parte), con le lingue scelte in Jellyfin.
- Il punto a cui sei arrivato, i titoli visti e i preferiti stanno in Jellyfin: li ritrovi in ogni app che lo usa.
- La ricerca mostra anche i titoli di Jellyfin, a parte da quelli della lista.
- Con il **server di casa** ogni profilo ha il suo Jellyfin, con la sua utenza: si collega una volta entrando in quel profilo e la pagina compare su tutti i dispositivi dove lo si usa, mentre gli altri profili non la vedono finché non collegano il loro. Funziona anche fuori casa, perché tutto passa dal server. Serve il server 2.59.0 o successivo.

Serve Jellyfin 10.9 o successivo. I titoli di Jellyfin non si scaricano e non entrano nelle playlist.

### ⬇️ Download per guardare offline (Windows e telefoni Android)
Film ed episodi si possono scaricare e guardare senza connessione, per esempio in viaggio.
- **Android (telefoni e tablet):** nella scheda di un film premi **Scarica**; in una serie c'è il pulsante accanto a ogni episodio e **Scarica la stagione**. La sezione **Download** mostra avanzamento, spazio occupato e libero; da lì li guardi o li elimini. I download continuano anche ad app chiusa e a schermo spento, con l'avanzamento nelle notifiche (da Android 13 l'app chiede il permesso al primo download), e di base partono solo col Wi-Fi: si cambia in **Altro → Download**. Su Android TV la funzione non c'è.
- **Windows:** **Scarica** nella scheda di un film o di una serie (oppure tasto **D**), clic destro su un episodio; nel dettaglio di una serie c'è **Scarica la stagione**. Il pulsante ⬇ in alto apre il pannello **Download**, con il pulsante per aprire la cartella `Video\IPTVISION`. Se la connessione cade il download riprende da dove era arrivato, anche alla riapertura dell'app.
- Molti servizi IPTV mandano veloce solo la prima parte del file, per esempio il 20%, poi rallentano: quando la velocità crolla D Vision chiede il resto con una connessione nuova e riparte veloce.
- Si scarica un file alla volta, gli altri aspettano in coda: molti servizi IPTV accettano una sola connessione per account. Per lo stesso motivo, mentre scarichi la TV in diretta potrebbe non partire.
- Un titolo scaricato si apre sempre dal file, anche dalle liste normali, e la posizione di ripresa è la stessa della versione in streaming.

### 🗂️ Categorie, in ordine
La pagina **Categorie** chiede se vuoi film, serie o canali e mostra le categorie di quello che hai scelto (film e serie dalla A alla Z, i canali nell'ordine della lista). C'è su Windows, web, telefoni, tablet e TV.

Su telefoni e tablet i canali sono sempre a **griglia**; su PC si può scegliere anche l'**elenco**. Ogni sezione si può **ordinare** per nome (A-Z o Z-A), numero di canale, anno, voto o film aggiunti di recente. La scelta resta salvata per ogni sezione.

### ⚙️ Impostazioni
Su Windows la pagina è quella del browser: **Account e server** (liste IPTV, server di casa, dispositivi collegati, profili), **Opzioni**, tasti e versione. In più ci sono le voci che esistono solo sul PC: modalità TV, decodifica, buffer di rete e aggiornamenti.

Sugli altri dispositivi le impostazioni hanno le stesse sezioni, nello stesso ordine: **Account**, **Server di casa**, **TV in diretta**, **Riproduzione**, **Film e serie**, **Contenuti**, **Aspetto** e **App** (versione, aggiornamenti, cache). In cima ci sono i pulsanti che portano dritti a ogni sezione, anche col telecomando.

### 📲 Copia la configurazione dal telefono
Sulla TV e sul PC non serve scrivere server e password col telecomando:

1. alla prima apertura, o in **Impostazioni → Account e server** (sulla TV e su Windows), scegli **Copia dal telefono**: compare un codice QR;
2. inquadralo con la fotocamera del telefono o del tablet Android dove D Vision è già configurata, sulla stessa rete Wi-Fi, e tocca **Copia da questo telefono**;
3. conferma con **Invia**.

Si copiano il collegamento al server di casa (ogni dispositivo riceve un accesso suo, che si può togliere dall'elenco dei dispositivi) oppure le liste IPTV con le password, la chiave TMDB e Jellyfin, più le opzioni dei canali. Senza server di casa, preferiti e "Continua a guardare" restano quelli di ogni dispositivo. I dati passano direttamente da un dispositivo all'altro dentro la rete di casa, senza cifratura: usalo su una rete di cui ti fidi. La prima volta Windows può chiedere di consentire a D Vision l'accesso alla rete.

### 🙈 Nascondi XXX
Nelle impostazioni (su Windows e Android) c'è **Nascondi XXX**: spariscono tutte le categorie che hanno "XXX" nel nome, in TV in diretta, film e serie, insieme al loro contenuto, che non compare più nemmeno in **Tutti** e nella ricerca. Non distingue maiuscole e minuscole ed è spenta di base; spegnendola torna tutto com'era.

### 🛡️ Solo con VPN
Se sullo stesso dispositivo c'è [D Net](https://github.com/carellice/Vuppienne), in **Impostazioni → Opzioni** (Windows, Android e Android TV) compare **Solo con VPN**, spenta di base. Accesa, D Vision si collega solo mentre D Net tiene accesa Surfshark o Proton VPN (Tailscale da solo non conta). A VPN spenta un avviso copre tutto: si può solo aprire D Net o andare nelle impostazioni a spegnere la funzione. Se la VPN cade mentre guardi qualcosa il video si ferma subito e i download aspettano; quando torna, riparte tutto da solo.

Su Android serve D Net 0.19.0 o più recente. Nel browser la funzione non c'è: una pagina web non può sapere se la VPN è accesa.

### 👥 Profili (server di casa)
Con il server di casa, in **Impostazioni → Profili** (nel browser, su Windows e nell'app Android) si creano più profili sullo stesso account, come su Netflix: ognuno ha un nome, un PIN facoltativo di 4 cifre e i suoi preferiti, **Continua a guardare**, **La mia lista**, le playlist e il collegamento a **Jellyfin**; nel browser e su Windows anche **Nascondi XXX**. Con più di un profilo, all'apertura compare **Chi guarda?**. Il PIN si conferma da solo appena scritta la quarta cifra, senza Invio. I dati di prima restano nel profilo principale, che non si può eliminare. La scelta compare su tutte le app: browser, Windows, telefono, tablet e TV.

Ogni profilo può avere un'**immagine** scelta fra più di 200 personaggi, divisi per film, serie o saga, più i **D Vision Esclusivi**. Si cambia da qualsiasi dispositivo (**Gestisci i profili** o **Modifica** nella scelta del profilo, la matita accanto al profilo sui TV) e compare da sola su tutti gli altri collegati al server. L'immagine di un profilo con PIN si cambia solo dopo essere entrati in quel profilo.

Per aggiungere immagini: una cartella per ogni gruppo, un file per ogni personaggio, poi `python scripts/avatars.py <cartella>`.

### 📋 Più liste IPTV
Si possono salvare più account Xtream Codes, ognuno con un nome a scelta (per esempio "Casa" o "Sport"). In **Impostazioni → Liste IPTV** (Windows, Android, browser) si vede per ogni lista la data di scadenza dell'abbonamento, se il provider la indica, e si passa dall'una all'altra senza riscrivere la password. **Aggiungi lista** apre la schermata di accesso; dopo **Esci dall'account** le liste salvate si scelgono con un clic. Con il **server di casa** collegato le liste sono quelle del server, uguali su tutti i dispositivi: quelle già salvate sul dispositivo si aggiungono al momento del collegamento e cambiare lista da un dispositivo la cambia per tutti.

### 🔎 Ricerca unica, anche a voce
Su Windows la ricerca è una pagina a sé su tutta la finestra (**Ctrl+F** o clic sulla casella in alto a sinistra; **Esc** torna indietro), come su Android. Cerca insieme tra canali, film e serie, oppure solo in uno dei tre (**Tutto**, **Canali**, **Film**, **Serie**, su ogni dispositivo; sulle TV i filtri sono sopra i risultati): i risultati sono raggruppati per tipo e non serve scrivere gli accenti. Il pulsante 🎤 o **Ctrl+M** attiva la digitazione vocale di Windows, che capisce l'italiano.

<img src="docs/screenshots/ricerca.png" alt="Ricerca unica" />

### 🛋️ Modalità TV
Un'interfaccia a schermo intero, uguale a quella dell'app per Android TV, da usare dal divano. La attivi con **Ctrl+T** o dalle Impostazioni, dove puoi anche far partire D Vision direttamente così.

- Menu in alto, copertina grande e righe che scorrono: il titolo scelto si allarga e mostra la trama.
- Si usa con le sole **frecce, Invio ed Esc**, quindi anche con un telecomando per PC.
- Funziona con i **controller Xbox** e con quelli compatibili XInput.

<img src="docs/screenshots/modalita-tv.png" alt="Modalità TV" />

| Controller | Tastiera / telecomando | Azione |
|---|---|---|
| Croce, levetta | Frecce | Muoversi |
| A | Invio | OK, apri |
| B, Back | Esc, Backspace | Indietro |
| X | Spazio | Pausa |
| Y | I | Info |
| LB / RB | PagGiù / PagSu | Sezione; mentre guardi, canale o episodio |
| LT / RT | − / + | Volume |
| Start | Menu | Torna alla visione |

### 🔄 Aggiornamenti automatici
All'avvio D Vision controlla se è uscita una nuova versione. Se c'è, la trovi in **Impostazioni → Aggiornamenti**: un clic la scarica e la installa, e il programma si riapre da solo. Account, preferiti e posizioni di visione restano dove sono.

## Installazione

1. Scarica `IPTVISION-Setup-x.y.z.exe` dalle [release](https://github.com/carellice/IPTVISION/releases/latest).
2. Avvialo. Non servono permessi di amministratore e non bisogna installare .NET.
3. Apri D Vision e inserisci i dati del tuo account Xtream Codes, oppure incolla il link M3U completo.

Il programma si installa in `%LOCALAPPDATA%\Programs\IPTVISION` e funziona su Windows 10 e 11 a 64 bit.

### Android e Android TV

Un solo APK per telefoni, tablet, Android TV, Google TV e box Android (Android 7 o successivo).

1. Scarica `IPTVISION-x.y.z.apk` dalle [release](https://github.com/carellice/IPTVISION/releases/latest). Su una TV puoi usare un'app come Downloader, oppure installarlo con `adb install`.
2. Aprilo e consenti l'installazione da origini sconosciute, se Android lo chiede.
3. Accedi con gli stessi dati di Windows.

Sul telefono si usa col dito: nel player trascinando in verticale a destra cambia il volume e a sinistra la luminosità; con **Gesti per volume e luminosità** spento nelle impostazioni ci sono invece i pulsanti Volume e Luminosità, che aprono uno slider. Nei film e negli episodi il doppio tocco a destra o a sinistra va avanti o indietro di 10 secondi, e ogni tocco in più ne aggiunge altri 10. Sulla TV basta il telecomando:

| Telecomando | Mentre guardi la TV | Mentre guardi film/episodi |
|---|---|---|
| ▲ / ▼, CH+ / CH− | Canale successivo / precedente | Avanti / indietro 1 min |
| ◀ / ▶ | Elenco canali / info | Indietro / avanti 10 s |
| OK | Comandi (pausa, canali, preferito, audio e sottotitoli) | Comandi |
| 0–9 | Vai al canale per numero | |
| Menu, pressione lunga | Aggiungi/togli dai preferiti | |
| Microfono | Ricerca vocale (sezione Cerca) | |

Anche l'app Android si aggiorna da sola: **Impostazioni → Aggiornamenti** scarica il nuovo APK dalle release e apre l'installazione.

## Scorciatoie da tastiera

| Tasto | Azione |
|---|---|
| Ctrl+1 / 2 / 3 | Sezione TV / Film / Serie TV |
| ↑ / ↓, PagSu / PagGiù | TV: canale successivo / precedente |
| 0–9 | Vai al canale per numero |
| Backspace | Canale visto prima; da film/serie torna alla TV |
| ← / → | TV: elenco dei canali / comandi |
| ← / → | Film/episodi: indietro / avanti 10 s |
| ↑ / ↓ | Film/episodi: avanti / indietro 1 minuto |
| + / −, rotella | Volume |
| PagSu / PagGiù, N | Episodio successivo / precedente |
| Home | Film/episodi: ricomincia dall'inizio |
| M | Muto |
| F, F11, doppio clic | Schermo intero (Esc per uscire) |
| L | Mostra/nascondi lista |
| I | Mostra o nasconde i comandi |
| P | Preferito |
| R, F5 | Ricarica canale |
| Spazio, clic sul video | Pausa e ripresa |
| Ctrl+F / Ctrl+R | Cerca / aggiorna lista |
| Ctrl+M | Ricerca vocale |
| Ctrl+T | Entra/esci dalla modalità TV |
| D | Scarica il film, la serie o l'episodio selezionato |
| Canc | Nel pannello Download: elimina o annulla |

## Dati e privacy

- La password è cifrata con DPAPI di Windows: può leggerla solo il tuo utente Windows.
- Impostazioni: `%APPDATA%\IPTVISION\settings.json`
- Posizioni di ripresa ed episodi visti: `%APPDATA%\IPTVISION\positions.json`
- Cache di canali, film, serie, guida TV e loghi, e il log: `%LOCALAPPDATA%\IPTVISION\`
- Film ed episodi scaricati: `Video\IPTVISION` (l'elenco in `%APPDATA%\IPTVISION\downloads.json`); su Android nella cartella privata dell'app, che si svuota disinstallandola
- D Vision non raccoglie statistiche. Si collega solo al tuo server IPTV e a GitHub, per controllare se ci sono aggiornamenti.

## Sviluppo

Serve: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) su Windows.

```bash
dotnet run --project src/IPTVISION
```

L'app Android sta in `android/` (Kotlin, Jetpack Compose, Media3 ExoPlayer). Serve un JDK 17+ e l'Android SDK; si apre con Android Studio oppure:

```bash
cd android && gradlew.bat installDebug
```

La versione Android si legge da `IPTVISION.csproj`, così Windows e Android escono sempre con lo stesso numero.

Struttura del progetto:

```
src/IPTVISION/
  Services/     client Xtream, player libVLC, guida TV, cache, aggiornamenti, controller
  ViewModels/   logica dell'interfaccia (MVVM con CommunityToolkit.Mvvm)
  Themes/       stili e palette
  MainWindow    finestra, comandi sovrapposti al video, modalità TV
android/        app Android e Android TV (data/ client Xtream e guida TV, player/ ExoPlayer, ui/ schermate Compose)
installer/      script Inno Setup
scripts/        script di rilascio
```

Per provare il programma senza toccare i propri dati, imposta la variabile d'ambiente `IPTVISION_PROFILE` su una cartella vuota.

### Pubblicare una nuova versione

```bash
release.bat
```

Lo script fa tutto da solo:

1. aumenta la versione in `IPTVISION.csproj` (`1.2.3` diventa `1.2.4`);
2. compila il programma in modalità self-contained;
3. crea il setup con Inno Setup, e se Inno Setup manca lo installa con winget;
4. compila l'APK Android firmato, con la stessa versione;
5. fa il commit, crea il tag `vX.Y.Z` e fa il push;
6. crea la release su GitHub, carica setup e APK e scrive le note prendendole dai commit.

Altre varianti:
- `release.bat minor` aumenta la versione minore (`1.3.0`);
- `release.bat major "Note della versione"` aumenta la versione principale e usa le note che scrivi tu; con `\n` vai a capo.

Serve la [GitHub CLI](https://cli.github.com/) già autenticata (`gh auth login`), più JDK e Android SDK per l'APK.

L'APK è firmato con una chiave che sta fuori dal progetto, in `%USERPROFILE%\.android\iptvision-signing\`: al primo rilascio lo script la crea da solo. Conservane una copia: senza quella chiave chi ha già l'app Android non può più aggiornarla.

## Tecnologie

[WPF / .NET 8](https://github.com/dotnet/wpf) · [LibVLCSharp](https://github.com/videolan/libvlcsharp) · [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) · [Inno Setup](https://jrsoftware.org/isinfo.php)
Android: [Jetpack Compose](https://developer.android.com/compose) · [Media3 ExoPlayer](https://github.com/androidx/media) · [OkHttp](https://square.github.io/okhttp/) · [Coil](https://coil-kt.github.io/coil/)

## Licenza

[MIT](LICENSE). libVLC è distribuita con licenza LGPL 2.1.
