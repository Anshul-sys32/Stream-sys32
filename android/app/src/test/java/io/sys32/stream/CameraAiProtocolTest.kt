package io.sys32.stream

import org.junit.Assert.*
import org.junit.Test
import java.io.*

class CameraAiProtocolTest {
    private fun packet(size:Int,payload:ByteArray=byteArrayOf()):DataInputStream {
        val output=ByteArrayOutputStream()
        DataOutputStream(output).use { it.writeInt(size);it.write(payload) }
        return DataInputStream(ByteArrayInputStream(output.toByteArray()))
    }
    @Test fun validPacket() {
        val bytes=byteArrayOf(1,2,3,4)
        assertArrayEquals(bytes,CameraAi.packet(packet(bytes.size,bytes),4,CameraAi.MAX_FRAME))
    }
    @Test fun rejectsInvalidLengthsBeforeAllocation() {
        for(size in listOf(-1,0,3,CameraAi.MAX_FRAME+1,Int.MAX_VALUE))
            assertThrows(IllegalArgumentException::class.java) { CameraAi.packet(packet(size),4,CameraAi.MAX_FRAME) }
    }
    @Test fun rejectsTruncatedPacket() {
        assertThrows(EOFException::class.java) { CameraAi.packet(packet(4,byteArrayOf(1)),4,CameraAi.MAX_FRAME) }
    }
    @Test fun rejectsUntrustedModel() {
        assertThrows(IllegalArgumentException::class.java) { CameraAi.verifyModel(ByteArray(1_000_000)) }
    }
}
