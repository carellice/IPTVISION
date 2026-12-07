/*
 * Riproduzione con riconnessione automatica.
 * TV in diretta in MPEG-TS sui TV LG: mpegts.js (Media Source Extensions); HLS, film ed episodi, e tutta
 * la diretta sui TV Samsung: lettore del TV.
 * Un controllo ogni secondo verifica che il video avanzi davvero: se si blocca, il flusso si riapre
 * aspettando un po' di più a ogni tentativo. Un canale che non è mai partito si riprova nell'altro
 * formato (.ts / .m3u8): molti fornitori ne servono bene solo uno.
 */
(function () {
  'use strict';

  var video = document.getElementById('video');
  var ts = null;
  var url = null, live = true, resumeMs = 0;
  // Le qualità dello stesso canale in diretta: se il flusso si blocca si passa alla successiva.
  var urls = [], urlIndex = 0;
  var attempt = 0, lastTime = -1, lastProgressAt = 0, startedAt = 0, everPlayed = false, userPaused = false;
  // Sui TV Samsung, in diretta, il lettore del TV lascia currentTime fermo a 0 anche mentre il video scorre:
  // l'unico segno che avanza sono gli eventi timeupdate, che smettono di arrivare quando il flusso si blocca.
  var ticks = 0, lastTicks = 0;
  var retryTimer = null;
  var startTimer = null, lastStartAt = 0;
  var NATIVE_GAP_MS = 700;
  // Sui TV Samsung (Tizen) le richieste di mpegts.js al flusso restavano appese senza risposta,
  // mentre il lettore del TV, lo stesso dei film, apre la diretta senza problemi.
  var nativeLive = !!(IPTV.Platform && IPTV.Platform.tizen);
  // Canali il cui audio il browser del TV non decodifica con mpegts.js (Dolby AC-3/E-AC-3, MPEG Layer II del
  // digitale terrestre): si vedevano senza audio. Per questi si usa il lettore del TV, che li conosce.
  var nativeAudio = {};
  var nativeFailed = {}; // ...a meno che il lettore del TV abbia già fallito su quel canale.
  var mediaInfo = null;

  var P = {
    state: 'idle', // idle | connecting | buffering | playing | paused | reconnecting
    onState: null, onEnded: null, onFailed: null,
    get attempt() { return attempt; },
    get isLive() { return live; },
    get active() { return url !== null; },
  };

  function setState(s) {
    if (P.state === s) return;
    P.state = s;
    if (P.onState) P.onState(s);
  }

  function destroyTs() {
    if (!ts) return;
    try { ts.pause(); ts.unload(); ts.detachMediaElement(); ts.destroy(); } catch (e) { /* già chiuso */ }
    ts = null;
  }

  function canUseMse() {
    try { return window.mpegts && mpegts.getFeatureList().mseLivePlayback; } catch (e) { return false; }
  }

  function start() {
    if (!url) return;
    clearTimeout(startTimer);
    startTimer = null;
    // Il lettore dei TV Samsung si blocca se lo si riapre più volte al secondo (cambio canale tenendo premuta
    // la freccia): tra un'apertura e l'altra si lascia passare almeno un attimo, e conta solo l'ultimo canale.
    var since = Date.now() - lastStartAt;
    if (nativeLive && since < NATIVE_GAP_MS) {
      startTimer = setTimeout(start, NATIVE_GAP_MS - since);
      return;
    }
    lastStartAt = Date.now();
    destroyTs();
    video.pause();
    video.removeAttribute('src');
    try { video.load(); } catch (e) { /* niente da scaricare */ }
    setState(attempt > 0 ? 'reconnecting' : 'connecting');
    lastTime = -1;
    lastTicks = ticks;
    startedAt = lastProgressAt = Date.now();

    var isTs = /\.ts(\?|$)/i.test(url);
    mediaInfo = null;
    if (live && isTs && !nativeLive && !nativeAudio[url] && canUseMse()) {
      // Sui TV di fascia media:
      // - la conversione del flusso gira in un worker, così menu e telecomando non la rallentano;
      // - si tengono solo 30 s già visti: con i 3 minuti predefiniti la memoria del TV si riempiva
      //   e il video andava a scatti;
      // - niente inseguimento della latenza, perché i salti in avanti si vedevano come scatti.
      ts = mpegts.createPlayer({ type: 'mpegts', isLive: true, url: url }, {
        enableWorker: true, lazyLoad: false, enableStashBuffer: true,
        autoCleanupSourceBuffer: true, autoCleanupMaxBackwardDuration: 30, autoCleanupMinBackwardDuration: 15,
        liveBufferLatencyChasing: false,
      });
      ts.on(mpegts.Events.ERROR, function (type, detail, info) {
        // Il browser rifiuta il codec audio (per esempio "audio/mp4;codecs=ac-3"): ci prova il lettore del TV.
        var msg = info && info.msg ? String(info.msg) : '';
        if (/addSourceBuffer/.test(msg) && /audio\//.test(msg) && !nativeAudio[url] && !nativeFailed[url]) {
          // Fuori dall'evento di mpegts.js, che start() distrugge.
          setTimeout(function () { useTvPlayer('codec audio non supportato dal browser'); }, 0);
          return;
        }
        scheduleRetry('errore del flusso');
      });
      ts.on(mpegts.Events.MEDIA_INFO, function (info) {
        mediaInfo = info;
        // Codec audio che il browser dichiara di non saper riprodurre: inutile aspettare.
        var c = info && info.hasAudio && info.audioCodec;
        if (c && c !== 'mp3' && window.MediaSource && MediaSource.isTypeSupported && !MediaSource.isTypeSupported('audio/mp4; codecs="' + c + '"')) {
          useTvPlayer('audio ' + c + ' non supportato');
        }
      });
      ts.attachMediaElement(video);
      ts.load();
      if (!userPaused) { var pr = ts.play(); if (pr && pr.catch) pr.catch(function () {}); }
    } else {
      video.src = url;
      if (!live && resumeMs > 0) {
        var seek = function () { video.removeEventListener('loadedmetadata', seek); try { video.currentTime = resumeMs / 1000; } catch (e) { /* posizione non valida */ } };
        video.addEventListener('loadedmetadata', seek);
      }
      if (!userPaused) { var p = video.play(); if (p && p.catch) p.catch(function () {}); }
    }
  }

  /** Lo stesso canale nell'altro formato, o null se l'indirizzo non è né .ts né .m3u8. */
  function otherFormat(u) {
    if (/\.ts(\?|$)/i.test(u)) return u.replace(/\.ts(\?|$)/i, '.m3u8$1');
    if (/\.m3u8(\?|$)/i.test(u)) return u.replace(/\.m3u8(\?|$)/i, '.ts$1');
    return null;
  }

  /** Riapre il canale col lettore del TV, senza contare un tentativo. */
  function useTvPlayer(reason) {
    if (!url || nativeAudio[url] || nativeFailed[url]) return;
    console.log('Lettore del TV per questo canale: ' + reason);
    nativeAudio[url] = true;
    everPlayed = false;
    start();
  }

  function scheduleRetry(reason) {
    if (!url) return;
    clearTimeout(retryTimer);
    if (live && !everPlayed && nativeAudio[url]) {
      // Nemmeno il lettore del TV lo apre: si torna a mpegts.js, almeno con l'immagine.
      delete nativeAudio[url];
      nativeFailed[url] = true;
      console.log('Il lettore del TV non apre il canale: torno a mpegts.js');
    } else if ((everPlayed || !live) && urls.length > 1) {
      urlIndex = (urlIndex + 1) % urls.length;
      url = urls[urlIndex];
      console.log('Passo alla qualità ' + (urlIndex + 1) + ' di ' + urls.length);
    } else if (live && !everPlayed && otherFormat(url)) {
      url = otherFormat(url);
      console.log('Il canale non parte: provo il formato ' + (/\.m3u8/i.test(url) ? 'HLS (m3u8)' : 'MPEG-TS'));
    }
    if (!live) {
      if (video.currentTime > 0) resumeMs = video.currentTime * 1000;
      if (attempt >= 6) { P.stop(); if (P.onFailed) P.onFailed(); return; }
    }
    attempt++;
    setState('reconnecting');
    var wait = Math.min(15000, 1000 * Math.pow(2, Math.min(attempt - 1, 4)));
    // Una diretta che andava e cade una volta si riapre subito: di solito è il fornitore che ha chiuso la connessione.
    if (live && everPlayed && (attempt === 1 || attempt < urls.length)) wait = 300;
    // Film o episodio in più versioni: si passa subito alla successiva.
    if (!live && urls.length > 1 && attempt < urls.length) wait = 300;
    console.log('Riconnessione (' + reason + '), tentativo ' + attempt + ' tra ' + wait + ' ms');
    destroyTs();
    // Si chiude anche il lettore del TV: molti fornitori accettano una sola connessione, e quella
    // vecchia, rimasta aperta, faceva fallire il tentativo successivo.
    video.pause();
    video.removeAttribute('src');
    try { video.load(); } catch (e) { /* già fermo */ }
    retryTimer = setTimeout(function () { retryTimer = null; start(); }, wait);
  }

  video.addEventListener('timeupdate', function () { ticks++; });
  video.addEventListener('playing', function () { everPlayed = true; setState('playing'); lastProgressAt = Date.now(); });
  video.addEventListener('waiting', function () { if (P.state !== 'reconnecting') setState(everPlayed ? 'buffering' : 'connecting'); });
  video.addEventListener('pause', function () { if (url && userPaused) setState('paused'); });
  video.addEventListener('error', function () { if (!retryTimer && video.getAttribute('src')) scheduleRetry('errore di riproduzione'); });
  video.addEventListener('ended', function () {
    if (!url) return;
    // Un canale in diretta che "finisce" è un flusso caduto: si riapre.
    if (live) scheduleRetry('flusso terminato');
    else { setState('idle'); if (P.onEnded) P.onEnded(); }
  });

  setInterval(function () {
    if (!url || userPaused) { lastProgressAt = Date.now(); return; }
    // In attesa del prossimo tentativo non si controlla nulla: prima si riprovava ogni secondo.
    if (retryTimer) { lastProgressAt = Date.now(); return; }
    var t = video.currentTime;
    var ticked = nativeLive && live && ticks !== lastTicks;
    if (!video.paused && (t !== lastTime || ticked)) {
      lastTime = t;
      lastTicks = ticks;
      lastProgressAt = Date.now();
      if (P.state !== 'playing' && video.readyState >= 3) setState('playing');
      // Dopo un minuto di visione regolare i tentativi ripartono da capo.
      if (attempt > 0 && Date.now() - startedAt > 60000) attempt = 0;
      // Il video scorre da qualche secondo ma dell'audio non è stato decodificato nulla: si passa al lettore del TV.
      if (ts && everPlayed && mediaInfo && mediaInfo.hasAudio && Date.now() - startedAt > 8000 &&
        typeof video.webkitAudioDecodedByteCount === 'number' && video.webkitAudioDecodedByteCount === 0) {
        useTvPlayer('audio non decodificato' + (mediaInfo.audioCodec ? ' (' + mediaInfo.audioCodec + ')' : ''));
        return;
      }
      // Senza inseguimento la diretta può restare indietro: oltre 25 s di ritardo si salta avanti, una volta sola.
      // Solo con mpegts.js: col lettore dei TV Samsung currentTime resta a 0, il salto scattava ogni secondo
      // e i seek continui sulla diretta bloccavano il lettore, e a volte tutto il TV.
      var b = video.buffered;
      if (ts && live && b.length && b.end(b.length - 1) - t > 25) video.currentTime = b.end(b.length - 1) - 4;
      return;
    }
    var limit = live ? (everPlayed ? 12000 : 25000) : (everPlayed ? 20000 : 35000);
    if (Date.now() - lastProgressAt > limit) scheduleRetry('flusso bloccato');
  }, 1000);

  /** L'indirizzo che sta suonando adesso (dopo un cambio automatico di qualità può non essere il primo). */
  P.currentUrl = function () { return url; };

  P.play = function (newUrl, isLive, startMs, alternates) {
    clearTimeout(retryTimer);
    retryTimer = null;
    url = newUrl; live = isLive; resumeMs = startMs || 0;
    urls = [newUrl].concat(alternates || []); urlIndex = 0;
    attempt = 0; everPlayed = false; userPaused = false;
    start();
  };

  P.stop = function () {
    clearTimeout(retryTimer);
    retryTimer = null;
    clearTimeout(startTimer);
    startTimer = null;
    url = null;
    destroyTs();
    video.pause();
    video.removeAttribute('src');
    try { video.load(); } catch (e) { /* già fermo */ }
    attempt = 0;
    setState('idle');
  };

  P.togglePause = function () {
    if (!url) return;
    userPaused = !userPaused;
    if (userPaused) { video.pause(); setState('paused'); }
    else { var p = video.play(); if (p && p.catch) p.catch(function () {}); }
  };

  P.seekBy = function (ms) {
    if (live || !url || !isFinite(video.duration)) return;
    video.currentTime = Math.max(0, Math.min(video.duration - 1, video.currentTime + ms / 1000));
  };

  P.position = function () { return url ? video.currentTime * 1000 : 0; };
  P.duration = function () { return isFinite(video.duration) ? video.duration * 1000 : 0; };
  P.resolution = function () { return video.videoHeight ? video.videoHeight + 'p' : ''; };

  /** Tracce audio (solo con il lettore del TV: mpegts.js usa la prima). */
  P.audioTracks = function () {
    var list = [];
    var t = video.audioTracks;
    if (!t || ts) return list;
    for (var i = 0; i < t.length; i++) list.push({ index: i, label: t[i].label || t[i].language || 'Traccia ' + (i + 1), on: t[i].enabled });
    return list;
  };
  P.selectAudio = function (index) {
    var t = video.audioTracks;
    if (!t) return;
    for (var i = 0; i < t.length; i++) t[i].enabled = i === index;
  };

  IPTV.Player = P;
})();
