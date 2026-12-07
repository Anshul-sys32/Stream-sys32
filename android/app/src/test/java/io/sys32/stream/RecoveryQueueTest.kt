package io.sys32.stream

import org.junit.Assert.*
import org.junit.Test

class RecoveryQueueTest {
    private val config=FlvTag(9,0,byteArrayOf(0x17,0,0,0,0))
    private fun frame(timestamp:Long,size:Int=8,key:Boolean=false)=FlvTag(9,timestamp,ByteArray(size).also {
        it[0]=if(key)0x17 else 0x27
        it[1]=1
    })
    @Test fun discardsDuringConnectionAndRequiresNewKeyframe() {
        var now=100L
        val q=RecoveryQueue(clock={now})
        q.offer(frame(100),listOf(config),false)
        assertEquals(0,q.metrics().tags)
        q.begin()
        q.offer(frame(200),listOf(config),false)
        assertEquals(0,q.metrics().tags)
        assertTrue(q.offer(frame(1000,key=true),listOf(config),true))
        assertEquals(1000L,q.poll()!!.timestamp)
        assertEquals(1000L,q.poll()!!.timestamp)
        assertEquals(2L,q.metrics().dropped)
        q.stop()
    }
    @Test fun staleMediaForcesDiscontinuityEvenBelowMemoryLimit() {
        var now=100L
        val q=RecoveryQueue(maxAgeMs=2500,clock={now})
        q.begin()
        q.offer(frame(100,key=true),listOf(config),true)
        now+=2499
        assertFalse(q.expire())
        now++
        assertTrue(q.expire())
        assertEquals(0L,q.metrics().bytes)
        assertEquals(0,q.metrics().tags)
        assertNull(q.poll())
        q.suspend();q.begin()
        q.offer(frame(3000),listOf(config),false)
        assertEquals(0,q.metrics().tags)
        q.offer(frame(4000,key=true),listOf(config),true)
        assertEquals(4000L,q.poll()!!.timestamp)
        q.stop()
    }
    @Test fun overflowIsolatesOnlyAffectedDestination() {
        val slow=RecoveryQueue(maxBytes=24,maxTags=5)
        val healthy=RecoveryQueue(maxBytes=24,maxTags=5)
        listOf(slow,healthy).forEach{it.begin();it.offer(frame(0,key=true),listOf(config),true)}
        healthy.poll();healthy.poll()
        assertTrue(slow.offer(frame(1),listOf(config),false))
        assertFalse(slow.offer(frame(2),listOf(config),false))
        assertTrue(slow.expire())
        assertEquals(0L,slow.metrics().bytes)
        assertTrue(healthy.offer(frame(2),listOf(config),false))
        assertEquals(2L,healthy.poll()!!.timestamp)
        assertFalse(healthy.expire())
        slow.stop();healthy.stop()
    }
    @Test fun tagCountBound() {
        val q=RecoveryQueue(maxBytes=1000,maxTags=2)
        q.begin()
        assertTrue(q.offer(frame(0,key=true),listOf(config),true))
        assertFalse(q.offer(frame(1),listOf(config),false))
        assertTrue(q.expire())
        q.stop()
    }
}
