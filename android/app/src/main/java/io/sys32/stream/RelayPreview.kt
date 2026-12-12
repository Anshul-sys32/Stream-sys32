package io.sys32.stream

import android.media.MediaCodec
import android.media.MediaCodecList
import android.media.MediaFormat
import android.os.Build
import android.view.Surface
import java.io.ByteArrayOutputStream
import java.nio.ByteBuffer
import java.util.ArrayDeque

/** A best-effort, bounded tap on one authenticated FLV feed. Never calls a codec on the relay thread. */
internal object RelayPreview {
    internal data class Config(val lengthSize: Int, val sps: ByteArray, val pps: ByteArray)
    private data class Frame(val tag: FlvTag, val generation: Long)
    private data class State(val surface: Surface?, val config: Config?, val generation: Long, val frame: Frame?)
    private val lock = Any()
    private val queue = ArrayDeque<Frame>()
    private var queuedBytes = 0
    private var owner: Any? = null
    private val sources = LinkedHashMap<Any,Config?>()
    private var config: Config? = null
    private var surface: Surface? = null
    private var generation = 0L
    private var needsKey = true
    @Volatile var status = "Preview paused"
        private set
    private val worker by lazy { Thread(::decode, "Relay hardware preview").apply { isDaemon = true; start() } }

    fun show(target: Surface?) {
        synchronized(lock) {
            if (surface === target) return
            surface = target
            reset()
            status = if (target == null) "Preview paused" else "Waiting for relay keyframe"
        }
        PhoneEventLog.add(if(target==null) "Phone preview paused" else "Phone preview requested")
        if (target != null) { worker }
    }

    fun open(): Any = Any().also { id ->
        synchronized(lock) {
            sources[id] = null
            if (owner == null) { owner = id; config = null; reset() }
        }
    }
    fun close(id: Any) {
        synchronized(lock) {
            sources.remove(id)
            if (owner === id) { owner = sources.keys.firstOrNull(); config = sources[owner]; reset(); if (surface != null) status = "Waiting for relay feed" }
        }
    }
    fun feedCount(): Int = synchronized(lock) { sources.size }
    fun feedLabel(): String = synchronized(lock) {
        if(owner==null) "No feed" else "Feed "+(sources.keys.indexOf(owner)+1)+" / "+sources.size
    }
    fun selectedSource(): Any? = synchronized(lock) { owner }
    fun nextFeed() {
        synchronized(lock) {
            if(sources.size<2)return
            val ids=sources.keys.toList()
            val index=ids.indexOf(owner)
            owner=ids[(index+1)%ids.size];config=sources[owner];reset()
            if(surface!=null)status="Waiting for selected relay keyframe"
        }
    }
    private fun reset() { generation++; queue.clear(); queuedBytes = 0; needsKey = true }

    fun offer(id: Any, tag: FlvTag) {
        if (tag.type != 9 || tag.data.size < 5 || (tag.data[0].toInt() and 15) != 7) return
        synchronized(lock) {
            if (!sources.containsKey(id)) return
            val packet = tag.data[1].toInt()
            if (packet == 0) {
                val parsed = runCatching { configuration(tag.data) }.getOrNull()
                sources[id] = parsed
                if (owner === id) { config = parsed; reset() }
                return
            }
            if (owner !== id) return
            if (packet != 1 || surface == null || config == null) return
            val key = (tag.data[0].toInt() and 0xf0) == 0x10
            if (queue.size >= 24 || queuedBytes + tag.data.size > 8 * 1024 * 1024) reset()
            if (needsKey && !key) return
            needsKey = false
            queue.addLast(Frame(tag, generation)); queuedBytes += tag.data.size
        }
    }

    internal fun configuration(data: ByteArray): Config {
        require(data.size >= 12 && data[5].toInt() == 1)
        var pos = 11
        fun parameterSets(count: Int): ByteArray {
            require(count > 0)
            val output = ByteArrayOutputStream()
            repeat(count) {
                require(pos + 2 <= data.size)
                val n = ((data[pos].toInt() and 255) shl 8) or (data[pos + 1].toInt() and 255)
                pos += 2
                require(n > 0 && pos + n <= data.size)
                output.write(byteArrayOf(0,0,0,1)); output.write(data,pos,n); pos += n
            }
            return output.toByteArray()
        }
        val length = (data[9].toInt() and 3) + 1
        val sps = parameterSets(data[10].toInt() and 31)
        require(pos < data.size)
        val pps = parameterSets(data[pos++].toInt() and 255)
        return Config(length,sps,pps)
    }

    internal fun annexB(data: ByteArray, lengthSize: Int): ByteArray {
        require(lengthSize in 1..4 && data.size >= 5)
        var pos = 5
        val out = ByteArrayOutputStream(data.size)
        while (pos < data.size) {
            require(pos + lengthSize <= data.size)
            var n = 0L
            repeat(lengthSize) { n = (n shl 8) or (data[pos++].toLong() and 255) }
            require(n > 0 && n <= data.size - pos)
            out.write(byteArrayOf(0,0,0,1)); out.write(data,pos,n.toInt()); pos += n.toInt()
            require(out.size() <= 8 * 1024 * 1024)
        }
        return out.toByteArray()
    }

    private fun snapshot(take: Boolean): State = synchronized(lock) {
        val frame = if (take) queue.pollFirst() else null
        if (frame != null) queuedBytes -= frame.tag.data.size
        State(surface,config,generation,frame)
    }
    private fun hardwareCodec(): String {
        require(Build.VERSION.SDK_INT >= 29) { "Hardware decoder detection needs Android 10+" }
        return MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos.firstOrNull {
            !it.isEncoder && it.isHardwareAccelerated && it.supportedTypes.any { t -> t.equals("video/avc",true) }
        }?.name ?: error("No hardware H.264 decoder")
    }
    private fun decode() {
        var codec: MediaCodec? = null
        var epoch = -1L
        var failedEpoch = -1L
        var pending: Frame? = null
        var rendered = 0
        var reportAt = System.nanoTime()
        fun release() {
            codec?.let { c -> runCatching { c.stop() }; runCatching { c.release() } }
            codec = null; pending = null
        }
        while (true) {
            val state = snapshot(false)
            if (state.generation != epoch) { release(); epoch = state.generation; rendered = 0; reportAt = System.nanoTime() }
            val target = state.surface
            val cfg = state.config
            if (target == null || !target.isValid || cfg == null || epoch == failedEpoch) {
                Thread.sleep(60); continue
            }
            try {
                if (codec == null) {
                    val format = MediaFormat.createVideoFormat("video/avc",1920,1080).apply {
                        setByteBuffer("csd-0",ByteBuffer.wrap(cfg.sps))
                        setByteBuffer("csd-1",ByteBuffer.wrap(cfg.pps))
                        setInteger(MediaFormat.KEY_MAX_INPUT_SIZE,8 * 1024 * 1024)
                    }
                    val c = MediaCodec.createByCodecName(hardwareCodec())
                    codec = c
                    c.configure(format,target,null,0); c.start()
                    PhoneEventLog.add("Preview hardware decoder started: "+c.name)
                }
                val c = checkNotNull(codec)
                if (pending == null) pending = snapshot(true).frame
                pending?.let { f ->
                    if (f.generation != epoch) { pending = null }
                    else {
                        val index = c.dequeueInputBuffer(0)
                        if (index >= 0) {
                            val data = annexB(f.tag.data,cfg.lengthSize)
                            val buffer = checkNotNull(c.getInputBuffer(index))
                            buffer.clear(); require(buffer.remaining() >= data.size); buffer.put(data)
                            val b = f.tag.data
                            var offset = ((b[2].toInt() and 255) shl 16) or ((b[3].toInt() and 255) shl 8) or (b[4].toInt() and 255)
                            if ((offset and 0x800000) != 0) offset -= 0x1000000
                            c.queueInputBuffer(index,0,data.size,(f.tag.timestamp + offset).coerceAtLeast(0)*1000,0)
                            pending = null
                        }
                    }
                }
                val info = MediaCodec.BufferInfo()
                repeat(8) {
                    val index = c.dequeueOutputBuffer(info,0)
                    if (index >= 0) {
                        val render = info.size > 0 && snapshot(false).generation == epoch
                        c.releaseOutputBuffer(index,render)
                        if (render) rendered++
                    }
                }
                val now = System.nanoTime()
                if (now-reportAt >= 1_000_000_000L) {
                    if (snapshot(false).generation == epoch) status = "Hardware preview · ${rendered*1_000_000_000L/(now-reportAt)} FPS"
                    rendered = 0; reportAt = now
                }
                Thread.sleep(2)
            } catch (e: Exception) {
                PhoneEventLog.add("Phone preview failed: "+e.javaClass.simpleName)
                release(); failedEpoch = epoch
                if (snapshot(false).generation == epoch) status = "Hardware preview unavailable · relay unaffected"
            }
        }
    }
}
