# D Vision nel browser e server di casa (CasaOS)

La versione web di D Vision, con le stesse schermate dell'app Android, da installare sul proprio
server di casa (CasaOS, Raspberry Pi o qualsiasi Linux con Docker). Fa due cose:

- **D Vision nel browser**: dal telefono, dal tablet o dal PC, anche installata come app.
  Ogni persona di casa ha il suo account, con il suo account IPTV, i suoi preferiti e il suo
  "Continua a guardare".
- **Server di casa per le app D Vision** di Android e Windows: collegate al
  server dalle loro impostazioni, liste, guida TV e preferiti passano da casa, mentre canali, film, serie e download arrivano dal provider direttamente sul dispositivo.
  L'account IPTV si inserisce solo sul server (i dispositivi ricevono l'indirizzo del flusso dal
  provider, quindi lo vedono passare). Preferiti e posizioni di ripresa sono gli stessi ovunque.

> D Vision è solo un lettore e non contiene canali. Va usato con un servizio IPTV a cui si ha diritto di accedere.

## Installazione

Sul server CasaOS (via SSH o dal terminale web di CasaOS):

```bash
curl -fsSL https://raw.githubusercontent.com/carellice/IPTVISION/main/PWA/casaos/installa.sh | sudo bash
```

Lo script fa qualche domanda (cartella dei dati, porta, fuso orario, codice invito, come aprirla
dal telefono), prepara l'immagine Docker sul server (la prima volta qualche minuto, su un
Raspberry Pi anche 10-15) e mostra gli indirizzi da usare. D Vision compare tra le app della
dashboard di CasaOS. La porta predefinita è **8765**.

Rilanciando lo stesso comando si aggiorna mantenendo dati e impostazioni.

### Come raggiungerla

| Modo | Indirizzo | Per |
|---|---|---|
| Rete di casa | `http://IP-del-server:8765` | app D Vision di Android, Windows e TV; D Vision nel browser come sito |
| Tailscale (consigliato) | `https://server.tailnet.ts.net` (lo stampa l'installer) | anche fuori casa; il browser del telefono la installa come app |

Il browser installa una web app solo in HTTPS: per averla come app sul telefono serve Tailscale
(installalo prima dall'App Store di CasaOS e attiva *HTTPS Certificates* nella pagina DNS del
pannello Tailscale). Senza HTTPS D Vision funziona lo stesso, come sito.

Se hai già un reverse proxy o un Cloudflare Tunnel con HTTPS, scegli "Solo rete di casa" e punta
il proxy a `http://IP-del-server:8765`.

## Account

- Apri D Vision e tocca **Creane uno**. Se all'installazione hai lasciato il codice invito,
  serve anche quello (è in `/var/lib/casaos/apps/iptvision/.env`, riga `INVITE_CODE`).
- Al primo accesso inserisci il tuo account IPTV (server o link M3U, utente, password): viene
  controllato e salvato sul server. Il browser e le app non ricevono mai la password IPTV.
- In **Altro → Server di casa** vedi i dispositivi collegati al tuo account (browser e app) e puoi
  scollegarli.

## App D Vision collegate al server di casa

Su Android e Windows, in **Impostazioni → Server di casa → Collega il server**
(oppure, alla prima apertura, **Usa il server di casa**):

1. Indirizzo: dentro casa `192.168.1.10` (l'IP del server; se manca la porta l'app aggiunge
   `:8765` e `http://`), fuori casa l'indirizzo Tailscale `https://…ts.net`.
2. Nome utente e password dell'account del server (o crea l'account da lì, con il codice invito).
3. Se l'account del server non ha ancora un account IPTV, l'app gli passa quello che usava finora.
   Preferiti e posizioni del dispositivo si uniscono a quelli del server.

Sulla TV e sul PC si può anche saltare tutto questo: **Copia dal telefono** mostra un codice QR da
inquadrare con un telefono o tablet Android già collegato al server. Il dispositivo nuovo riceve una
sessione sua (`POST /api/device/pair`), quindi serve il server 2.53.0 o successivo.

Da quel momento l'app usa il server come se fosse il pannello IPTV: nessuna altra differenza
nelle schermate. **Scollega il server** riporta l'app all'account IPTV di prima, direttamente dal
provider. Se all'apertura il server non è raggiungibile, l'app mostra un avviso che resta finché il
server non risponde; intanto si possono guardare solo i titoli scaricati.

## Jellyfin

Se in casa c'è già un server [Jellyfin](https://jellyfin.org) (10.9 o successivo), si collega da
**Impostazioni → Account e server → Jellyfin** di un dispositivo qualsiasi: la pagina **Jellyfin**
compare nel browser e in tutte le app dove si usa quel profilo, con gli stessi titoli a metà e la stessa
lista. Il server di casa è solo un client:

- la password di Jellyfin serve una volta per entrare e non viene salvata; l'accesso ricevuto resta
  nel database del profilo e non arriva mai ai dispositivi;
- l'indirizzo è quello che vede il **server di casa**, per esempio `192.168.1.10:8096`; se Jellyfin gira sullo stesso
  CasaOS si usa l'IP del server, non `localhost`;
- pagine, immagini e video passano dal server di casa, quindi fuori casa non serve aprire anche
  Jellyfin; quando il browser non legge un file, la conversione la fa Jellyfin;
- ogni profilo collega il suo, con la sua utenza (dal server 2.59.0). Un profilo nuovo parte senza.

Le app native lo mostrano dalla versione 1.68.0; serve il server 2.55.0 o successivo.

## Aggiornamenti

All'installazione si può attivare l'aggiornamento automatico notturno (verso le 4): il server
controlla su GitHub la versione in `PWA/server/package.json`, prepara la nuova immagine, salva una
copia dei database in `<dati>/backup/` (ne tiene 5) e, se la nuova versione non parte, torna da
sola a quella di prima. A mano:

```bash
sudo iptvision-aggiorna
```

`--controlla` dice solo se c'è una versione nuova, `--forza` ricostruisce anche se è la stessa.
Log: `journalctl -u iptvision-aggiorna`. Per spegnerli: `systemctl disable --now iptvision-aggiorna.timer`.

Le app native si aggiornano come sempre (release su GitHub): il server non serve aggiornarlo insieme.

## Differenze dall'app Android

| App Android | D Vision nel browser |
|---|---|
| ExoPlayer legge TS, HLS, MKV, AC3… | il server converte con ffmpeg: video copiato, audio in AAC (TS per la diretta, MP4 a frammenti per film ed episodi); i file MP4 già leggibili passano così come sono |
| Canali MPEG-2 del digitale terrestre | il browser non li decodifica: il server li ricodifica in H.264 (pesa sul processore del server) |
| Tracce audio | per film ed episodi sì (scelte sul server); per la diretta solo la prima |
| Sottotitoli | solo per i titoli di Jellyfin, quelli di testo |
| Download per guardare offline | non disponibili (restano nell'app Android e Windows, anche col server di casa) |
| Ricerca vocale | Web Speech API (Chrome, Edge, Safari) |
| Formato HLS per la diretta | non serve: il browser riceve sempre il flusso dal server |
| Un account sul telefono | account sul server, separati per ogni persona |
| iPhone | la diretta richiede iOS 17.1 o successivo (Managed Media Source) |

## Sviluppo

```bash
cd PWA/server && npm install && npm run dev        # API su :8080, dati in server/data
cd PWA/web && npm install && npm run dev           # Vite su :5173, inoltra /api al server
cd PWA/web && npm run build                        # tsc --noEmit && vite build → server/public
```

Serve `ffmpeg` (e `ffprobe`) nel PATH per guardare canali e film dal browser.
Il server gira con Node 24 senza compilazione (type stripping) e non ha dipendenze npm.

| Cartella | Contenuto |
|---|---|
| `shared/` | modello, testi, regole delle posizioni, guida, "Cosa guardo?" e "Mi sento fortunato": usati da server e browser |
| `server/` | account, preferiti e posizioni in SQLite (un file per account), liste e guida dal provider, flussi per il browser (`play.ts`), API Xtream per le app (`relay.ts`) |
| `web/` | React + Vite, una schermata per ogni schermata dell'app Android (vedi `PORTING.md`) |
| `casaos/` | `installa.sh` e `aggiorna.sh` |

**Rilascio**: cambia `version` in `PWA/server/package.json` e fai push su `main`. Senza il cambio
di versione i server non si aggiornano.
