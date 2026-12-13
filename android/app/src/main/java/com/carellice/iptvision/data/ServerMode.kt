package com.carellice.iptvision.data

import android.os.Build
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.net.ConnectException
import java.net.SocketTimeoutException
import java.net.UnknownHostException
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLException

/**
 * "Server di casa": IPTVISION installato su CasaOS (la versione web) fa da server Xtream per l'app.
 * Collegata al server, l'app usa come server Xtream l'indirizzo di casa, come utente l'account
 * del server e come password il gettone di questo dispositivo: liste, guida, flussi e download
 * passano da casa e l'account IPTV vero resta solo sul server.
 * Preferiti, posizioni e "Continua a guardare" sono quelli dell'account, uguali su ogni dispositivo.
 */
class ServerException(message: String) : Exception(message)

data class ServerLogin(val username: String, val token: String, val hasXtream: Boolean)

/** Un profilo dell'account del server: preferiti, Continua a guardare e La mia lista suoi. */
data class Profile(val id: Int, val name: String, val hasPin: Boolean)

/** Profili dell'account e quello in uso su questo dispositivo, da {"current", "profiles"} del server. */
data class Profiles(val current: Int, val list: List<Profile>) {
    companion object {
        fun from(o: JSONObject): Profiles {
            val a = o.optJSONArray("profiles") ?: JSONArray()
            return Profiles(o.optInt("current"), (0 until a.length()).map { i ->
                a.getJSONObject(i).let { Profile(it.getInt("id"), it.getString("name"), it.optBoolean("hasPin")) }
            })
        }
    }
}

object ServerApi {
    private val json = "application/json; charset=utf-8".toMediaType()
    private val http by lazy { XtreamClient.http.newBuilder().callTimeout(30, TimeUnit.SECONDS).followRedirects(false).build() }

    /** Porta di IPTVISION su CasaOS quando nell'indirizzo non c'è. */
    const val DEFAULT_PORT = 8765

    /** "192.168.1.10" → "http://192.168.1.10:8765"; con https o con la porta resta com'è, senza "/" finale. */
    fun normalizeUrl(input: String): String {
        var s = input.trim().trimEnd('/')
        if (s.isEmpty()) return s
        val hasScheme = s.startsWith("http://", true) || s.startsWith("https://", true)
        if (!hasScheme) {
            val hostPart = s.substringBefore('/')
            s = "http://$s"
            if (!hostPart.contains(':')) s = s.replaceFirst(hostPart, "$hostPart:$DEFAULT_PORT")
        }
        return s
    }

    val deviceName: String
        get() = "IPTVISION Android · ${Build.MANUFACTURER.replaceFirstChar { it.uppercase() }} ${Build.MODEL}".take(80)

    suspend fun login(url: String, username: String, password: String, register: Boolean, invite: String): ServerLogin {
        val body = JSONObject().put("username", username).put("password", password).put("device", deviceName)
            .put("register", register).put("invite", invite)
        val o = call(url, "POST", "/api/device/login", null, body)
        return ServerLogin(o.getString("username"), o.getString("token"), o.optBoolean("hasXtream"))
    }

    /** Porta sul server l'account IPTV che c'era su questo dispositivo (se il server non ne ha uno). */
    suspend fun sendXtream(url: String, token: String, account: XtreamAccount, alias: String = "") {
        call(url, "POST", "/api/xtream", token, JSONObject().put("server", account.server).put("username", account.username).put("password", account.password).put("alias", alias))
    }

    /** Le liste IPTV del server, senza password. */
    suspend fun lists(url: String, token: String): List<SavedList> {
        val a = call(url, "GET", "/api/xtream/lists", token, null).getJSONArray("list")
        return (0 until a.length()).map { i ->
            val o = a.getJSONObject(i)
            SavedList(o.getString("alias"), o.getString("server"), o.getString("username"), "",
                if (o.isNull("expiresAt")) null else o.getLong("expiresAt"), o.getInt("index"), o.optBoolean("active"))
        }
    }

    /** Il server passa alla lista [index]; torna lo stato (preferiti e posizioni). */
    suspend fun useList(url: String, token: String, index: Int): JSONObject = call(url, "POST", "/api/xtream/lists/$index/use", token, JSONObject())

    suspend fun removeList(url: String, token: String, index: Int) { call(url, "DELETE", "/api/xtream/lists/$index", token, null) }

    suspend fun importNative(url: String, token: String, data: JSONObject): JSONObject = call(url, "POST", "/api/import-native", token, data)

    /** Preferiti e posizioni; null se il server ha già la revisione [since]. */
    suspend fun state(url: String, token: String, since: Int?): JSONObject? {
        val o = call(url, "GET", "/api/state" + (since?.let { "?since=$it" } ?: ""), token, null)
        return if (o.optBoolean("unchanged")) null else o
    }

    suspend fun ops(url: String, token: String, ops: JSONArray): JSONObject = call(url, "POST", "/api/ops", token, JSONObject().put("ops", ops))

    // Profili (server 2.14.0 e successivi; i server più vecchi rispondono 404).
    suspend fun profiles(url: String, token: String): Profiles = Profiles.from(call(url, "GET", "/api/profiles", token, null))

    suspend fun addProfile(url: String, token: String, name: String, pin: String): Profiles =
        Profiles.from(call(url, "POST", "/api/profiles", token, JSONObject().put("name", name).put("pin", pin)))

    /** Passa questo dispositivo al profilo [id]: torna profili e stato (preferiti e posizioni) del profilo. */
    suspend fun useProfile(url: String, token: String, id: Int, pin: String): JSONObject =
        call(url, "POST", "/api/profiles/$id/use", token, JSONObject().put("pin", pin))

    /** Nome e PIN del profilo in uso; [pin] null lascia quello di prima, "" lo toglie. */
    suspend fun editProfile(url: String, token: String, id: Int, name: String, pin: String?): Profiles =
        Profiles.from(call(url, "POST", "/api/profiles/$id", token, JSONObject().put("name", name).apply { if (pin != null) put("pin", pin) }))

    suspend fun removeProfile(url: String, token: String, id: Int, pin: String): Profiles =
        Profiles.from(call(url, "POST", "/api/profiles/$id/delete", token, JSONObject().put("pin", pin)))

    /** Come esce su Internet il server di casa: VPN sì o no, paese, indirizzo ("label" è già pronto da mostrare). */
    suspend fun network(url: String, token: String): JSONObject = call(url, "GET", "/api/network", token, null)

    /** Flusso diretto per questo dispositivo: acceso, film e canali arrivano dal provider senza passare da casa. */
    suspend fun setDirect(url: String, token: String, on: Boolean): Boolean = try {
        call(url, "POST", "/api/device/direct", token, JSONObject().put("direct", on)).optBoolean("direct")
    } catch (e: ServerException) {
        // I server prima della 2.32.0 non hanno l'indirizzo e rispondono "Non trovato".
        throw if (e.message == "Non trovato") ServerException("Il server di casa non ha ancora il flusso diretto: aggiornalo alla versione 2.32.0 o successiva (sudo iptvision-aggiorna) e riprova.") else e
    }

    /**
     * Come esce su Internet questo dispositivo (con il flusso diretto è questa la rete che conta):
     * come fa il server, prima Surfshark (dice anche se è una sua VPN), poi un servizio generico.
     */
    suspend fun ownNetwork(): JSONObject = withContext(Dispatchers.IO) {
        fun get(u: String) = XtreamClient.http.newCall(Request.Builder().url(u).header("Accept", "application/json").build()).execute()
            .use { if (!it.isSuccessful) throw IOException("HTTP ${it.code}"); JSONObject(it.body?.string() ?: "{}") }
        fun str(o: JSONObject, k: String) = o.optString(k).trim().takeIf { it.isNotEmpty() && !o.isNull(k) }
        val country = { code: String?, name: String? -> code?.takeIf { it.length == 2 }?.let { java.util.Locale("", it).getDisplayCountry(java.util.Locale.ITALIAN) } ?: name }
        val (ip, place, vpn) = try {
            val o = get("https://surfshark.com/api/v1/server/user")
            Triple(str(o, "ip"), country(str(o, "countryCode"), str(o, "country")), if (o.has("secured")) o.optBoolean("secured") else null)
        } catch (e: Exception) {
            try {
                val o = get("https://ipwho.is/?fields=ip,success,country,country_code")
                Triple(str(o, "ip"), country(str(o, "country_code"), str(o, "country")), null)
            } catch (e: Exception) { return@withContext JSONObject().put("label", "Questo dispositivo non raggiunge Internet").put("vpn", JSONObject.NULL) }
        }
        val where = listOfNotNull(place, ip).joinToString(" · ")
        JSONObject().put("label", when (vpn) { true -> "VPN attiva · $where"; false -> "VPN non attiva · $where"; null -> where }).put("vpn", vpn ?: JSONObject.NULL)
    }

    /** Velocità di Internet del server di casa in Mb/s, null se non si sa. */
    suspend fun speed(url: String, token: String): Double? =
        call(url, "GET", "/api/speedtest", token, null).optDouble("mbps").takeUnless { it.isNaN() }

    suspend fun logout(url: String, token: String) {
        try { call(url, "POST", "/api/logout", token, JSONObject()) } catch (_: Exception) { /* già scollegato */ }
    }

    private suspend fun call(url: String, method: String, path: String, token: String?, body: JSONObject?): JSONObject = withContext(Dispatchers.IO) {
        val req = Request.Builder().url(url + path).apply {
            if (token != null) header("Authorization", "Bearer $token")
            when (method) {
                "POST" -> post((body ?: JSONObject()).toString().toRequestBody(json))
                "DELETE" -> delete()
                else -> get()
            }
        }.build()
        try {
            http.newCall(req).execute().use { resp ->
                val text = resp.body?.string() ?: ""
                if (resp.code in 300..399) throw ServerException("Il server risponde con un reindirizzamento: controlla se l'indirizzo è http o https.")
                if (resp.code == 401 && token != null) throw ServerException("Sessione del server scaduta: ricollega il server dalle impostazioni.")
                // Le risposte che sono un elenco arrivano dentro "list".
                val o = try { if (text.trimStart().startsWith("[")) JSONObject().put("list", JSONArray(text)) else JSONObject(text.ifEmpty { "{}" }) } catch (_: Exception) {
                    throw ServerException("A questo indirizzo non risponde IPTVISION. Controlla indirizzo e porta.")
                }
                if (!resp.isSuccessful) throw ServerException(o.optString("error").ifEmpty { "Errore del server (${resp.code})." })
                o
            }
        } catch (e: ServerException) {
            throw e
        } catch (e: UnknownHostException) {
            throw ServerException("Server non trovato: controlla l'indirizzo.")
        } catch (e: ConnectException) {
            throw ServerException("Server non raggiungibile: controlla indirizzo, porta e che il telefono sia nella stessa rete (o su Tailscale).")
        } catch (e: SocketTimeoutException) {
            throw ServerException("Il server non risponde: riprova tra poco.")
        } catch (e: SSLException) {
            throw ServerException("Connessione sicura non riuscita: con l'indirizzo IP di casa usa http://, non https://.")
        } catch (e: IOException) {
            throw ServerException("Server non raggiungibile: ${e.message ?: "errore di rete"}.")
        } catch (e: IllegalArgumentException) {
            throw ServerException("Indirizzo non valido.")
        }
    }
}
