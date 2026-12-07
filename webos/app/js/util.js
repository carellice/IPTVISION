/*
 * Utilità condivise. Il codice resta compatibile con i TV LG dal 2018 (webOS 4, Chromium 53):
 * niente async/await, spread sugli oggetti, optional chaining, Object.values/entries, padStart.
 */
var IPTV = window.IPTV || {};
window.IPTV = IPTV;

(function () {
  'use strict';

  // La grafica è disegnata per 1920x1080: la dimensione del testo segue la larghezza reale.
  function fitRoot() {
    document.documentElement.style.fontSize = (window.innerWidth / 96) + 'px';
  }
  fitRoot();
  window.addEventListener('resize', fitRoot);

  /** Crea un elemento: h('div', {class: 'x', onclick: fn}, [figli o testo]). */
  function h(tag, attrs, children) {
    var el = document.createElement(tag);
    if (attrs) {
      Object.keys(attrs).forEach(function (k) {
        var v = attrs[k];
        if (v === null || v === undefined || v === false) return;
        if (k === 'class') el.className = v;
        else if (k === 'text') el.textContent = v;
        else if (k === 'style') el.setAttribute('style', v);
        else if (k.indexOf('on') === 0 && typeof v === 'function') el.addEventListener(k.substring(2), v);
        else if (k === 'data') Object.keys(v).forEach(function (d) { el.dataset[d] = v[d]; });
        else el.setAttribute(k, v === true ? '' : v);
      });
    }
    append(el, children);
    return el;
  }

  function append(el, children) {
    if (children === null || children === undefined || children === false) return;
    if (!Array.isArray(children)) children = [children];
    children.forEach(function (c) {
      if (c === null || c === undefined || c === false) return;
      el.appendChild(typeof c === 'string' || typeof c === 'number' ? document.createTextNode(String(c)) : c);
    });
  }

  /** Minuscolo, senza accenti né punteggiatura: la ricerca non distingue "Città" da "citta". */
  function normalize(s) {
    var d = String(s || '').normalize ? String(s || '').normalize('NFD') : String(s || '');
    d = d.replace(/[̀-ͯ]/g, '').toLowerCase();
    return d.replace(/[^a-z0-9]+/g, ' ').trim();
  }

  function initials(name) {
    var parts = String(name || '').split(/[ \-_|:]+/).filter(function (p) { return /[A-Za-z0-9]/.test(p); });
    if (!parts.length) return 'TV';
    if (parts.length === 1) return parts[0].replace(/[^A-Za-z0-9]/g, '').substring(0, 2).toUpperCase();
    return (parts[0].replace(/[^A-Za-z0-9]/g, '').charAt(0) + parts[1].replace(/[^A-Za-z0-9]/g, '').charAt(0)).toUpperCase();
  }

  // Sigle di qualità, codifica e lingua che i pannelli aggiungono al titolo ("Film (2020) FHD", "Film 4K HDR").
  var QUALITY = {};
  ['4k', 'uhd', '2160p', 'fhd', '1080p', '1080i', 'hd', '720p', 'sd', '576p', '480p',
    'hdr', 'hdr10', 'dv', 'hevc', 'h265', 'x265', 'h264', 'x264', '10bit',
    '3d', 'ita', 'eng', 'subita', 'multisub', 'bluray', 'bdrip', 'webdl', 'webrip', 'dvdrip'].forEach(function (t) { QUALITY[t] = true; });
  var LANG_PREFIX = /^\s*[\[(|]?\s*[A-Z]{2,3}\s*[\])|:\-]\s*/;

  /** Chiave per riconoscere lo stesso titolo pubblicato più volte (senza qualità né prefisso di lingua). */
  function variantKey(name) {
    var words = normalize(String(name || '').replace(LANG_PREFIX, '')).split(' ').filter(function (w) { return w && !QUALITY[w]; });
    return words.length ? words.join(' ') : normalize(name);
  }

  // Solo le sigle di qualità video: lingua e audio diversi restano canali separati.
  var CHANNEL_QUALITY = {};
  ['4k', 'uhd', '2160p', 'fhd', 'full', '1080p', '1080i', 'hd', '720p', 'sd', '576p', '576i', '480p',
    'hdr', 'hevc', 'h265', 'h264', '50fps', '60fps', 'hq', 'lq'].forEach(function (t) { CHANNEL_QUALITY[t] = true; });

  /** Chiave per riconoscere lo stesso canale in qualità diverse ("Rai 1 FHD", "Rai 1 4K"). */
  function channelKey(name) {
    var n = normalize(name);
    var words = n.split(' ').filter(function (w) { return w && !CHANNEL_QUALITY[w]; });
    return words.length ? words.join(' ') : n;
  }

  /** Qualità dal nome, per provare prima la migliore: 4K 4, FHD 3, HD 2, senza sigla 1, SD 0. */
  function qualityRank(name) {
    var words = normalize(name).split(' ');
    function has(tags) { return words.some(function (w) { return tags.indexOf(w) >= 0; }); }
    return has(['4k', 'uhd', '2160p']) ? 4 : has(['fhd', 'full', '1080p', '1080i']) ? 3 : has(['hd', '720p']) ? 2
      : has(['sd', '576p', '576i', '480p']) ? 0 : 1;
  }

  /** Mb/s che serve a ogni qualità per non bloccarsi, per qualityRank: SD, senza sigla, HD, FHD, 4K. */
  var QUALITY_MBPS = [2, 4, 5, 9, 25];
  var QUALITY_LABELS = ['SD', 'qualità standard', 'HD', 'FHD', '4K'];

  /** La versione da cui partire con mbps di velocità: la qualità migliore che regge, se no la più bassa. */
  function pickBySpeed(ranks, mbps) {
    var pick = -1, low = 0;
    ranks.forEach(function (r, i) {
      if (QUALITY_MBPS[r] <= mbps && (pick < 0 || r > ranks[pick])) pick = i;
      if (r < ranks[low]) low = i;
    });
    return pick >= 0 ? pick : low;
  }

  /** Mb/s di un download, contati dal primo byte e per al massimo 1,5 secondi; null se non riesce. */
  function downloadSpeed(url, token) {
    return new Promise(function (resolve) {
      var xhr = new XMLHttpRequest(), start = 0, first = 0, bytes = 0, done = false;
      function finish() {
        if (done) return;
        done = true;
        clearTimeout(timer);
        var seconds = (Date.now() - start) / 1000;
        try { xhr.abort(); } catch (e) { /* già chiusa */ }
        resolve(start && seconds > 0.05 ? bytes * 8 / seconds / 1e6 : null);
      }
      var timer = setTimeout(finish, 5000);
      xhr.open('GET', url, true);
      if (token) xhr.setRequestHeader('Authorization', 'Bearer ' + token);
      xhr.responseType = 'arraybuffer';
      xhr.onprogress = function (e) {
        if (!start) { start = Date.now(); first = e.loaded; return; }
        bytes = e.loaded - first;
        if (Date.now() - start > 1500) finish();
      };
      xhr.onload = finish;
      xhr.onerror = function () { start = 0; finish(); };
      xhr.send();
    });
  }

  /** "Rai 1 FHD" → "Rai 1": il nome da mostrare per un canale raggruppato. */
  function withoutQuality(name) {
    var s = name.split(' ').filter(function (w) { var n = normalize(w); return w && (!n || !CHANNEL_QUALITY[n]); })
      .join(' ').trim().replace(/[\s|:(\[-]+$/, '');
    return s || name;
  }

  /**
   * Lo stesso canale in più qualità diventa uno solo, "Rai 1", con le altre versioni in alternates: si provano
   * se il flusso si blocca. Si raggruppa dentro la stessa categoria; resta in testa la versione nei preferiti.
   * Con byQuality === false ogni qualità resta un canale a sé: si uniscono solo i doppioni con lo stesso nome.
   */
  function groupChannels(items, favorites, single, byQuality) {
    var grouped = byQuality !== false;
    // Elenco unico: lo stesso canale si unisce anche tra categorie diverse e parte dalla qualità migliore;
    // se il flusso si blocca il player gira sulle altre, dalla migliore alla peggiore.
    var groups = {}, order = [];
    items.forEach(function (c) {
      var k = (single ? '' : c.categoryId) + '|' + (grouped ? channelKey(c.name) : normalize(c.name));
      if (!groups[k]) { groups[k] = []; order.push(k); }
      groups[k].push(c);
    });
    return order.map(function (k) {
      var g = groups[k];
      if (single) g = g.map(function (c, i) { return { c: c, i: i, r: qualityRank(c.name) }; })
        .sort(function (a, b) { return b.r - a.r || a.i - b.i; }).map(function (x) { return x.c; });
      if (g.length === 1) return g[0];
      var main = single ? g[0] : g.filter(function (c) { return favorites.indexOf(c.streamId) >= 0; })[0] || g[0];
      var name = grouped ? withoutQuality(main.name) : main.name, out = {};
      for (var p in main) out[p] = main[p];
      out.name = name; out.key = normalize(name); out.initials = initials(name);
      out.logo = main.logo || g.map(function (c) { return c.logo; }).filter(Boolean)[0] || null;
      out.alternates = g.filter(function (c) { return c !== main; }).map(function (c) { return c.streamId; });
      out.ranks = [main].concat(g.filter(function (c) { return c !== main; })).map(function (c) { return qualityRank(c.name); });
      return out;
    });
  }

  /** Le qualità tra cui scegliere nel player: { index, label } con l'indice in ranks, dalla migliore, una per qualità. */
  function qualityChoices(ranks) {
    var seen = {}, out = [];
    ranks.forEach(function (r, i) { if (!seen[r]) { seen[r] = true; out.push({ index: i, rank: r }); } });
    return out.sort(function (a, b) { return b.rank - a.rank; }).map(function (q) {
      var l = QUALITY_LABELS[q.rank];
      return { index: q.index, label: l.charAt(0).toUpperCase() + l.slice(1) };
    });
  }

  /** "4K", "1080p"… dai dati tecnici di un film (vedi techOf in xtream.js). */
  function techResolution(t) {
    if (!t) return null;
    if (t.height >= 2000 || t.width >= 3800) return '4K';
    if (t.height >= 1400 || t.width >= 2500) return '1440p';
    if (t.height >= 1000 || t.width >= 1900) return '1080p';
    if (t.height >= 700 || t.width >= 1260) return '720p';
    return t.height > 0 ? t.height + 'p' : null;
  }

  var VIDEO_CODECS = { h264: 'H.264', avc: 'H.264', avc1: 'H.264', hevc: 'HEVC', h265: 'HEVC', av1: 'AV1', vp9: 'VP9', mpeg2video: 'MPEG-2', mpeg4: 'MPEG-4' };
  var AUDIO_CODECS = { aac: 'AAC', ac3: 'Dolby Digital', eac3: 'Dolby Digital Plus', truehd: 'Dolby TrueHD', dts: 'DTS', mp3: 'MP3', opus: 'Opus', flac: 'FLAC' };
  var CHANNELS = { 1: 'mono', 2: 'stereo', 6: '5.1', 8: '7.1' };

  /** ["HEVC", "Dolby Digital Plus 5.1 ENG", "18,5 Mbit/s", "MKV"]: ciò che non è già nella risoluzione. */
  function techDetails(t) {
    if (!t) return [];
    var out = [];
    if (t.videoCodec) out.push(VIDEO_CODECS[t.videoCodec.toLowerCase()] || t.videoCodec.toUpperCase());
    var audio = [];
    if (t.audioCodec) audio.push(AUDIO_CODECS[t.audioCodec.toLowerCase()] || t.audioCodec.toUpperCase());
    if (t.audioChannels) audio.push(CHANNELS[t.audioChannels] || t.audioChannels + ' canali');
    if (t.audioLanguage && t.audioLanguage.toLowerCase() !== 'und') audio.push(t.audioLanguage.toUpperCase());
    if (audio.length) out.push(audio.join(' '));
    if (t.bitrate) out.push((t.bitrate / 1000).toFixed(1).replace('.', ',') + ' Mbit/s');
    if (t.container) out.push(t.container.toUpperCase());
    return out;
  }

  /** Le sigle di qualità nel titolo, per distinguere le versioni ("4K HDR", "FHD"). */
  function qualityOf(name) {
    var seen = {};
    var tags = normalize(name).split(' ').filter(function (w) {
      if (!QUALITY[w] || seen[w]) return false;
      seen[w] = true;
      return true;
    });
    return tags.length ? tags.join(' ').toUpperCase() : null;
  }

  /**
   * Raggruppa le copie dello stesso titolo: resta il primo nell'ordine, con tutte le versioni.
   * La chiave si calcola una volta per titolo e resta salvata: con decine di migliaia di film
   * ricalcolarla a ogni apertura di categoria rallentava i TV.
   */
  function groupVariants(items, nameOf) {
    var map = {};
    var order = [];
    items.forEach(function (it) {
      var k = it.vk || (it.vk = variantKey(nameOf(it)));
      if (map[k]) map[k].push(it);
      else { map[k] = [it]; order.push(k); }
    });
    return order.map(function (k) { return { item: map[k][0], variants: map[k] }; });
  }

  function joinMeta() {
    return Array.prototype.slice.call(arguments).filter(function (p) { return p; }).join('  ·  ');
  }

  function two(n) { return (n < 10 ? '0' : '') + n; }

  function formatTime(ms) {
    var t = Math.max(0, Math.floor((ms || 0) / 1000));
    var hh = Math.floor(t / 3600), mm = Math.floor((t % 3600) / 60), ss = t % 60;
    return hh > 0 ? hh + ':' + two(mm) + ':' + two(ss) : mm + ':' + two(ss);
  }

  function clock(sec) {
    var d = new Date(sec * 1000);
    return two(d.getHours()) + ':' + two(d.getMinutes());
  }

  var DAYS = ['Domenica', 'Lunedì', 'Martedì', 'Mercoledì', 'Giovedì', 'Venerdì', 'Sabato'];
  var MONTHS = ['gennaio', 'febbraio', 'marzo', 'aprile', 'maggio', 'giugno', 'luglio', 'agosto', 'settembre', 'ottobre', 'novembre', 'dicembre'];
  function today() {
    var d = new Date();
    return DAYS[d.getDay()] + ' ' + d.getDate() + ' ' + MONTHS[d.getMonth()];
  }

  /** fetch con tempo massimo (i TV del 2018 non hanno AbortController). */
  function fetchTimeout(url, ms) {
    return new Promise(function (resolve, reject) {
      var done = false;
      var timer = setTimeout(function () { if (!done) { done = true; reject(new Error('timeout')); } }, ms);
      fetch(url, { credentials: 'omit' }).then(function (r) {
        if (done) return;
        done = true; clearTimeout(timer); resolve(r);
      }, function (e) {
        if (done) return;
        done = true; clearTimeout(timer); reject(e);
      });
    });
  }

  function delay(ms) { return new Promise(function (r) { setTimeout(r, ms); }); }

  var toastTimer = null;
  function toast(text) {
    var el = document.getElementById('toast');
    el.textContent = text;
    el.className = 'show';
    clearTimeout(toastTimer);
    toastTimer = setTimeout(function () { el.className = ''; }, 3500);
  }

  /*
   * Immagine con le iniziali come segnaposto: si carica quando si avvicina allo schermo e si
   * libera quando se ne allontana molto. Negli elenchi lunghi le locandine già passate restavano
   * tutte in memoria e i TV con poca RAM chiudevano l'app.
   */
  var IO = window.IntersectionObserver;
  var loader = IO ? new IO(function (entries) {
    entries.forEach(function (e) { if (e.isIntersecting && !e.target.getAttribute('src')) e.target.src = e.target.dataset.src; });
  }, { rootMargin: '600px' }) : null;
  // Le locandine caricate si controllano ogni 4 s: quelle a più di 2500 px dallo schermo si liberano
  // (il loader le ricarica quando tornano in vista). Un IntersectionObserver non basta, perché le
  // aree scorrevoli tagliano il margine e le libererebbe appena escono dalla vista.
  var loaded = [];
  if (loader) setInterval(function () {
    var limit = window.innerHeight + 2500;
    loaded = loaded.filter(function (img) {
      if (!img.getAttribute('src')) return false;
      if (!document.body.contains(img)) { img.removeAttribute('src'); loader.unobserve(img); return false; }
      var r = img.getBoundingClientRect();
      if (r.bottom > -2500 && r.top < limit) return true;
      img.removeAttribute('src');
      img.style.visibility = 'hidden';
      if (img.ini) img.ini.style.display = '';
      return false;
    });
  }, 4000);

  function art(url, text) {
    var box = [h('div', { class: 'ini', text: text })];
    if (url) {
      var img = h('img', { alt: '' });
      img.ini = box[0];
      img.style.visibility = 'hidden'; // non display:none, altrimenti l'IntersectionObserver non la vede mai
      img.addEventListener('error', function () { img.style.visibility = 'hidden'; });
      img.addEventListener('load', function () { img.style.visibility = ''; box[0].style.display = 'none'; if (loader) loaded.push(img); });
      if (loader) { img.dataset.src = url; loader.observe(img); } else img.src = url;
      box.push(img);
    }
    return box;
  }

  function progressBar(p) {
    return h('div', { class: 'progress' }, h('i', { style: 'width:' + Math.round(Math.max(0, Math.min(1, p)) * 100) + '%' }));
  }

  IPTV.u = {
    h: h, append: append, normalize: normalize, initials: initials, variantKey: variantKey, qualityRank: qualityRank, qualityOf: qualityOf, groupChannels: groupChannels, qualityChoices: qualityChoices, channelKey: channelKey,
    techResolution: techResolution, techDetails: techDetails,
    groupVariants: groupVariants, joinMeta: joinMeta, formatTime: formatTime, clock: clock, today: today,
    fetchTimeout: fetchTimeout, delay: delay, toast: toast, pickBySpeed: pickBySpeed, downloadSpeed: downloadSpeed, qualityLabels: QUALITY_LABELS, art: art, progressBar: progressBar,
  };
})();
