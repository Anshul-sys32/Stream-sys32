package io.sys32.stream

import org.junit.Assert.*
import org.junit.Test

class PairingRequestTest {
    private val pin = "A".repeat(64)
    private val nonce = "b".repeat(64)
    private val valid = "stream-sys32/pair-request/1\n192.168.43.2:49200\n$pin\n$nonce"
    @Test fun parsesOnlyStreamSys32Requests() {
        val request = requireNotNull(PairingRequest.parse(valid))
        assertEquals("192.168.43.2", request.host)
        assertEquals(49200, request.port)
        assertEquals(pin.lowercase(), request.pin)
        assertEquals(nonce, request.challenge)
    }
    @Test fun rejectsUnsafeRequests() {
        listOf(valid.replace("192.168.43.2","8.8.8.8"),
            valid.replace("192.168.43.2","192.168.043.2"),
            valid.replace("49200","443"),
            valid.replace("49200","65536"),
            valid.replace("49200","049200"),
            valid.replace(pin,"bad"),
            valid.replace(nonce,"bad"),
            valid.replace("stream-sys32/pair-request/1","camrelay/pair/1"),
            valid+"\nextra", "x".repeat(513)).forEach {
                assertNull(PairingRequest.parse(it))
            }
    }
}
