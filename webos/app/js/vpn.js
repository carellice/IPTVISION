/*
 * "Solo con la VPN" senza VPN: fetch e XMLHttpRequest verso indirizzi che il filtro non accetta
 * falliscono prima di uscire dal TV. Passano solo le verifiche della VPN (Surfshark, ipwho.is e la
 * rete del server di casa): niente lista, guida, server di casa o aggiornamenti.
 */
(function () {
  'use strict';
  var allow = null;

  function blocked(url) {
    if (!allow) return false;
    var u;
    try { u = new URL(url, location.href); } catch (e) { return true; }
    return !allow(u);
  }

  var realFetch = window.fetch;
  if (realFetch) {
    window.fetch = function (url) {
      if (blocked(typeof url === 'string' ? url : url && url.url)) return Promise.reject(new Error('VPN non attiva'));
      return realFetch.apply(this, arguments);
    };
  }
  var open = XMLHttpRequest.prototype.open, send = XMLHttpRequest.prototype.send;
  XMLHttpRequest.prototype.open = function (method, url) {
    this._vpnBlocked = blocked(url);
    return open.apply(this, arguments);
  };
  XMLHttpRequest.prototype.send = function () {
    if (!this._vpnBlocked) return send.apply(this, arguments);
    var x = this;
    setTimeout(function () { if (x.onerror) x.onerror(new Error('VPN non attiva')); }, 0);
  };

  IPTV.Vpn = {
    /** Solo le verifiche della VPN: home è l'indirizzo del server di casa, se c'è. */
    block: function (home) {
      var h = null;
      try { h = home ? new URL(home) : null; } catch (e) { h = null; }
      allow = function (u) {
        return u.hostname === 'surfshark.com' || u.hostname === 'ipwho.is' ||
          (h !== null && u.host === h.host && u.pathname === '/api/network');
      };
    },
    open: function () { allow = null; },
  };
})();
