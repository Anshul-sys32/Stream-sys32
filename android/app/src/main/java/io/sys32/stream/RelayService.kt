package io.sys32.stream

import android.app.*
import android.content.Intent
import android.net.*
import android.os.IBinder
import android.os.PowerManager
import java.io.*
import java.net.*
import java.security.*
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
        @Volatile private var selectedUplink = RelayUplink.CELLULAR
        fun uplink() = selectedUplink
        @Volatile private var tlsDiagnostic = ""
        private val authenticated = AtomicInteger()
        private val handshakeFailures = AtomicInteger()
        @Volatile private var lastAuthenticatedProtocol = ""
        @Volatile private var aiStatus = "Camera AI: idle"
        private val count = AtomicInteger()
        private val uploaded = AtomicLong()
        private val discarded = AtomicLong()
        private val discardActive = AtomicInteger()
        fun snapshot() = "${if(discardActive.get()>0) "Ready • local stress test (discarding, no publishing)" else state}\nActive connections: ${count.get()}\n${if(discardActive.get()>0 || discarded.get()>0) "Discarded: ${discarded.get() / 1048576} MiB • Uploaded: ${uploaded.get() / 1048576} MiB" else "Uploaded: ${uploaded.get() / 1048576} MiB"}\nAuthenticated relay connections: ${authenticated.get()} · last TLS: ${lastAuthenticatedProtocol.ifBlank { "none" }}\nFailed/abandoned handshakes: ${handshakeFailures.get()}\n$tlsDiagnostic\n$aiStatus"
        fun pairing() = pair
        fun updateBlocked() = relayInUse
        @Volatile private var relayInUse = false
    }
    private val cm by lazy { getSystemService(CONNECTIVITY_SERVICE) as ConnectivityManager }
    private val workers = Executors.newCachedThreadPool()
    private val tunnelWatchdog=Executors.newSingleThreadScheduledExecutor()
    private val publisherPermits=Semaphore(16)
    private val active = ConcurrentHashMap.newKeySet<Socket>()
    private val uplinkSockets = ConcurrentHashMap.newKeySet<Socket>()
    private val permits = Semaphore(16)
    private val aiPermit = Semaphore(1)
    private val livePermit = Semaphore(1)
    private val phoneCameraPermit=Semaphore(1)
    private val lifecycleLock = Any()
    @Volatile private var running = false
    @Volatile private var uplinkNetwork: Network? = null
    @Volatile private var server: SSLServerSocket? = null
    private var registered = false
    private var wake: PowerManager.WakeLock? = null
    private var thermalListener: PowerManager.OnThermalStatusChangedListener? = null
    @Volatile private var stopReason: String? = null
    private var transport = NetworkCapabilities.TRANSPORT_CELLULAR
    private val callback = object : ConnectivityManager.NetworkCallback() {
        override fun onCapabilitiesChanged(network: Network, caps: NetworkCapabilities) {
            synchronized(lifecycleLock) {
                if (!running) return
                val eligible = caps.hasTransport(transport) &&
                    !caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN) &&
                    caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET) &&
                    caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED)
                if (eligible) {
                    if (uplinkNetwork != network) { closeUplink(); uplinkNetwork = network }
                    if (pair.isNotBlank()) state = "Ready • ${selectedUplink.label} validated"
                } else if (uplinkNetwork == network) {
                    uplinkNetwork = null; closeUplink()
                    if (pair.isNotBlank()) state = "Waiting for ${selectedUplink.label}"
                }
            }
        }
        override fun onLost(network: Network) {
            synchronized(lifecycleLock) {
                if (uplinkNetwork == network) { uplinkNetwork = null; closeUplink(); if (running && pair.isNotBlank()) state = "Waiting for ${selectedUplink.label}" }
            }
        }
    }
    override fun onBind(intent: Intent?): IBinder? = null
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        PhoneEventLog.init(this)
        if (intent?.action == "STOP") { stopSelf(); return START_NOT_STICKY }
        if (running) return START_NOT_STICKY
        val address = intent?.getStringExtra("address") ?: run { stopSelf(); return START_NOT_STICKY }
        val allowed = RelayConfig.publishingHosts(intent.getStringExtra("hosts").orEmpty())
        val choice = RelayUplink.parse(intent.getStringExtra("uplink"))
        if (!RelayConfig.privateIpv4(address) || allowed == null || choice == null) {
            stopReason = "Stopped: invalid relay configuration"
            state = stopReason!!
            stopSelf()
            return START_NOT_STICKY
        }
        selectedUplink = choice
        transport = if (choice == RelayUplink.WIFI) NetworkCapabilities.TRANSPORT_WIFI else NetworkCapabilities.TRANSPORT_CELLULAR
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(NotificationChannel(CHANNEL, "Streaming relay", NotificationManager.IMPORTANCE_LOW))
        val stop = PendingIntent.getService(this, 1, Intent(this, RelayService::class.java).setAction("STOP"), PendingIntent.FLAG_IMMUTABLE)
        val open = PendingIntent.getActivity(this, 2, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        startForeground(1, Notification.Builder(this, CHANNEL).setSmallIcon(android.R.drawable.ic_media_play)
            .setContentTitle("Stream-sys32 ${choice.label} relay").setContentText("Publishing uses only the selected validated uplink")
            .setContentIntent(open).setOngoing(true).addAction(Notification.Action.Builder(null, "Stop", stop).build()).build())
        PhoneEventLog.add("Relay starting"); running = true; relayInUse = true; pair = ""; tlsDiagnostic = ""; authenticated.set(0); handshakeFailures.set(0); lastAuthenticatedProtocol = ""; aiStatus = "Camera AI: idle"; uploaded.set(0); discarded.set(0); state = "Starting relay"; stopReason = null
        try {
            wake = (getSystemService(POWER_SERVICE) as PowerManager).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "StreamSys32:Relay").apply {
                setReferenceCounted(false); acquire()
            }
            if (android.os.Build.VERSION.SDK_INT >= 29) {
                val power = getSystemService(PowerManager::class.java)
                val listener = PowerManager.OnThermalStatusChangedListener { thermal ->
                    PhoneEventLog.add("Phone thermal status: $thermal")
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
            val request = NetworkRequest.Builder().addTransportType(transport)
                .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build()
            // Observe an existing Wi-Fi connection without bringing up another network.
            // Cellular retains the explicit request so it can coexist with the PC link.
            if (choice == RelayUplink.WIFI) cm.registerNetworkCallback(request, callback)
            else cm.requestNetwork(request, callback)
            registered = true
            workers.execute { listen(address, allowed) }
        } catch (_: Exception) { stopReason = "Could not start selected uplink relay"; state = stopReason!!; stopSelf() }
        return START_NOT_STICKY
    }

    private fun listen(address: String, allowed: Set<String>) {
        try {
            val local = InetAddress.getByName(address)
            require(local is Inet4Address && local.isSiteLocalAddress)
            var tlsStage = "identity creation"
            val identity = try {
                val value = RelayIdentity.create(local)
                tlsStage = "local handshake"
                value.verifyLocalTls()
                value
            } catch (ex: Exception) {
                tlsDiagnostic = "TLS $tlsStage: " + RelayIdentity.describeFailure(ex)
                android.util.Log.w("StreamSys32TLS", tlsDiagnostic)
                stopReason = "Stopped: relay TLS self-test failed"
                state = stopReason!!
                stopSelf()
                return
            }
            val context = identity.context
            val fingerprint = identity.fingerprint
            val token = android.util.Base64.encodeToString(ByteArray(32).also { SecureRandom().nextBytes(it) },
                android.util.Base64.NO_WRAP or android.util.Base64.URL_SAFE)
            val listener = context.serverSocketFactory.createServerSocket() as SSLServerSocket
            RelayIdentity.configureServer(listener)
            listener.bind(InetSocketAddress(local, PORT))
            synchronized(lifecycleLock) {
                if (!running) { listener.close(); return }
                server = listener
                pair = "$address:$PORT\n$fingerprint\n$token"
                state = if (uplinkNetwork == null) "Listening on $address:$PORT • waiting for ${selectedUplink.label}" else "Ready • ${selectedUplink.label} validated"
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
        var publisherPermit=false
        try {
            client.soTimeout = 15000
            try {
                client.useClientMode = false
                client.enabledProtocols = RelayIdentity.protocols(client.supportedProtocols)
                client.startHandshake()
            } catch (ex: Exception) {
                handshakeFailures.incrementAndGet()
                PhoneEventLog.add("TLS handshake failed: "+ex.javaClass.simpleName)
                val detail=RelayIdentity.describeFailure(ex)
                tlsDiagnostic = "Last incomplete TLS attempt: $detail. Check PC pairing or event log for the client-side error."
                android.util.Log.w("StreamSys32TLS", tlsDiagnostic)
                return
            }
            val input = client.inputStream
            val protocol = line(input)
            if (protocol !in setOf("SS32/1","SS32/FANOUT/1","SS32/FANOUT/2","SS32/DISCARD/1","SS32/RAWTEST/1","SS32/RAWAUDIO/1","SS32/CHECK/1","SS32/AI/1","SS32/LIVE/1","SS32/CAMERA/1")) return
            if (!MessageDigest.isEqual(line(input).toByteArray(Charsets.US_ASCII), token.toByteArray(Charsets.US_ASCII))) {
                if (protocol == "SS32/CHECK/1") {
                    client.outputStream.write("NO\n".toByteArray(Charsets.US_ASCII))
                    client.outputStream.flush()
                }
                return
            }
            authenticated.incrementAndGet(); lastAuthenticatedProtocol=client.session.protocol
            PhoneEventLog.add("Authenticated relay: "+protocol+" · "+client.session.protocol)
            tlsDiagnostic = "Relay authenticated ($protocol) · " + client.session.protocol
            if (protocol == "SS32/CHECK/1") {
                val reply = if (uplinkNetwork != null) "OK\n" else "NC\n"
                client.outputStream.write(reply.toByteArray(Charsets.US_ASCII))
                client.outputStream.flush()
                return
            }
            if (protocol == "SS32/RAWAUDIO/1") {
                if(!rawAudioPermit.tryAcquire())return
                count.incrementAndGet();discardActive.incrementAndGet()
                try {
                    client.soTimeout=15000
                    RawPhoneAudio.serve(input,client.outputStream){ bytes -> discarded.addAndGet(bytes) }
                } catch(e: EOFException){PhoneEventLog.add("Raw audio input ended")}
                catch(e: Exception){PhoneEventLog.add("Raw audio failed: "+e.javaClass.simpleName)}
                finally {discardActive.decrementAndGet();count.decrementAndGet();rawAudioPermit.release()}
                return
            }
            if (protocol == "SS32/RAWTEST/1") {
                if(!rawEncoderPermit.tryAcquire())return
                count.incrementAndGet();discardActive.incrementAndGet()
                try {
                    val w=line(input).toInt();val h=line(input).toInt();val fps=line(input).toInt();val kbps=line(input).toInt()
                    client.soTimeout=10000
                    PhoneEventLog.add("Raw video requested: "+w+"x"+h+" · "+fps+" FPS · "+kbps+" kbps")
                    RawPhoneEncoder.serve(input,client.outputStream,w,h,fps,kbps){ bytes -> discarded.addAndGet(bytes) }
                } catch(e: EOFException){PhoneEventLog.add("Raw video input ended")}
                catch(e: Exception){PhoneEventLog.add("Raw video failed: "+e.javaClass.simpleName)}
                finally { discardActive.decrementAndGet();count.decrementAndGet();rawEncoderPermit.release() }
                return
            }
            if (protocol == "SS32/DISCARD/1") {
                handleDiscard(client,input)
                return
            }
            if(protocol=="SS32/CAMERA/1"){
                if(!phoneCameraPermit.tryAcquire())return
                try{
                    client.soTimeout=5000
                    RelayPhoneCamera.serve(input,client.outputStream)
                }finally{phoneCameraPermit.release()}
                return
            }
            if (protocol == "SS32/LIVE/1") {
                if (!livePermit.tryAcquire()) return
                try {
                    client.soTimeout = 15000
                    LiveControl.serve(input, client.outputStream)
                } finally { livePermit.release() }
                return
            }
            if (protocol == "SS32/AI/1") {
                if (!aiPermit.tryAcquire()) return
                try {
                    client.soTimeout = 45000
                    val effect = line(input)
                    val strength = line(input).toIntOrNull() ?: return
                    aiStatus = "Camera AI: loading verified model"
                    CameraAi.serve(input, client.outputStream, effect, strength) {
                        aiStatus = "Camera AI: processing locally ($effect)"
                    }
                } catch (_: EOFException) {
                    // Normal desktop shutdown.
                } catch (_: Exception) {
                    // No frame bytes, model contents or credentials in logs.
                } finally {
                    aiStatus = "Camera AI: idle"
                    aiPermit.release()
                }
                return
            }
            if (protocol == "SS32/FANOUT/1" || protocol == "SS32/FANOUT/2") {
                handleFanout(client, input, allowed, protocol.endsWith("/2"))
                return
            }
            val host = line(input).lowercase(Locale.ROOT)
            val port = line(input).toIntOrNull() ?: return
            if (host !in allowed || port !in setOf(1935, 443)) return
            if(!publisherPermits.tryAcquire())return
            publisherPermit=true
            val network = uplinkNetwork ?: throw IOException("Selected uplink not ready")
            val candidates = network.getAllByName(host).filter(::publicAddress).take(4)
            var connected: Socket? = null
            for (ip in candidates) {
                val candidate = network.socketFactory.createSocket()
                try {
                    synchronized(lifecycleLock) {
                        if (!running || uplinkNetwork != network) throw IOException("Selected uplink lost")
                        active.add(candidate); uplinkSockets.add(candidate)
                    }
                    candidate.connect(InetSocketAddress(ip, port), 5000)
                    if (uplinkNetwork != network) throw IOException("Selected uplink changed")
                    connected = candidate
                    break
                } catch (_: IOException) { active.remove(candidate); uplinkSockets.remove(candidate); candidate.close() }
            }
            upstream = connected ?: throw IOException("Selected uplink connection failed")
            client.outputStream.write("OK\n".toByteArray(Charsets.US_ASCII)); client.outputStream.flush()
            client.soTimeout = 15000; upstream.soTimeout = 0
            upstream.sendBufferSize=256*1024
            count.incrementAndGet(); counted = true
            val remote = upstream
            val writingUp=AtomicLong()
            val writingDown=AtomicLong()
            fun now()=System.nanoTime()/1_000_000
            fun closeTunnel(){runCatching { remote.close() };runCatching { client.close() }}
            val guard=tunnelWatchdog.scheduleAtFixedRate({
                val time=now();val up=writingUp.get();val down=writingDown.get()
                if((up!=0L&&time-up>=3500)||(down!=0L&&time-down>=3500))closeTunnel()
            },250,250,TimeUnit.MILLISECONDS)
            val reply = workers.submit {
                try {
                    val buffer=ByteArray(32768)
                    val remoteInput=remote.inputStream;val output=client.outputStream
                    while(running&&uplinkNetwork==network){
                        val n=remoteInput.read(buffer);if(n<0)break
                        writingDown.set(now())
                        try{output.write(buffer,0,n);output.flush()}finally{writingDown.set(0)}
                    }
                } catch (_: IOException) {} finally { closeTunnel() }
            }
            try {
                val buffer = ByteArray(32768)
                val output=remote.outputStream
                while (running && uplinkNetwork == network) {
                    val n = input.read(buffer)
                    if (n < 0) break
                    writingUp.set(now())
                    try { output.write(buffer, 0, n); uploaded.addAndGet(n.toLong()) }
                    finally { writingUp.set(0) }
                }
            } finally { guard.cancel(false);closeTunnel();reply.cancel(true) }
        } catch (_: Exception) {
            // Never log pairing secrets, URLs or stream keys.
        } finally {
            upstream?.let { active.remove(it); uplinkSockets.remove(it); runCatching { it.close() } }
            active.remove(client); runCatching { client.close() }
            if (counted) count.decrementAndGet()
            if(publisherPermit)publisherPermits.release()
            permits.release()
        }
    }
    private val rawEncoderPermit = Semaphore(1)
    private val rawAudioPermit = Semaphore(1)
    private val discardPermits = Semaphore(4)
    private val diagnosticDiscardId=AtomicLong()
    private fun handleDiscard(client: SSLSocket,input: InputStream) {
        if(!discardPermits.tryAcquire())return
        count.incrementAndGet();discardActive.incrementAndGet()
        val previewId = RelayPreview.open()
        RelayTestAudio.open(previewId)
        RelayTestMediaStats.open(previewId)
        val intervalVideo=AtomicLong();val intervalAudio=AtomicLong();val intervalKeys=AtomicLong()
        PhoneEventLog.add("Local encoded relay test started")
        val diagnosticId=diagnosticDiscardId.incrementAndGet()
        android.util.Log.i("SS32Native","discard.begin $diagnosticId")
        var endReason="eof";var videoFrames=0L;var audioFrames=0L;var idrs=0L;var totalBytes=0L
        val startedAt=System.nanoTime()/1_000_000
        val telemetry = Executors.newSingleThreadScheduledExecutor()
        try {
            val output=client.outputStream
            output.write("OK\n".toByteArray(Charsets.US_ASCII));output.flush()
            var last=System.nanoTime()/1_000_000
            val bytes=AtomicLong()
            // Keep control heartbeat independent of the first FLV header and media reads.
            // Capture can be opening several local devices before producing media.
            client.soTimeout=30000
            telemetry.scheduleAtFixedRate({
                try {
                    val now=System.nanoTime()/1_000_000
                    val interval=(now-last).coerceAtLeast(1)
                    val rate=bytes.getAndSet(0)*8/interval
                    RelayTestMediaStats.sample(previewId,rate,intervalVideo.getAndSet(0),intervalAudio.getAndSet(0),intervalKeys.getAndSet(0),interval)
                    last=now
                    output.write("M 0 discarding 0 0 0 0 $rate 0 -1\n".toByteArray(Charsets.US_ASCII));output.flush()
                } catch (_: Exception) { runCatching { client.close() } }
            },0,1000,TimeUnit.MILLISECONDS)
            val counted = object : FilterInputStream(input) {
                override fun read(): Int = super.read().also { if(it >= 0) { discarded.incrementAndGet(); bytes.incrementAndGet() } }
                override fun read(b: ByteArray, off: Int, len: Int): Int = super.read(b,off,len).also { if(it > 0) { discarded.addAndGet(it.toLong()); bytes.addAndGet(it.toLong()) } }
            }
            val reader = FlvReader(counted)
            while(running) {
                val tag = reader.next() ?: break
                client.soTimeout=7000
                totalBytes+=tag.data.size+15L
                if(tag.type==9&&tag.data.size>=2&&tag.data[1].toInt()==1){videoFrames++;intervalVideo.incrementAndGet();if((tag.data[0].toInt() and 0xf0)==0x10){idrs++;intervalKeys.incrementAndGet()}}
                if(tag.type==8&&tag.data.size>=2&&tag.data[1].toInt()==1){audioFrames++;intervalAudio.incrementAndGet()}
                runCatching { RelayPreview.offer(previewId,tag) }
                runCatching { RelayTestAudio.offer(previewId,tag) }
            }
        } catch(e: java.net.SocketTimeoutException){endReason="media-timeout"}
        catch(e: java.io.EOFException){endReason="partial-eof"}
        catch(e: javax.net.ssl.SSLException){endReason="tls-closed"}
        catch(e: java.io.IOException){endReason="socket-closed"}
        catch(e: IllegalArgumentException){endReason="invalid-media"}
        finally {
            if(!running)endReason="relay-stopped"
            runCatching { client.close() };telemetry.shutdownNow()
            RelayTestAudio.close(previewId);RelayTestMediaStats.close(previewId);RelayPreview.close(previewId);discardActive.decrementAndGet();count.decrementAndGet();discardPermits.release()
            val duration=System.nanoTime()/1_000_000-startedAt
            PhoneEventLog.add("Local encoded relay test ended · $endReason · duration $duration ms · video $videoFrames · AAC $audioFrames · keyframes $idrs · media bytes $totalBytes")
            // Fixed event names and numeric counters only. Do not log peers, media or pairing material.
            val reason=when(endReason){"eof"->0;"media-timeout"->1;"partial-eof"->2;"tls-closed"->3;"socket-closed"->4;"invalid-media"->5;"relay-stopped"->6;else->7}
            android.util.Log.i("SS32Native","discard.end $diagnosticId $reason $duration $videoFrames $audioFrames $idrs $totalBytes")
        }
    }
    private fun handleFanout(client: SSLSocket, input: InputStream, allowed: Set<String>, telemetry: Boolean) {
        val n = line(input).toIntOrNull() ?: throw IOException("Invalid output count")
        require(n in 1..16)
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
        if(!publisherPermits.tryAcquire(n))throw IOException("Publisher limit")
        count.incrementAndGet()
        val previewId = RelayPreview.open()
        PhoneEventLog.add("Publishing relay started: $n destination(s)")
        try {
            send("OK")
            client.soTimeout = 15000
            FlvFanout(targets, { target ->
                val network = uplinkNetwork ?: throw IOException("Selected uplink not ready")
                openUplink(network,target.host,target.port)
            }, { socket -> active.remove(socket); uplinkSockets.remove(socket); runCatching { socket.close() } },
                { i,status -> if(!telemetry) send("S $i $status") }, { bytes -> uploaded.addAndGet(bytes) },
                { i,status,m,rate,reconnects,ackAge -> if(telemetry) send("M $i $status ${m.bytes} ${m.tags} ${m.ageMs} ${m.dropped} $rate $reconnects $ackAge") },
                { runCatching { client.close() } }, { tag -> RelayPreview.offer(previewId,tag) }).run(input)
        } finally { RelayPreview.close(previewId);count.decrementAndGet();publisherPermits.release(n);PhoneEventLog.add("Publishing relay ended") }
    }
    private fun openUplink(network: Network, host: String, port: Int): Socket {
        for (ip in network.getAllByName(host).filter(::publicAddress).take(4)) {
            val socket = network.socketFactory.createSocket()
            try {
                synchronized(lifecycleLock) {
                    if (!running || uplinkNetwork != network) throw IOException("Selected uplink lost")
                    active.add(socket); uplinkSockets.add(socket)
                }
                socket.connect(InetSocketAddress(ip,port),5000)
                if (uplinkNetwork != network) throw IOException("Selected uplink changed")
                return socket
            } catch (_: IOException) { active.remove(socket); uplinkSockets.remove(socket); socket.close() }
        }
        throw IOException("Selected uplink connection failed")
    }
    private fun closeUplink() { uplinkSockets.forEach { runCatching { it.close() } } }
    private fun closeActive() { active.forEach { runCatching { it.close() } } }
    override fun onDestroy() {
        RelayPhoneCamera.stop()
        PhoneEventLog.add("Relay stopped")
        synchronized(lifecycleLock) {
            running = false; uplinkNetwork = null; pair = ""; LiveControl.clear(); runCatching { server?.close() }; closeActive()
        }
        if (registered) runCatching { cm.unregisterNetworkCallback(callback) }
        if (android.os.Build.VERSION.SDK_INT >= 29) thermalListener?.let {
            getSystemService(PowerManager::class.java).removeThermalStatusListener(it)
        }
        tunnelWatchdog.shutdownNow()
        workers.shutdownNow()
        wake?.let { if (it.isHeld) it.release() }
        aiStatus = "Camera AI: idle"
        state = stopReason ?: "Stopped"
        relayInUse = false
        super.onDestroy()
    }
}
