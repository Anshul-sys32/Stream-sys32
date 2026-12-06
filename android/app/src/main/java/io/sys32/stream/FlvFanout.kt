package io.sys32.stream

import java.io.*
import java.net.Socket
import java.util.concurrent.*
import java.util.concurrent.atomic.*

/** One encrypted FLV feed, independent non-transcoding publishers. No unbounded buffering. */
internal class FlvFanout(
    private val targets: List<RtmpTarget>,
    private val connect: (RtmpTarget) -> Socket,
    private val release: (Socket) -> Unit,
    private val status: (Int, String) -> Unit,
    private val bytes: (Long) -> Unit
) {
    private class Output {
        val queue = ArrayBlockingQueue<FlvTag>(1024)
        val queued = AtomicLong()
        val stopped = AtomicBoolean()
        @Volatile var socket: Socket? = null
        fun stop() { stopped.set(true); runCatching { socket?.close() } }
        fun offer(tag: FlvTag): Boolean {
            if (stopped.get()) return false
            val size = tag.data.size.toLong()
            if (queued.addAndGet(size) > 8_388_608L || !queue.offer(tag)) {
                queued.addAndGet(-size); stop(); return false
            }
            return true
        }
    }
    fun run(input: InputStream) {
        val outputs = targets.map { Output() }
        val finished = AtomicBoolean()
        val threads = Executors.newFixedThreadPool(outputs.size)
        try {
            outputs.forEachIndexed { index, out ->
                threads.execute {
                    var base: Socket? = null
                    try {
                        status(index,"connecting")
                        val socket = connect(targets[index]); base = socket; out.socket = socket
                        if (out.stopped.get()) return@execute
                        RtmpPublisher(socket,targets[index]).use { publisher ->
                            publisher.connect()
                            status(index,"publishing")
                            while (!out.stopped.get() && (!finished.get() || out.queue.isNotEmpty())) {
                                val tag = out.queue.poll(250, TimeUnit.MILLISECONDS) ?: continue
                                out.queued.addAndGet(-tag.data.size.toLong())
                                publisher.publish(tag); bytes(tag.data.size.toLong())
                            }
                        }
                        status(index,"ended")
                    } catch (_: Exception) { status(index,"failed") }
                    finally { out.stop(); base?.let(release); out.queue.clear() }
                }
            }
            val reader = FlvReader(input)
            while (outputs.any { !it.stopped.get() }) {
                val tag = reader.next() ?: break
                outputs.forEachIndexed { i,out ->
                    if (!out.stopped.get() && !out.offer(tag)) status(i,"buffer-full")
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
