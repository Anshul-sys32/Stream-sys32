package io.sys32.stream

import org.junit.Assert.*
import org.junit.Test

class RawPhoneEncoderTest {
    @Test fun frameSizes() {
        assertEquals(1382400,RawPhoneEncoder.frameBytes(1280,720))
        assertEquals(3110400,RawPhoneEncoder.frameBytes(1920,1080))
        assertThrows(IllegalArgumentException::class.java) { RawPhoneEncoder.frameBytes(4096,4096) }
    }
    @Test fun encodedPreviewPackets() {
        val sps=byteArrayOf(0x67,0x64,0,0x1f)
        val pps=byteArrayOf(0x68,0x01)
        val units=RawPhoneEncoder.nalUnits(byteArrayOf(0,0,0,1)+sps+byteArrayOf(0,0,1)+pps)
        assertEquals(2,units.size)
        assertArrayEquals(sps,units[0])
        assertArrayEquals(pps,units[1])
        val config=RelayPreview.configuration(RawPhoneEncoder.configTag(sps,pps).data)
        assertEquals(4,config.lengthSize)
        assertArrayEquals(byteArrayOf(0,0,0,1)+sps,config.sps)
        val frame=byteArrayOf(0x65,0x11)
        val tag=RawPhoneEncoder.videoTag(listOf(frame),100,true)
        assertEquals(100L,tag.timestamp)
        assertArrayEquals(byteArrayOf(0,0,0,1)+frame,RelayPreview.annexB(tag.data,4))
    }
}
