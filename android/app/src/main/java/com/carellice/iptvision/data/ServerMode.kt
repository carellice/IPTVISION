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

/** Un profilo dell'account del server: preferiti, Continua a guardare e La mia lista suoi; [pinLength] 0 se il server non la conosce, [avatar] l'immagine scelta ("gruppo/personaggio"). */
data class Profile(val id: Int, val name: String, val hasPin: Boolean, val pinLength: Int = 0, val avatar: String? = null)

/** Le immagini tra cui scegliere, divise per film, serie o franchise. */
data class Avatar(val id: String, val name: String)
data class AvatarGroup(val name: String, val avatars: List<Avatar>)

/** Profili dell'account e quello in uso su questo dispositivo, da {"current", "profiles"} del server. */
data class Profiles(val current: Int, val list: List<Profile>) {
    companion object {
        fun from(o: JSONObject): Profiles {
            val a = o.optJSONArray("profiles") ?: JSONArray()
            return Profiles(o.optInt("current"), (0 until a.length()).map { i ->
                a.getJSONObject(i).let { Profile(it.getInt("id"), it.getString("name"), it.optBoolean("hasPin"), it.optInt("pinLength"), it.optString("avatar").ifEmpty { null }) }
            })
        }
    }
}

object ServerApi {
    private val json = "application/json; charset=utf-8".toMediaType()
    private val http by lazy { XtreamClient.http.newBuilder().callTimeout(30, TimeUnit.SECONDS).followRedirects(false).build() }

    /** Porta di IPTVISION su CasaOS quando nell'indirizzo non c'è. */
    const val DEFAULT_PORT = 8765
    private const val NOT_DVISION = "A questo indirizzo non risponde D Vision. Controlla indirizzo e porta."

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
        get() = "D Vision Android · ${Build.MANUFACTURER.replaceFirstChar { it.uppercase() }} ${Build.MODEL}".take(80)

    /** Il server risponde ed è D Vision, anche se la sessione è scaduta: non serve il gettone. */
    suspend fun reachable(url: String): Boolean = withContext(Dispatchers.IO) {
        try {
            http.newBuilder().callTimeout(8, TimeUnit.SECONDS).build().newCall(Request.Builder().url("$url/api/session").build()).execute()
                .use { it.isSuccessful && JSONObject(it.body?.string() ?: "").has("loggedIn") }
        } catch (_: Exception) { false }
    }

    suspend fun login(url: String, username: String, password: String, register: Boolean, invite: String): ServerLogin {
        val body = JSONObject().put("username", username).put("password", password).put("device", deviceName)
            .put("register", register).put("invite", invite)
        val o = call(url, "POST", "/api/device/login", null, body)
        return ServerLogin(o.getString("username"), o.getString("token"), o.optBoolean("hasXtream"))
    }

    /** Con il gettone di un dispositivo già collegato, uno nuovo per questo: niente password (vedi [SetupReceiver]). */
    suspend fun pair(url: String, token: String): ServerLogin {
        val o = try { call(url, "POST", "/api/device/pair", token, JSONObject().put("device", deviceName)) } catch (e: ServerException) {
            // La risposta di un server di prima dei collegamenti dal telefono.
            throw if (e.message == "Non trovato") ServerException("Per copiare dal telefono aggiorna D Vision sul server di casa.") else e
        }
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

    /** Collega Jellyfin all'account, per tutti i dispositivi: con {url, username, password}, o {url, token} se era già collegato qui. */
    suspend fun setJellyfin(url: String, token: String, login: JSONObject): JSONObject = call(url, "POST", "/api/jellyfin", token, login)

    suspend fun removeJellyfin(url: String, token: String): JSONObject = call(url, "DELETE", "/api/jellyfin", token, null)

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

    /** Immagine di un profilo ("" = la lettera); arriva da sola agli altri dispositivi. */
    suspend fun setAvatar(url: String, token: String, id: Int, avatar: String): Profiles =
        Profiles.from(call(url, "POST", "/api/profiles/$id/avatar", token, JSONObject().put("avatar", avatar)))

    suspend fun avatars(url: String, token: String): List<AvatarGroup> {
        // Un server più vecchio risponde con la sua pagina web al posto dell'elenco.
        val a = try { call(url, "GET", "/avatars/index.json", token, null).getJSONArray("list") } catch (e: ServerException) {
            throw if (e.message == NOT_DVISION) ServerException("Per scegliere un'immagine aggiorna D Vision sul server di casa.") else e
        }
        return (0 until a.length()).map { i ->
            val g = a.getJSONObject(i)
            val l = g.getJSONArray("avatars")
            AvatarGroup(g.getString("name"), (0 until l.length()).map { n -> l.getJSONObject(n).let { Avatar(it.getString("id"), it.getString("name")) } })
        }
    }

    suspend fun removeProfile(url: String, token: String, id: Int, pin: String): Profiles =
        Profiles.from(call(url, "POST", "/api/profiles/$id/delete", token, JSONObject().put("pin", pin)))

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
                    throw ServerException(NOT_DVISION)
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
