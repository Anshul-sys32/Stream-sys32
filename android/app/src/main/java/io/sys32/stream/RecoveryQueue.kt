package io.sys32.stream

import java.util.ArrayDeque
import java.util.concurrent.TimeUnit
import java.util.concurrent.locks.ReentrantLock
import kotlin.concurrent.withLock

/** One publisher's queue. A discontinuity requires a new RTMP connection, never partial GOP dropping. */
internal class RecoveryQueue(
    private val maxBytes: Long = 8L * 1024 * 1024,
    private val maxTags: Int = 1024,
    private val maxAgeMs: Long = 2500,
    private val clock: () -> Long = { System.nanoTime() / 1_000_000 }
) {
    data class Metrics(val bytes: Long, val tags: Int, val ageMs: Long, val dropped: Long)
    private data class Entry(val tag: FlvTag, val time: Long)
    private val lock = ReentrantLock()
    private val changed = lock.newCondition()
    private val queue = ArrayDeque<Entry>()
    private var bytes = 0L
    private var dropped = 0L
    private var accepting = false
    private var keyframe = true
    private var restart = false
    private var stopped = false
    private fun age(now: Long) = queue.peekFirst()?.let { (now-it.time).coerceAtLeast(0) } ?: 0
    private fun discard() { dropped += queue.size; queue.clear(); bytes = 0 }
    fun begin() = lock.withLock {
        if (!stopped) {
            discard(); restart = false; keyframe = true; accepting = true; changed.signalAll()
        }
    }
    fun suspend() = lock.withLock {
        accepting = false; restart = false; discard(); keyframe = true; changed.signalAll()
    }
    fun stop() = lock.withLock {
        stopped = true; accepting = false; discard(); changed.signalAll()
    }
    private fun overflow() {
        accepting = false; restart = true; keyframe = true; discard(); changed.signalAll()
    }
    /** Returns false only when this offer triggered a discontinuity. */
    fun offer(tag: FlvTag, headers: List<FlvTag>, isKeyframe: Boolean): Boolean = lock.withLock {
        if (stopped) return true
        if (!accepting) { dropped++; return true }
        val now = clock()
        if (age(now) >= maxAgeMs) { dropped++; overflow(); return false }
        if (keyframe && (!isKeyframe || headers.none { it.type == 9 })) { dropped++; return true }
        val incoming = if (keyframe) headers.map { it.copy(timestamp=tag.timestamp) } + tag else listOf(tag)
        val size = incoming.sumOf { it.data.size.toLong() }
        if (bytes+size > maxBytes || queue.size+incoming.size > maxTags) {
            dropped += incoming.size; overflow(); return false
        }
        keyframe = false
        incoming.forEach { queue.addLast(Entry(it,now)) }
        bytes += size
        changed.signalAll()
        true
    }
    fun expire(): Boolean = lock.withLock {
        if (accepting && age(clock()) >= maxAgeMs) overflow()
        restart
    }
    fun poll(): FlvTag? = lock.withLock {
        if (queue.isEmpty() && accepting && !stopped) changed.await(100,TimeUnit.MILLISECONDS)
        if (accepting && age(clock()) >= maxAgeMs) overflow()
        if (restart || stopped || !accepting) return null
        queue.pollFirst()?.let { bytes -= it.tag.data.size; it.tag }
    }
    fun metrics(): Metrics = lock.withLock { Metrics(bytes,queue.size,age(clock()),dropped) }
}
