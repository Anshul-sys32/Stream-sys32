package io.sys32.stream

import org.junit.Assert.*
import org.junit.Test

class RelayPreviewTest {
    @Test fun avcConfigAndFrame() {
        val config=byteArrayOf(0x17,0,0,0,0,1,0x64,0,0x1f,0xff.toByte(),0xe1.toByte(),
            0,2,0x67,0x64,1,0,2,0x68,0x01)
        val parsed=RelayPreview.configuration(config)
        assertEquals(4,parsed.lengthSize)
        assertArrayEquals(byteArrayOf(0,0,0,1,0x67,0x64),parsed.sps)
        assertArrayEquals(byteArrayOf(0,0,0,1,0x68,0x01),parsed.pps)
        val frame=byteArrayOf(0x17,1,0,0,0,0,0,0,2,0x65,0x11,0,0,0,1,0x06)
        assertArrayEquals(byteArrayOf(0,0,0,1,0x65,0x11,0,0,0,1,0x06),RelayPreview.annexB(frame,4))
    }

    @Test fun malformedInputIsRejected() {
        assertThrows(IllegalArgumentException::class.java) { RelayPreview.configuration(byteArrayOf(0x17,0)) }
        assertThrows(IllegalArgumentException::class.java) {
            RelayPreview.annexB(byteArrayOf(0x17,1,0,0,0,0,0,0,10,0x65),4)
        }
        assertThrows(IllegalArgumentException::class.java) { RelayPreview.annexB(ByteArray(5),0) }
    }
}
