package io.sys32.stream

import java.io.*
import java.net.Socket
import java.util.concurrent.*
import java.util.concurrent.atomic.*

/** Independent, non-transcoding publishers; media ingestion never waits for a destination. */
internal class FlvFanout(
    private val targets: List<RtmpTarget>,
    private val connect: (RtmpTarget) -> Socket,
    private val release: (Socket) -> Unit,
    private val status: (Int, String) -> Unit,
    private val bytes: (Long) -> Unit,
    private val metrics: (Int, String, RecoveryQueue.Metrics, Long, Long, Long) -> Unit = { _,_,_,_,_,_ -> },
    private val abortInput: () -> Unit = {},
    private val preview: (FlvTag) -> Unit = {}
) {
    private class Output {
        val queue = RecoveryQueue()
        val stopped = AtomicBoolean()
        val sent = AtomicLong()
        val reconnects = AtomicLong()
        @Volatile var state = "connecting"
        @Volatile var socket: Socket? = null
        @Volatile var operationStart = 0L
        @Volatile var connectedAt = 0L
        @Volatile var publisher: RtmpPublisher? = null
        fun stop() {
            stopped.set(true); queue.stop()
            runCatching { socket?.close() }
        }
    }
    private fun now() = System.nanoTime()/1_000_000
    fun run(input: InputStream) {
        val outputs = targets.map { Output() }
        val finished = AtomicBoolean()
        val threads = Executors.newFixedThreadPool(outputs.size)
        val watchdog = Executors.newSingleThreadScheduledExecutor()
        val telemetry = Executors.newSingleThreadScheduledExecutor()
        val reportStart = AtomicLong()
        val last = LongArray(outputs.size)
        val lastState=Array(outputs.size){""}
        var lastTime = now()
        try {
            watchdog.scheduleAtFixedRate({
                try {
                    val t = now()
                    outputs.forEach { out ->
                        val socket=out.socket
                        if(socket!=null && (out.queue.expire() ||
                                (out.operationStart != 0L && t-out.operationStart >= if(out.connectedAt==0L) 20_000L else 3500L))) {
                            out.queue.suspend()
                            out.state="stalled"
                            runCatching { socket.close() }
                        }
                    }
                    val start=reportStart.get()
                    if(start!=0L && t-start>3500L) abortInput()
                } catch (_: Exception) {}
            },250,250,TimeUnit.MILLISECONDS)
            telemetry.scheduleAtFixedRate({
                reportStart.set(now())
                try {
                    val t=now();val elapsed=(t-lastTime).coerceAtLeast(1)
                    outputs.forEachIndexed { i,out ->
                        val total=out.sent.get()
                        val rate=((total-last[i]).coerceAtLeast(0)*8/elapsed)
                        last[i]=total
                        if(lastState[i]!=out.state){status(i,out.state);lastState[i]=out.state}
                        val ack=out.publisher?.lastPeerAckMs?:0L
                        metrics(i,out.state,out.queue.metrics(),rate,out.reconnects.get(),if(ack==0L)-1L else (t-ack).coerceAtLeast(0))
                    }
                    lastTime=t
                } catch (_: Exception) {} finally { reportStart.set(0) }
            },0,1000,TimeUnit.MILLISECONDS)
            outputs.forEachIndexed { index, out ->
                threads.execute {
                    var retries = 0
                    try {
                        while (!out.stopped.get() && !finished.get()) {
                            var base: Socket? = null
                            try {
                                out.state=if(retries==0) "connecting" else "reconnecting"
                                out.queue.suspend()
                                val socket = connect(targets[index]); base=socket; out.socket=socket
                                if (out.stopped.get() || finished.get()) break
                                out.connectedAt=0;out.operationStart=now()
                                RtmpPublisher(socket,targets[index]).use { publisher ->
                                    out.publisher=publisher
                                    publisher.connect()
                                    out.operationStart=0;out.connectedAt=now()
                                    out.queue.begin()
                                    out.state="waiting-keyframe"
                                    var origin: Long? = null
                                    while (!out.stopped.get() && !finished.get()) {
                                        if(publisher.rejected)throw PublishRejectedException()
                                        if(socket.isClosed || out.queue.expire()) throw IOException("Publisher stalled")
                                        val tag = out.queue.poll() ?: continue
                                        val start = origin ?: tag.timestamp.also { origin=it }
                                        val timestamp = (tag.timestamp-start).coerceAtLeast(0)
                                        out.operationStart=now()
                                        publisher.publish(tag.copy(timestamp=timestamp))
                                        out.operationStart=0
                                        out.sent.addAndGet(tag.data.size.toLong()); bytes(tag.data.size.toLong())
                                        if(tag.type==9 && tag.data[1].toInt()==1) out.state="publishing"
                                        if(now()-out.connectedAt>=30_000)retries=0
                                    }
                                }
                                out.state="ended";break
                            } catch (_: PublishRejectedException) {
                                out.state="failed";out.queue.stop();break
                            } catch (_: Exception) {
                                if (out.stopped.get() || finished.get()) break
                                retries=(retries+1).coerceAtMost(6);out.reconnects.incrementAndGet()
                                out.queue.suspend();out.state="reconnecting"
                            } finally {
                                out.operationStart=0;out.connectedAt=0;out.publisher=null;out.socket=null
                                base?.let(release)
                            }
                            if (!finished.get() && !out.stopped.get()) Thread.sleep((1000L shl (retries-1).coerceAtLeast(0)).coerceAtMost(30_000L))
                        }
                    } catch (_: InterruptedException) { Thread.currentThread().interrupt() }
                    finally { out.stop() }
                }
            }
            val reader = FlvReader(input)
            var metadata: FlvTag? = null; var videoConfig: FlvTag? = null; var audioConfig: FlvTag? = null
            // Drain even if all outputs are permanently rejected, so recording and capture stay alive.
            while (!finished.get()) {
                val tag = reader.next() ?: break
                runCatching { preview(tag) }
                if (tag.type==18) metadata=tag
                if (tag.type==9 && tag.data[1].toInt()==0) videoConfig=tag
                if (tag.type==8 && tag.data[1].toInt()==0) audioConfig=tag
                val keyframe=tag.type==9 && (tag.data[0].toInt() and 0xf0)==0x10 && tag.data[1].toInt()==1
                val headers=listOfNotNull(metadata,videoConfig,audioConfig)
                outputs.forEach { out ->
                    if (!out.stopped.get() && !out.queue.offer(tag,headers,keyframe)) out.state="buffer-full"
                }
            }
        } finally {
            finished.set(true)
            outputs.forEach { it.stop() }
            watchdog.shutdownNow();telemetry.shutdownNow();threads.shutdownNow()
            try { threads.awaitTermination(3,TimeUnit.SECONDS) } catch (_: InterruptedException) { Thread.currentThread().interrupt() }
        }
    }
}
