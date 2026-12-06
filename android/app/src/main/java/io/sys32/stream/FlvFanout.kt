package io.sys32.stream

import java.io.*
import java.net.Socket
import java.util.ArrayDeque
import java.util.concurrent.*
import java.util.concurrent.atomic.*
import java.util.concurrent.locks.ReentrantLock
import kotlin.concurrent.withLock

/** One encrypted FLV feed, independent non-transcoding publishers. Bounded queues and retries. */
internal class FlvFanout(
    private val targets: List<RtmpTarget>,
    private val connect: (RtmpTarget) -> Socket,
    private val release: (Socket) -> Unit,
    private val status: (Int, String) -> Unit,
    private val bytes: (Long) -> Unit
) {
    private class Output {
        private val lock = ReentrantLock()
        private val changed = lock.newCondition()
        private val queue = ArrayDeque<FlvTag>()
        private var queued = 0L
        private var needsKeyframe = false
        val stopped = AtomicBoolean()
        @Volatile var socket: Socket? = null
        fun stop() {
            stopped.set(true)
            runCatching { socket?.close() }
            lock.withLock { queue.clear(); queued = 0; changed.signalAll() }
        }
        fun reset() {
            lock.withLock { queue.clear(); queued=0; needsKeyframe=true; changed.signalAll() }
            runCatching { socket?.close() }
        }
        fun offer(tag: FlvTag, headers: List<FlvTag>, keyframe: Boolean): Boolean {
            var overflow = false
            lock.withLock {
                if (stopped.get()) return true
                val incoming = if (needsKeyframe) {
                    if (!keyframe || headers.none { it.type==9 }) return true
                    needsKeyframe=false
                    headers.map { it.copy(timestamp=tag.timestamp) } + tag
                } else listOf(tag)
                val size = incoming.sumOf { it.data.size.toLong() }
                if (queued+size > 8_388_608L || queue.size+incoming.size > 1024) {
                    queue.clear(); queued=0; needsKeyframe=true; overflow=true
                } else {
                    incoming.forEach(queue::addLast); queued+=size
                }
                changed.signalAll()
            }
            if (overflow) runCatching { socket?.close() }
            return !overflow
        }
        fun poll(): FlvTag? = lock.withLock {
            if (queue.isEmpty() && !stopped.get()) changed.await(250,TimeUnit.MILLISECONDS)
            queue.pollFirst()?.also { queued-=it.data.size.toLong() }
        }
        fun empty(): Boolean = lock.withLock { queue.isEmpty() }
    }
    fun run(input: InputStream) {
        val outputs = targets.map { Output() }
        val finished = AtomicBoolean()
        val threads = Executors.newFixedThreadPool(outputs.size)
        try {
            outputs.forEachIndexed { index, out ->
                threads.execute {
                    var retries = 0
                    try {
                        while (!out.stopped.get() && !finished.get()) {
                            var base: Socket? = null
                            try {
                                status(index,if(retries==0) "connecting" else "reconnecting")
                                val socket = connect(targets[index]); base=socket; out.socket=socket
                                if (out.stopped.get()) break
                                RtmpPublisher(socket,targets[index]).use { publisher ->
                                    publisher.connect()
                                    status(index,"publishing")
                                    var origin: Long? = null
                                    while (!out.stopped.get() && (!finished.get() || !out.empty())) {
                                        if(socket.isClosed) throw IOException("Publisher socket closed")
                                        val tag = out.poll() ?: continue
                                        val start = origin ?: tag.timestamp.also { origin=it }
                                        val timestamp = (tag.timestamp-start).coerceAtLeast(0)
                                        publisher.publish(tag.copy(timestamp=timestamp)); bytes(tag.data.size.toLong())
                                    }
                                }
                                status(index,"ended")
                                break
                            } catch (_: Exception) {
                                if (out.stopped.get() || finished.get() || retries>=4) {
                                    status(index,"failed"); break
                                }
                                retries++
                                out.reset()
                                status(index,"reconnecting")
                            } finally {
                                out.socket=null
                                base?.let(release)
                            }
                            if (!finished.get() && !out.stopped.get()) Thread.sleep((1000L shl (retries-1)).coerceAtMost(8000L))
                        }
                    } catch (_: InterruptedException) { Thread.currentThread().interrupt() }
                    finally { out.stop() }
                }
            }
            val reader = FlvReader(input)
            var metadata: FlvTag? = null; var videoConfig: FlvTag? = null; var audioConfig: FlvTag? = null
            while (outputs.any { !it.stopped.get() }) {
                val tag = reader.next() ?: break
                if (tag.type==18) metadata=tag
                if (tag.type==9 && tag.data[1].toInt()==0) videoConfig=tag
                if (tag.type==8 && tag.data[1].toInt()==0) audioConfig=tag
                val keyframe=tag.type==9 && (tag.data[0].toInt() and 0xf0)==0x10 && tag.data[1].toInt()==1
                val headers=listOfNotNull(metadata,videoConfig,audioConfig)
                outputs.forEachIndexed { i,out ->
                    if (!out.stopped.get() && !out.offer(tag,headers,keyframe)) status(i,"buffer-full")
                }
            }
        } finally {
            finished.set(true); threads.shutdown()
            try {
                if (!threads.awaitTermination(3,TimeUnit.SECONDS)) {
                    outputs.forEach { it.stop() }; threads.shutdownNow()
                }
            } finally { outputs.forEach { it.stop() } }
        }
    }
}
