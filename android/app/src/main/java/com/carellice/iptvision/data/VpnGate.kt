package com.carellice.iptvision.data

import android.app.Application
import android.content.Context
import android.content.Intent
import android.database.ContentObserver
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.net.Uri
import android.os.Handler
import android.os.Looper
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import okhttp3.OkHttpClient
import java.io.IOException
import java.net.InetAddress
import java.net.Socket
import java.util.concurrent.Executors
import javax.net.SocketFactory

/** Prima di ogni altra cosa si legge "Solo con VPN": nessuna connessione parte senza saperlo. */
class App : Application() {
    override fun onCreate() {
        super.onCreate()
        VpnGate.init(this)
    }
}

/**
 * "Solo con VPN": D Vision usa la rete solo mentre D Net (dev.vuppienne) ha accesa la VPN per internet,
 * Surfshark o Proton; Tailscale da solo non conta. Nel dubbio resta bloccata. Due protezioni insieme:
 * - ogni connessione nuova passa da [check], che chiede a D Net se la VPN è accesa in quel momento;
 * - il processo è legato alla rete della VPN: se cade, le sue connessioni falliscono invece di uscire in chiaro.
 */
object VpnGate {
    const val DNET = "dev.vuppienne"
    /** D Net (dalla 0.19.0) risponde qui con una riga: colonna "internet", 1 = VPN accesa. */
    private val status = Uri.parse("content://$DNET.status")

    private lateinit var app: Application
    private val cm by lazy { app.getSystemService(ConnectivityManager::class.java) }
    private val prefs by lazy { app.getSharedPreferences("settings", Context.MODE_PRIVATE) }
    private val main = Handler(Looper.getMainLooper())
    private val worker = Executors.newSingleThreadExecutor()
    @Volatile private var on = false
    @Volatile private var vpn: Network? = null
    private var observing = false

    /** Adesso non si può usare la rete: "Solo con VPN" è acceso e la VPN no. */
    var blocked by mutableStateOf(false); private set
    /** Chiamata sul thread principale quando [blocked] cambia. */
    var onChange: ((Boolean) -> Unit)? = null

    val installed get() = runCatching { app.packageManager.getPackageInfo(DNET, 0) }.isSuccess
    /** Una D Net più vecchia della 0.19.0 non dice se la VPN è accesa. */
    val outdated get() = installed && app.packageManager.resolveContentProvider(status.authority!!, 0) == null
    val openDNet: Intent? get() = app.packageManager.getLaunchIntentForPackage(DNET)

    var enabled: Boolean
        get() = on
        set(v) {
            if (v == on) return
            prefs.edit().putBoolean("vpnOnly", v).apply()
            if (v) start() else stop()
        }

    fun init(app: Application) {
        this.app = app
        if (prefs.getBoolean("vpnOnly", false)) start()
    }

    /** Da chiamare anche al ritorno in primo piano: D Net può essere stata installata o aggiornata intanto. */
    fun refresh() {
        if (!on) return
        observe()
        worker.execute { val b = on && !open(); main.post { show(b) } }
    }

    /** Prima di ogni connessione: si legge da D Net, senza fidarsi dell'ultimo stato saputo. */
    fun check() {
        if (!on || open()) return
        refresh()
        throw IOException("«Solo con VPN» è acceso e la VPN di D Net è spenta")
    }

    /** Mette [check] davanti a ogni richiesta e a ogni connessione nuova (anche nei reindirizzamenti e nei nuovi tentativi). */
    fun guard(b: OkHttpClient.Builder): OkHttpClient.Builder =
        b.socketFactory(Sockets).addInterceptor { chain -> check(); chain.proceed(chain.request()) }

    // Senza una rete VPN non si interroga D Net: la farebbe partire per niente.
    private fun open() = vpn != null && try {
        app.contentResolver.query(status, null, null, null, null)?.use { it.moveToFirst() && it.getInt(0) == 1 } == true
    } catch (_: Exception) { false }

    private fun show(b: Boolean) {
        if (b == blocked) return
        blocked = b
        onChange?.invoke(b)
    }

    private fun start() {
        on = true
        use(cm.allNetworks.firstOrNull { cm.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true })
        cm.registerNetworkCallback(
            NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_VPN).removeCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build(),
            networks,
        )
        observe()
        show(!open()) // subito, prima che parta qualsiasi richiesta
    }

    private fun stop() {
        on = false
        cm.unregisterNetworkCallback(networks)
        if (observing) app.contentResolver.unregisterContentObserver(observer)
        observing = false
        vpn = null
        cm.bindProcessToNetwork(null)
        show(false)
    }

    /** D Net ricrea la rete a ogni cambio di configurazione. Persa la VPN si resta legati a quella che non c'è più: niente esce in chiaro. */
    private fun use(network: Network?) {
        vpn = network
        if (network != null) cm.bindProcessToNetwork(network)
    }

    private val networks = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) { if (on) { use(network); refresh() } }
        override fun onLost(network: Network) { if (vpn == network) { use(null); refresh() } }
    }

    private val observer = object : ContentObserver(main) {
        override fun onChange(selfChange: Boolean) = refresh()
    }

    /** Senza D Net (o con una vecchia) Android rifiuta: si riprova a ogni [refresh]. */
    @Synchronized private fun observe() {
        if (!observing) observing = runCatching { app.contentResolver.registerContentObserver(status, false, observer) }.isSuccess
    }

    private object Sockets : SocketFactory() {
        private val real = getDefault()
        override fun createSocket(): Socket { check(); return real.createSocket() }
        override fun createSocket(host: String, port: Int): Socket { check(); return real.createSocket(host, port) }
        override fun createSocket(host: String, port: Int, local: InetAddress, localPort: Int): Socket { check(); return real.createSocket(host, port, local, localPort) }
        override fun createSocket(host: InetAddress, port: Int): Socket { check(); return real.createSocket(host, port) }
        override fun createSocket(host: InetAddress, port: Int, local: InetAddress, localPort: Int): Socket { check(); return real.createSocket(host, port, local, localPort) }
    }
}
