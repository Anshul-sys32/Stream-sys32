package io.sys32.stream

import android.app.*
import android.content.Intent
import android.net.*
import android.os.IBinder
import android.os.PowerManager
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import java.io.*
import java.net.*
import java.security.*
import java.security.cert.X509Certificate
import java.util.Locale
import java.util.concurrent.*
import java.util.concurrent.atomic.*
import javax.net.ssl.*

class RelayService : Service() {
    companion object {
        private const val PORT = 9443
        private const val CHANNEL = "relay"
        @Volatile private var state = "Stopped"
        @Volatile private var pair = ""
        @Volatile private var tlsDiagnostic = ""
        private val count = AtomicInteger()
        private val uploaded = AtomicLong()
        fun snapshot() = "$state\nActive connections: ${count.get()}\nUploaded: ${uploaded.get() / 1048576} MiB\n$tlsDiagnostic"
        fun pairing() = pair
    }
    private val cm by lazy { getSystemService(CONNECTIVITY_SERVICE) as ConnectivityManager }
    private val workers = Executors.newCachedThreadPool()
    private val active = ConcurrentHashMap.newKeySet<Socket>()
    private val permits = Semaphore(16)
    private val lifecycleLock = Any()
    @Volatile private var running = false
    @Volatile private var cell: Network? = null
    @Volatile private var server: SSLServerSocket? = null
    private var registered = false
    private var wake: PowerManager.WakeLock? = null
    private var thermalListener: PowerManager.OnThermalStatusChangedListener? = null
    @Volatile private var stopReason: String? = null
    private val callback = object : ConnectivityManager.NetworkCallback() {
        override fun onCapabilitiesChanged(network: Network, caps: NetworkCapabilities) {
            if (running && caps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) && caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED)) {
                synchronized(lifecycleLock) {
                    if (cell != network) { closeActive(); cell = network }
                }
                if (pair.isNotBlank()) state = "Ready • cellular validated"
            } else if (cell == network) onLost(network)
        }
        override fun onLost(network: Network) {
            synchronized(lifecycleLock) {
                if (cell == network) { cell = null; closeActive(); if (running) state = "Waiting for cellular data" }
            }
        }
    }
    override fun onBind(intent: Intent?): IBinder? = null
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == "STOP") { stopSelf(); return START_NOT_STICKY }
        if (running) return START_NOT_STICKY
        val address = intent?.getStringExtra("address") ?: run { stopSelf(); return START_NOT_STICKY }
        val allowed = RelayConfig.publishingHosts(intent.getStringExtra("hosts").orEmpty())
        if (!RelayConfig.privateIpv4(address) || allowed == null) {
            stopReason = "Stopped: invalid relay configuration"
            state = stopReason!!
            stopSelf()
            return START_NOT_STICKY
        }
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(NotificationChannel(CHANNEL, "Streaming relay", NotificationManager.IMPORTANCE_LOW))
        val stop = PendingIntent.getService(this, 1, Intent(this, RelayService::class.java).setAction("STOP"), PendingIntent.FLAG_IMMUTABLE)
        val open = PendingIntent.getActivity(this, 2, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        startForeground(1, Notification.Builder(this, CHANNEL).setSmallIcon(android.R.drawable.ic_media_play)
            .setContentTitle("Stream-sys32 cellular relay").setContentText("Streaming network isolation active when connected")
            .setContentIntent(open).setOngoing(true).addAction(Notification.Action.Builder(null, "Stop", stop).build()).build())
        running = true; pair = ""; tlsDiagnostic = ""; uploaded.set(0); state = "Starting relay"; stopReason = null
        try {
            wake = (getSystemService(POWER_SERVICE) as PowerManager).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "StreamSys32:Relay").apply {
                setReferenceCounted(false); acquire()
            }
            if (android.os.Build.VERSION.SDK_INT >= 29) {
                val power = getSystemService(PowerManager::class.java)
                val listener = PowerManager.OnThermalStatusChangedListener { thermal ->
                    if (thermal >= PowerManager.THERMAL_STATUS_CRITICAL && running) {
                        stopReason = "Stopped: phone temperature critical"
                        stopSelf()
                    }
                }
                thermalListener = listener
                power.addThermalStatusListener(listener)
                if (power.currentThermalStatus >= PowerManager.THERMAL_STATUS_CRITICAL) {
                    stopReason = "Stopped: phone temperature critical"; stopSelf(); return START_NOT_STICKY
                }
            }
            cm.requestNetwork(NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_CELLULAR)
                .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET).build(), callback)
            registered = true
            workers.execute { listen(address, allowed) }
        } catch (_: Exception) { stopReason = "Could not start cellular relay"; state = stopReason!!; stopSelf() }
        return START_NOT_STICKY
    }

    private fun listen(address: String, allowed: Set<String>) {
        try {
            val local = InetAddress.getByName(address)
            require(local is Inet4Address && local.isSiteLocalAddress)
            val (context, fingerprint) = try { tlsContext() } catch (_: Exception) {
                stopReason = "Stopped: relay TLS certificate self-test failed"
                state = stopReason!!
                stopSelf()
                return
            }
            val token = android.util.Base64.encodeToString(ByteArray(32).also { SecureRandom().nextBytes(it) },
                android.util.Base64.NO_WRAP or android.util.Base64.URL_SAFE)
            val listener = context.serverSocketFactory.createServerSocket() as SSLServerSocket
            listener.enabledProtocols = arrayOf("TLSv1.2")
            listener.bind(InetSocketAddress(local, PORT))
            synchronized(lifecycleLock) {
                if (!running) { listener.close(); return }
                server = listener
                pair = "$address:$PORT\n$fingerprint\n$token"
                state = "Listening on $address:$PORT • " + if (cell == null) "waiting for cellular" else "cellular ready"
            }
            while (running) {
                val client = listener.accept() as SSLSocket
                if (!permits.tryAcquire()) { client.close(); continue }
                synchronized(lifecycleLock) {
                    if (!running) { client.close(); permits.release(); return }
                    active.add(client)
                }
                try { workers.execute { handle(client, token, allowed) } }
                catch (_: RejectedExecutionException) { active.remove(client); client.close(); permits.release() }
            }
        } catch (_: Exception) {
            if (running) { stopReason = "Relay listener failed"; state = stopReason!!; stopSelf() }
        }
    }
    // Use an EC signing key in AndroidKeyStore, avoiding RSA-PSS provider
    // interoperability differences. The old RSA alias is left untouched.
    private fun tlsContext(): Pair<SSLContext, String> {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        val alias = "stream-sys32-relay-ec-v2"
        if (!ks.containsAlias(alias)) {
            val generator = KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore")
            generator.initialize(KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_SIGN)
                .setAlgorithmParameterSpec(java.security.spec.ECGenParameterSpec("secp256r1"))
                .setDigests(KeyProperties.DIGEST_SHA256, KeyProperties.DIGEST_SHA384, KeyProperties.DIGEST_SHA512)
                .setCertificateSubject(javax.security.auth.x500.X500Principal("CN=Stream-sys32 Relay"))
                .setCertificateNotBefore(java.util.Date(System.currentTimeMillis()-86400000L))
                .setCertificateNotAfter(java.util.Date(System.currentTimeMillis()+315360000000L))
                .build())
            generator.generateKeyPair()
        }
        val cert = ks.getCertificate(alias) as X509Certificate
        val key = ks.getKey(alias, null) as PrivateKey
        val fingerprint = MessageDigest.getInstance("SHA-256").digest(cert.encoded).joinToString("") { "%02x".format(it.toInt() and 255) }
        fun supports(type: String?) = type == "EC" || type == "ECDSA" || type == "EC_EC"
        val manager = object : X509ExtendedKeyManager() {
            override fun getClientAliases(keyType: String?, issuers: Array<out Principal>?) = null
            override fun chooseClientAlias(keyType: Array<out String>?, issuers: Array<out Principal>?, socket: Socket?) = null
            override fun getServerAliases(keyType: String?, issuers: Array<out Principal>?) = if (supports(keyType)) arrayOf(alias) else null
            override fun chooseServerAlias(keyType: String?, issuers: Array<out Principal>?, socket: Socket?) = if (supports(keyType)) alias else null
            override fun chooseEngineServerAlias(keyType: String?, issuers: Array<out Principal>?, engine: SSLEngine?) = if (supports(keyType)) alias else null
            override fun getCertificateChain(name: String?) = if (name == alias) arrayOf(cert) else null
            override fun getPrivateKey(name: String?) = if (name == alias) key else null
        }
        val context = SSLContext.getInstance("TLS").apply { init(arrayOf<KeyManager>(manager), null, SecureRandom()) }
        // Prove that the device can present this certificate and sign a TLS
        // handshake before advertising any credentials. No external network.
        verifyLocalTls(context, cert)
        return context to fingerprint
    }

    private fun verifyLocalTls(context: SSLContext, certificate: X509Certificate) {
        val pin = MessageDigest.getInstance("SHA-256").digest(certificate.encoded)
        val trust = object : X509TrustManager {
            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
            override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) =
                throw java.security.cert.CertificateException("Client authentication not supported")
            override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
                if (chain.isEmpty() || !MessageDigest.isEqual(pin, MessageDigest.getInstance("SHA-256").digest(chain[0].encoded)))
                    throw java.security.cert.CertificateException("Relay self-test pin mismatch")
            }
        }
        val loopback = InetAddress.getByName("127.0.0.1")
        val clientContext = SSLContext.getInstance("TLS").apply { init(null, arrayOf<TrustManager>(trust), SecureRandom()) }
        (context.serverSocketFactory.createServerSocket() as SSLServerSocket).use { listener ->
            listener.enabledProtocols = arrayOf("TLSv1.2")
            listener.soTimeout = 5000
            listener.bind(InetSocketAddress(loopback, 0))
            val serverTest = workers.submit {
                (listener.accept() as SSLSocket).use { peer ->
                    peer.soTimeout = 5000
                    peer.startHandshake()
                    peer.outputStream.write(42)
                    peer.outputStream.flush()
                }
            }
            try {
                Socket().use { raw ->
                    raw.connect(InetSocketAddress(loopback, listener.localPort), 5000)
                    (clientContext.socketFactory.createSocket(raw, "127.0.0.1", listener.localPort, true) as SSLSocket).use { client ->
                        client.enabledProtocols = arrayOf("TLSv1.2")
                        client.soTimeout = 5000
                        client.startHandshake()
                        check(client.inputStream.read() == 42)
                    }
                }
                serverTest.get(5, TimeUnit.SECONDS)
            } finally { serverTest.cancel(true) }
        }
    }

    private fun line(input: InputStream, max: Int = 512): String {
        val bytes = ByteArrayOutputStream()
        while (bytes.size() <= max) {
            val b = input.read()
            if (b == -1) throw EOFException()
            if (b == 10) return bytes.toString("US-ASCII")
            if (b !in 32..126) throw IOException("Invalid request")
            bytes.write(b)
        }
        throw IOException("Request too long")
    }
    private fun publicAddress(ip: InetAddress): Boolean {
        val b = ip.address
        if (ip.isAnyLocalAddress || ip.isLoopbackAddress || ip.isLinkLocalAddress || ip.isSiteLocalAddress || ip.isMulticastAddress) return false
        if (b.size == 16) return (b[0].toInt() and 0xfe) != 0xfc && (b[0].toInt() and 0xe0) == 0x20
        val a = b[0].toInt() and 255; val second = b[1].toInt() and 255
        return a in 1..223 && a != 127 && !(a == 100 && second in 64..127) &&
            !(a == 198 && second in 18..19)
    }
    private fun handle(client: SSLSocket, token: String, allowed: Set<String>) {
        var upstream: Socket? = null
        var counted = false
        try {
            client.soTimeout = 10000
            try {
                client.startHandshake()
                tlsDiagnostic = ""
            } catch (ex: Exception) {
                tlsDiagnostic = "PC TLS handshake failed (" + ex.javaClass.simpleName + "). Update both apps and retry pairing."
                return
            }
            val input = client.inputStream
            val protocol = line(input)
            if (protocol !in setOf("SS32/1","SS32/FANOUT/1","SS32/CHECK/1")) return
            if (!MessageDigest.isEqual(line(input).toByteArray(Charsets.US_ASCII), token.toByteArray(Charsets.US_ASCII))) {
                if (protocol == "SS32/CHECK/1") {
                    client.outputStream.write("NO\n".toByteArray(Charsets.US_ASCII))
                    client.outputStream.flush()
                }
                return
            }
            if (protocol == "SS32/CHECK/1") {
                val reply = if (cell != null) "OK\n" else "NC\n"
                client.outputStream.write(reply.toByteArray(Charsets.US_ASCII))
                client.outputStream.flush()
                return
            }
            if (protocol == "SS32/FANOUT/1") {
                handleFanout(client, input, allowed)
                return
            }
            val host = line(input).lowercase(Locale.ROOT)
            val port = line(input).toIntOrNull() ?: return
            if (host !in allowed || port !in setOf(1935, 443)) return
            val network = cell ?: throw IOException("No cellular network")
            val candidates = network.getAllByName(host).filter(::publicAddress)
            var connected: Socket? = null
            for (ip in candidates) {
                val candidate = network.socketFactory.createSocket()
                try {
                    synchronized(lifecycleLock) {
                        if (!running || cell != network) throw IOException("Cellular lost")
                        active.add(candidate)
                    }
                    candidate.connect(InetSocketAddress(ip, port), 5000)
                    if (cell != network) throw IOException("Cellular changed")
                    connected = candidate
                    break
                } catch (_: IOException) { active.remove(candidate); candidate.close() }
            }
            upstream = connected ?: throw IOException("Cellular connection failed")
            client.outputStream.write("OK\n".toByteArray(Charsets.US_ASCII)); client.outputStream.flush()
            client.soTimeout = 0; upstream.soTimeout = 0
            count.incrementAndGet(); counted = true
            val remote = upstream
            val reply = workers.submit {
                try { remote.inputStream.copyTo(client.outputStream, 32768) }
                catch (_: IOException) {} finally { runCatching { client.close() }; runCatching { remote.close() } }
            }
            try {
                val buffer = ByteArray(32768)
                while (running && cell == network) {
                    val n = input.read(buffer)
                    if (n < 0) break
                    remote.outputStream.write(buffer, 0, n); uploaded.addAndGet(n.toLong())
                }
            } finally { runCatching { remote.close() }; reply.cancel(true) }
        } catch (_: Exception) {
            // Never log pairing secrets, URLs or stream keys.
        } finally {
            upstream?.let { active.remove(it); runCatching { it.close() } }
            active.remove(client); runCatching { client.close() }
            if (counted) count.decrementAndGet()
            permits.release()
        }
    }
    private fun handleFanout(client: SSLSocket, input: InputStream, allowed: Set<String>) {
        val n = line(input).toIntOrNull() ?: throw IOException("Invalid output count")
        require(n in 1..16)
        val network = cell ?: throw IOException("No cellular network")
        val targets = (0 until n).map {
            val scheme = line(input)
            val host = line(input).lowercase(Locale.ROOT)
            val port = line(input).toIntOrNull() ?: throw IOException("Invalid port")
            val app = line(input)
            val key = line(input)
            require(scheme in setOf("rtmp","rtmps") && host in allowed && port in setOf(443,1935))
            require(app.isNotBlank() && key.isNotBlank())
            RtmpTarget(scheme == "rtmps",host,port,app,key)
        }
        require(targets.distinctBy { it.host to it.key }.size == targets.size)
        val lock = Any()
        fun send(message: String) = synchronized(lock) {
            runCatching { client.outputStream.write((message+"\n").toByteArray(Charsets.US_ASCII)); client.outputStream.flush() }
        }
        send("OK")
        client.soTimeout = 0
        count.incrementAndGet()
        try {
            FlvFanout(targets, { target -> openCellular(network,target.host,target.port) },
                { socket -> active.remove(socket); runCatching { socket.close() } },
                { i,status -> send("S $i $status") }, { bytes -> uploaded.addAndGet(bytes) }).run(input)
        } finally { count.decrementAndGet() }
    }
    private fun openCellular(network: Network, host: String, port: Int): Socket {
        for (ip in network.getAllByName(host).filter(::publicAddress)) {
            val socket = network.socketFactory.createSocket()
            try {
                synchronized(lifecycleLock) {
                    if (!running || cell != network) throw IOException("Cellular lost")
                    active.add(socket)
                }
                socket.connect(InetSocketAddress(ip,port),5000)
                if (cell != network) throw IOException("Cellular changed")
                return socket
            } catch (_: IOException) { active.remove(socket); socket.close() }
        }
        throw IOException("Cellular connection failed")
    }
    private fun closeActive() { active.forEach { runCatching { it.close() } } }
    override fun onDestroy() {
        synchronized(lifecycleLock) {
            running = false; cell = null; pair = ""; runCatching { server?.close() }; closeActive()
        }
        if (registered) runCatching { cm.unregisterNetworkCallback(callback) }
        if (android.os.Build.VERSION.SDK_INT >= 29) thermalListener?.let {
            getSystemService(PowerManager::class.java).removeThermalStatusListener(it)
        }
        workers.shutdownNow()
        wake?.let { if (it.isHeld) it.release() }
        state = stopReason ?: "Stopped"
        super.onDestroy()
    }
}
