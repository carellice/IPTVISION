/*
 * "Server di casa": IPTVISION installato su CasaOS (la versione web) fa da server Xtream per il TV.
 * Collegato al server, il TV usa come server Xtream l'indirizzo di casa, come utente l'account del
 * server e come password il gettone di questo TV: liste, guida e flussi passano da casa e l'account
 * IPTV vero resta solo sul server. Preferiti e posizioni sono quelli dell'account, uguali ovunque.
 */
(function () {
  'use strict';
  var S = IPTV.Settings, Pos = IPTV.Positions;

  /** Porta di IPTVISION su CasaOS quando nell'indirizzo non c'è. */
  var DEFAULT_PORT = 8765;
  var pending = [];

  /** "192.168.1.10" → "http://192.168.1.10:8765"; con https o con la porta resta com'è, senza "/" finale. */
  function normalize(input) {
    var s = String(input || '').trim().replace(/\/+$/, '');
    if (!s) return s;
    if (/^https?:\/\//i.test(s)) return s;
    var slash = s.indexOf('/');
    var host = slash < 0 ? s : s.slice(0, slash);
    var rest = slash < 0 ? '' : s.slice(slash);
    return host.indexOf(':') >= 0 ? 'http://' + s : 'http://' + host + ':' + DEFAULT_PORT + rest;
  }

  function call(url, method, path, token, body) {
    var headers = {};
    if (token) headers.Authorization = 'Bearer ' + token;
    if (body) headers['Content-Type'] = 'application/json';
    return new Promise(function (resolve, reject) {
      var done = false;
      var timer = setTimeout(function () { if (!done) { done = true; reject(new Error('Il server non risponde: riprova tra poco.')); } }, 30000);
      fetch(url + path, { method: method, headers: headers, body: body ? JSON.stringify(body) : undefined, credentials: 'omit' }).then(function (r) {
        return r.text().then(function (text) {
          if (done) return;
          done = true; clearTimeout(timer);
          var o;
          try { o = JSON.parse(text || '{}'); } catch (e) { reject(new Error('A questo indirizzo non risponde IPTVISION. Controlla indirizzo e porta.')); return; }
          if (r.status === 401 && token) { reject(new Error('Sessione del server scaduta: ricollega il server dalle impostazioni.')); return; }
          if (!r.ok) { reject(new Error(o.error || 'Errore del server (' + r.status + ').')); return; }
          resolve(o);
        });
      }, function () {
        if (done) return;
        done = true; clearTimeout(timer);
        reject(new Error('Server non raggiungibile: controlla indirizzo, porta e che il TV sia nella stessa rete.'));
      });
    });
  }

  var Server = {
    normalize: normalize,
    active: function () { return !!S.get('homeServer'); },
    url: function () { return S.get('homeServer'); },
    /** Chiamato quando arrivano preferiti e posizioni nuovi: l'app ridisegna. */
    onState: null,
    syncedAt: null,
    error: null,

    login: function (url, username, password, register, invite) {
      return call(url, 'POST', '/api/device/login', null, {
        username: username, password: password, register: register, invite: invite,
        device: 'IPTVISION TV ' + IPTV.Platform.brand,
      });
    },
    sendXtream: function (url, token, account) { return call(url, 'POST', '/api/xtream', token, account); },
    /** Le liste IPTV del server (senza password), uguali su ogni dispositivo. */
    lists: function () { return call(Server.url(), 'GET', '/api/xtream/lists', S.get('password'), null); },
    useList: function (index) { return call(Server.url(), 'POST', '/api/xtream/lists/' + index + '/use', S.get('password'), {}); },
    removeList: function (index) { return call(Server.url(), 'DELETE', '/api/xtream/lists/' + index, S.get('password'), null); },
    importNative: function (url, token, data) { return call(url, 'POST', '/api/import-native', token, data); },
    logout: function (url, token) { return call(url, 'POST', '/api/logout', token, {}).catch(function () { /* già scollegato */ }); },

    queue: function (op, now) {
      if (!Server.active()) return;
      pending.push(op);
      if (now) Server.flush();
    },

    /** Manda al server le modifiche fatte qui; se non risponde restano in coda e ripartono dopo. */
    flush: function () {
      if (!Server.active() || !pending.length) return Promise.resolve();
      var ops = pending;
      pending = [];
      return call(Server.url(), 'POST', '/api/ops', S.get('password'), { ops: ops }).then(Server.apply, function (e) {
        pending = ops.concat(pending);
        Server.error = e.message;
      });
    },

    /** Preferiti e posizioni cambiati da un altro dispositivo dello stesso account. */
    pull: function (force) {
      if (!Server.active()) return Promise.resolve();
      var since = force ? '' : '?since=' + S.get('homeRevision');
      return call(Server.url(), 'GET', '/api/state' + since, S.get('password'), null).then(function (o) {
        Server.error = null;
        Server.syncedAt = Date.now();
        if (!o.unchanged) Server.apply(o);
      }, function (e) { Server.error = e.message; });
    },

    apply: function (o) {
      Server.syncedAt = Date.now();
      if (pending.length) return; // prima partono le nostre
      S.set('homeRevision', o.revision);
      S.set('favorites', o.favorites || []);
      Pos.replaceWith(o);
      // Chiave TMDB dell'account: se il server non l'ha mai avuta, diventa quella di questo TV.
      if (typeof o.tmdbKey === 'string') { if (o.tmdbKey !== (S.get('tmdbKey') || '') && Server.onTmdbKey) Server.onTmdbKey(o.tmdbKey); }
      else if (S.get('tmdbKey')) Server.queue({ op: 'tmdbKey', key: S.get('tmdbKey') }, true);
      if (Server.onState) Server.onState();
    },

    clearQueue: function () { pending = []; },

    /**
     * La velocità che avrà un canale: la più lenta tra Internet del server e la strada dal server al TV.
     * [label] le mostra entrambe: "Server 80 · qui 45 Mb/s".
     */
    speed: function () {
      return Promise.all([
        call(Server.url(), 'GET', '/api/speedtest', S.get('password'), null).then(function (o) { return o.mbps; }, function () { return null; }),
        IPTV.u.downloadSpeed(Server.url() + '/api/speedtest/down?bytes=50000000', S.get('password')),
      ]).then(function (v) {
        var label = [v[0] == null ? null : 'Server ' + Math.round(v[0]), v[1] == null ? null : 'qui ' + Math.round(v[1])]
          .filter(Boolean).join(' · ') + ' Mb/s';
        v = v.filter(function (x) { return x != null; });
        return { mbps: v.length ? Math.min.apply(null, v) : null, label: label };
      });
    },

    /**
     * Da dove arrivano i flussi e come escono su Internet: { label, vpn, direct }
     * (es. "Flusso dal server · VPN attiva · Svizzera · 185.1.2.3"). Con il flusso diretto la rete è
     * quella del TV, che allora la chiede da sé.
     */
    net: null,
    loadNetwork: function () {
      if (!Server.active()) { Server.net = null; return Promise.resolve(); }
      return call(Server.url(), 'GET', '/api/network', S.get('password'), null).then(function (n) {
        if (!n.direct) return { direct: false, vpn: n.vpn, label: 'Flusso dal server · ' + (n.label || '') };
        return ownNetwork().then(function (o) { return { direct: true, vpn: o.vpn, label: 'Flusso diretto · ' + o.label }; });
      }).then(function (n) {
        Server.net = n;
        // Si cambia solo la riga sotto l'orologio: niente ridisegno mentre si guarda o si scrive.
        var el = document.getElementById('srv-net');
        if (el) Server.paintNetwork(el);
      }, function () { /* al prossimo giro */ });
    },
    paintNetwork: function (el) {
      var n = Server.net;
      el.style.display = n ? '' : 'none';
      if (!n) return;
      el.className = 'net' + (n.vpn === true ? ' on' : n.vpn === false ? ' off' : '');
      el.innerHTML = '';
      el.appendChild(document.createElement('i'));
      el.appendChild(document.createTextNode(n.label || ''));
    },
  };

  /** Flusso diretto: canali, film e serie arrivano dal provider sul TV, senza passare da casa. */
  Server.setDirect = function (on) {
    if (Server.net) Server.net.direct = on;
    return call(Server.url(), 'POST', '/api/device/direct', S.get('password'), { direct: on })
      .catch(function (e) {
        // I server prima della 2.32.0 non hanno l'indirizzo e rispondono "Non trovato".
        var msg = e.message === 'Non trovato' ? 'Il server di casa non ha ancora il flusso diretto: aggiornalo alla versione 2.32.0 o successiva (sudo iptvision-aggiorna) e riprova.' : e.message;
        Server.error = msg;
        if (Server.net) Server.net.direct = false;
        IPTV.u.toast(msg);
      }).then(Server.loadNetwork);
  };

  function getJson(url) {
    return new Promise(function (resolve, reject) {
      var x = new XMLHttpRequest();
      x.open('GET', url);
      x.timeout = 8000;
      x.onload = function () { try { if (x.status === 200) resolve(JSON.parse(x.responseText)); else reject(); } catch (e) { reject(e); } };
      x.onerror = x.ontimeout = function () { reject(); };
      x.send();
    });
  }

  /** Come esce su Internet il TV, come lo fa il server: prima Surfshark (dice se è una sua VPN), poi un servizio generico. */
  function ownNetwork() {
    function done(ip, country, vpn) {
      var at = [country, ip].filter(Boolean).join(' · ');
      return { vpn: vpn, label: vpn === true ? 'VPN attiva · ' + at : vpn === false ? 'VPN non attiva · ' + at : at };
    }
    return getJson('https://surfshark.com/api/v1/server/user').then(function (o) {
      return done(o.ip, o.country, typeof o.secured === 'boolean' ? o.secured : null);
    }).catch(function () {
      return getJson('https://ipwho.is/?fields=ip,success,country').then(function (o) { return done(o.ip, o.country, null); });
    }).catch(function () { return { vpn: null, label: 'Il TV non raggiunge Internet' }; });
  }

  /**
   * La VPN da cui escono i flussi (true, false o null se non si sa): del server di casa, o del TV con il
   * flusso diretto o senza server.
   */
  Server.streamVpn = function () {
    var own = function () { return ownNetwork().then(function (o) { return o.vpn; }); };
    if (!Server.active()) return own();
    return call(Server.url(), 'GET', '/api/network', S.get('password'), null)
      .then(function (n) { return n.direct ? own() : n.vpn; }, own);
  };

  Pos.onChange = function (op) { Server.queue(op); };
  S.onFavorite = function (id, on) { Server.queue({ op: 'favorite', streamId: id, on: on }, true); };

  IPTV.Server = Server;
})();
