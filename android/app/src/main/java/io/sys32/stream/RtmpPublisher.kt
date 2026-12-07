package io.sys32.stream

import java.io.*
import java.net.Socket
import java.security.SecureRandom
import javax.net.ssl.SSLSocket
import javax.net.ssl.SSLSocketFactory

internal class PublishRejectedException: IOException("Platform rejected publishing")
internal data class RtmpTarget(val secure: Boolean, val host: String, val port: Int, val app: String, val key: String) {
    fun tcUrl(): String = "${if (secure) "rtmps" else "rtmp"}://$host:$port/$app"
}
internal data class FlvTag(val type: Int, val timestamp: Long, val data: ByteArray)

internal class FlvReader(input: InputStream) {
    private val source = DataInputStream(BufferedInputStream(input, 32768))
    init {
        val header = ByteArray(9); source.readFully(header)
        require(header[0] == 70.toByte() && header[1] == 76.toByte() && header[2] == 86.toByte() && header[3] == 1.toByte()) { "Invalid FLV header" }
        val offset = ((header[5].toInt() and 255) shl 24) or ((header[6].toInt() and 255) shl 16) or
            ((header[7].toInt() and 255) shl 8) or (header[8].toInt() and 255)
        require(offset in 9..4096)
        source.readFully(ByteArray(offset - 9))
        require(source.readInt() == 0)
    }
    fun next(): FlvTag? {
        val type = source.read()
        if (type == -1) return null
        require(type in setOf(8, 9, 18)) { "Unsupported FLV tag" }
        val length = source.u24()
        require(length in 1..4_194_304) { "Invalid FLV tag length" }
        val lower = source.u24(); val timestamp = (source.readUnsignedByte().toLong() shl 24) or lower.toLong()
        require(source.u24() == 0)
        val body = ByteArray(length); source.readFully(body)
        require(source.readInt() == length + 11) { "Invalid previous tag size" }
        if (type == 9) require(body.size >= 5 && (body[0].toInt() and 15) == 7) { "Only AVC/H.264 FLV is supported" }
        if (type == 8) require(body.size >= 2 && (body[0].toInt() and 240) == 160) { "Only AAC FLV is supported" }
        return FlvTag(type, timestamp, body)
    }
}
private fun DataInputStream.u24(): Int = (readUnsignedByte() shl 16) or (readUnsignedByte() shl 8) or readUnsignedByte()
private fun DataOutputStream.u24(v: Int) { writeByte(v ushr 16); writeByte(v ushr 8); writeByte(v) }
private fun DataInputStream.u32(): Long = readInt().toLong() and 0xffffffffL
private class Counted(input: InputStream) : FilterInputStream(input) {
    var count = 0L; private set
    override fun read(): Int = super.read().also { if (it != -1) count++ }
    override fun read(b: ByteArray, off: Int, len: Int): Int = super.read(b, off, len).also { if (it > 0) count += it }
}

/** Minimal interoperable RTMP/RTMPS publisher for H.264/AAC FLV. Socket is already cellular-bound. */
internal class RtmpPublisher(private val base: Socket, private val target: RtmpTarget) : Closeable {
    private lateinit var socket: Socket
    private lateinit var counted: Counted
    private lateinit var input: DataInputStream
    private lateinit var output: DataOutputStream
    private var outChunk = 128
    private var inChunk = 128
    private var streamId = 0
    private var ackWindow = 0L
    private var lastAck = 0L
    private val sendLock = Any()
    @Volatile private var closed = false
    @Volatile var rejected = false
        private set
    @Volatile var lastPeerAckMs = 0L
        private set
    private var peerAckSequence = -1L

    private data class Message(val type: Int, val stream: Int, val timestamp: Long, val data: ByteArray)
    private class State {
        var timestamp = 0L; var delta = 0L; var length = 0; var type = 0; var stream = 0
        var extended = false; var data = ByteArray(0); var offset = 0
    }
    private val states = HashMap<Int, State>()

    fun connect() {
        base.soTimeout = 15000; base.tcpNoDelay = true
        base.sendBufferSize = 256 * 1024
        socket = if (target.secure) {
            val ssl = (SSLSocketFactory.getDefault() as SSLSocketFactory).createSocket(base, target.host, target.port, true) as SSLSocket
            ssl.sslParameters = ssl.sslParameters.apply { endpointIdentificationAlgorithm = "HTTPS" }
            ssl.enabledProtocols = ssl.supportedProtocols.filter { it == "TLSv1.2" || it == "TLSv1.3" }.toTypedArray()
            ssl.startHandshake()
            ssl
        } else base
        socket.soTimeout = 15000
        counted = Counted(BufferedInputStream(socket.getInputStream(), 32768))
        input = DataInputStream(counted)
        output = DataOutputStream(BufferedOutputStream(socket.getOutputStream(), 32768))
        val c1 = ByteArray(1536).also { SecureRandom().nextBytes(it); it.fill(0, 0, 8) }
        output.writeByte(3); output.write(c1); output.flush()
        require(input.readUnsignedByte() == 3) { "Unsupported RTMP version" }
        val s1 = ByteArray(1536); val s2 = ByteArray(1536)
        input.readFully(s1); input.readFully(s2)
        output.write(s1); output.flush()
        val chunk = ByteArrayOutputStream().also { DataOutputStream(it).writeInt(4096) }.toByteArray()
        send(1, 0, 0, chunk, 2); outChunk = 4096
        command(0, "connect", 1.0, linkedMapOf(
            "app" to target.app, "type" to "nonprivate", "flashVer" to "FMLE/3.0 (compatible; Stream-sys32)",
            "tcUrl" to target.tcUrl(), "fpad" to false, "capabilities" to 15.0,
            "audioCodecs" to 4071.0, "videoCodecs" to 252.0, "videoFunction" to 1.0, "objectEncoding" to 0.0))
        awaitResult(1.0)
        command(0, "releaseStream", 0.0, null, target.key)
        command(0, "FCPublish", 0.0, null, target.key)
        command(0, "createStream", 2.0, null)
        val result = awaitResult(2.0)
        streamId = (result.getOrNull(3) as? Double)?.toInt() ?: throw IOException("Missing RTMP stream ID")
        require(streamId > 0)
        command(streamId, "publish", 0.0, null, target.key, "live")
        var started = false
        while (!started) {
            val message = readMessage()
            control(message)
            val values = commands(message) ?: continue
            val code = statusCode(values)
            if (values.firstOrNull() == "_error" || (code != null && (code.endsWith("Failed") || code.endsWith("BadName") || code.endsWith("Denied"))))
                throw PublishRejectedException()
            started = code == "NetStream.Publish.Start"
        }
        socket.soTimeout = 0
        Thread({
            try {
                while (!closed) {
                    val message = readMessage()
                    control(message)
                    val values = commands(message) ?: continue
                    val code = statusCode(values)
                    if (values.firstOrNull() == "_error" || (code != null && (code.endsWith("Failed") || code.endsWith("Stop") || code.endsWith("BadName"))))
                    {
                        rejected=code?.let { it.endsWith("BadName") || it.endsWith("Denied") } == true
                        throw IOException("Publish terminated")
                    }
                }
            } catch (_: Exception) { close() }
        }, "rtmp-control").apply { isDaemon = true; start() }
    }
    fun publish(tag: FlvTag) {
        if (rejected) throw PublishRejectedException()
        if (closed) throw IOException("Publisher closed")
        send(tag.type, streamId, tag.timestamp, tag.data, when(tag.type) { 8 -> 4; 9 -> 6; else -> 5 })
    }
    private fun awaitResult(tx: Double): List<Any?> {
        while (true) {
            val m = readMessage(); control(m)
            val v = commands(m) ?: continue
            if (v.getOrNull(1) != tx) continue
            if (v.firstOrNull() == "_error") throw PublishRejectedException()
            if (v.firstOrNull() == "_result") return v
        }
    }
    private fun statusCode(values: List<Any?>): String? = values.filterIsInstance<Map<*, *>>().mapNotNull { it["code"] as? String }.lastOrNull()
    private fun commands(m: Message): List<Any?>? {
        if (m.type != 20 && m.type != 17) return null
        val data = DataInputStream(ByteArrayInputStream(m.data))
        if (m.type == 17 && data.readUnsignedByte() != 0) throw IOException("Unsupported AMF3")
        val values = ArrayList<Any?>()
        while (data.available() > 0) {
            if (values.size >= 64) throw IOException("AMF command too long")
            values.add(readAmf(data, 0))
        }
        return values
    }
    private fun command(stream: Int, vararg values: Any?) {
        val bytes = ByteArrayOutputStream()
        DataOutputStream(bytes).use { out -> values.forEach { writeAmf(out,it) } }
        send(20,stream,0,bytes.toByteArray(),3)
    }
    private fun send(type: Int, stream: Int, timestamp: Long, data: ByteArray, csid: Int) = synchronized(sendLock) {
        if (closed) throw IOException("Publisher closed")
        require(data.size <= 0xffffff)
        val extended = timestamp >= 0xffffff
        output.writeByte(csid); output.u24(if (extended) 0xffffff else timestamp.toInt())
        output.u24(data.size); output.writeByte(type); output.writeInt(Integer.reverseBytes(stream))
        if (extended) output.writeInt(timestamp.toInt())
        var pos = 0
        while (pos < data.size) {
            if (pos > 0) { output.writeByte(0xc0 or csid); if (extended) output.writeInt(timestamp.toInt()) }
            val n = minOf(outChunk, data.size - pos)
            output.write(data,pos,n); pos += n
        }
        output.flush()
    }
    private fun readMessage(): Message {
        while (true) {
            val basic = input.readUnsignedByte(); val fmt = basic ushr 6
            var id = basic and 63
            if (id == 0) id = 64 + input.readUnsignedByte()
            else if (id == 1) id = 64 + input.readUnsignedByte() + (input.readUnsignedByte() shl 8)
            var state = states[id]
            if (state == null) {
                require(fmt == 0 && states.size < 64) { "Invalid RTMP chunk stream" }
                state = State(); states[id] = state
            }
            if (fmt != 3) {
                require(state.offset == state.length) { "Interrupted RTMP chunk" }
                val time = input.u24()
                if (fmt <= 1) {
                    state.length = input.u24(); state.type = input.readUnsignedByte()
                    require(state.length <= 4_194_304) { "RTMP message too large" }
                }
                if (fmt == 0) state.stream = Integer.reverseBytes(input.readInt())
                state.extended = time == 0xffffff
                val value = if (state.extended) input.u32() else time.toLong()
                if (fmt == 0) { state.timestamp = value; state.delta = 0 }
                else { state.delta = value; state.timestamp = (state.timestamp + value) and 0xffffffffL }
                allocate(state); state.offset = 0
            } else {
                if (state.extended) input.u32()
                if (state.offset == state.length) {
                    state.timestamp = (state.timestamp + state.delta) and 0xffffffffL
                    state.data = ByteArray(state.length); state.offset = 0
                }
            }
            val n = minOf(inChunk,state.length-state.offset)
            input.readFully(state.data,state.offset,n); state.offset += n
            if (ackWindow > 0 && counted.count-lastAck >= ackWindow) {
                val bytes = ByteArrayOutputStream().also { DataOutputStream(it).writeInt(counted.count.toInt()) }.toByteArray()
                send(3,0,0,bytes,2); lastAck = counted.count
            }
            if (state.offset == state.length) {
                val message=Message(state.type,state.stream,state.timestamp,state.data)
                state.data=ByteArray(0)
                return message
            }
        }
    }
    private fun allocate(state: State) {
        val used=states.values.sumOf { it.data.size.toLong() }-state.data.size
        require(used+state.length <= 8L*1024*1024) { "RTMP inbound buffer limit" }
        state.data=ByteArray(state.length)
    }
    private fun control(m: Message) {
        val data = DataInputStream(ByteArrayInputStream(m.data))
        when (m.type) {
            1 -> { val size = data.readInt(); require(size in 1..1_048_576); inChunk = size }
            2 -> { val id = data.readInt(); states[id]?.let { it.offset = it.length } }
            3 -> if(m.data.size==4) {
                val sequence=data.u32()
                if(sequence!=peerAckSequence){peerAckSequence=sequence;lastPeerAckMs=System.nanoTime()/1_000_000}
            }
            4 -> if (m.data.size >= 6 && data.readUnsignedShort() == 6) {
                val pong = m.data.copyOf(); pong[0] = 0; pong[1] = 7; send(4,0,0,pong,2)
            }
            5 -> { ackWindow = data.u32() }
            6 -> if (m.data.size >= 4) { val window = data.u32(); if (ackWindow == 0L) ackWindow = window }
        }
    }
    override fun close() {
        closed = true
        runCatching { base.close() }
        if (::socket.isInitialized) runCatching { socket.close() }
    }
}

private fun writeAmf(out: DataOutputStream, value: Any?) {
    when(value) {
        null -> out.writeByte(5)
        is Number -> { out.writeByte(0); out.writeDouble(value.toDouble()) }
        is Boolean -> { out.writeByte(1); out.writeBoolean(value) }
        is String -> { out.writeByte(2); writeString(out,value) }
        is Map<*,*> -> {
            out.writeByte(3)
            value.forEach { (key,v) -> writeString(out,key as String); writeAmf(out,v) }
            out.writeShort(0); out.writeByte(9)
        }
        else -> throw IOException("Unsupported AMF value")
    }
}
private fun writeString(out: DataOutputStream, text: String) {
    val bytes = text.toByteArray(Charsets.UTF_8); require(bytes.size <= 65535)
    out.writeShort(bytes.size); out.write(bytes)
}
private fun readString(input: DataInputStream, len: Int = input.readUnsignedShort()): String {
    require(len in 0..65536); val data = ByteArray(len); input.readFully(data); return data.toString(Charsets.UTF_8)
}
private fun readAmf(input: DataInputStream, depth: Int, type: Int = input.readUnsignedByte()): Any? {
    require(depth <= 8)
    return when(type) {
        0 -> input.readDouble()
        1 -> input.readBoolean()
        2 -> readString(input)
        3, 8 -> {
            if (type == 8) input.readInt()
            val result = LinkedHashMap<String, Any?>()
            var count = 0
            while (true) {
                val key = readString(input); val marker = input.readUnsignedByte()
                if (key.isEmpty() && marker == 9) break
                require(++count <= 128)
                result[key] = readAmf(input,depth+1,marker)
            }
            result
        }
        5, 6 -> null
        10 -> { val size = input.readInt(); require(size in 0..128); List(size) { readAmf(input,depth+1) } }
        11 -> input.readDouble().also { input.readShort() }
        12 -> readString(input,input.readInt())
        else -> throw IOException("Unsupported AMF type")
    }
}
