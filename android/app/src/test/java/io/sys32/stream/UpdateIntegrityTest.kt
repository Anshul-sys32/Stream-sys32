package io.sys32.stream

import org.junit.Assert.*
import org.junit.Test
import java.io.File
import java.net.URI

class UpdateIntegrityTest {
    private fun rejects(action: () -> Unit) {
        try { action(); fail("Invalid update accepted") } catch (_: IllegalArgumentException) {}
    }
    @Test fun exactChecksum() {
        val hash = "a".repeat(64)
        assertEquals(hash, UpdateIntegrity.checksum(hash.uppercase() + "  " + UpdateIntegrity.APK + "\n"))
        assertEquals(hash, UpdateIntegrity.checksum(hash + " *" + UpdateIntegrity.APK))
        rejects { UpdateIntegrity.checksum(hash + "  wrong.apk") }
        rejects { UpdateIntegrity.checksum(hash + "  " + UpdateIntegrity.APK + "\n" + hash + "  " + UpdateIntegrity.APK) }
        rejects { UpdateIntegrity.checksum("x".repeat(64) + "  " + UpdateIntegrity.APK) }
    }
    @Test fun officialHttpsOnly() {
        assertTrue(UpdateIntegrity.allowed(URI("https://github.com/Anshul-sys32/Stream-sys32/releases/download/v1.2.3/" + UpdateIntegrity.APK)))
        assertTrue(UpdateIntegrity.allowed(URI("https://release-assets.githubusercontent.com/path")))
        for (uri in listOf("http://github.com/x", "https://github.com.evil.example/x", "https://evil.example/x", "https://github.com:444/x", "https://user@github.com/x"))
            assertFalse(UpdateIntegrity.allowed(URI(uri)))
    }
    @Test fun verifyBytesAndSize() {
        val file = File.createTempFile("ss32-update-", ".apk")
        try {
            file.writeText("abc")
            val hash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
            UpdateIntegrity.verify(file,hash,3)
            rejects { UpdateIntegrity.verify(file,"0".repeat(64),3) }
            rejects { UpdateIntegrity.verify(file,hash,4) }
        } finally { file.delete() }
    }
}
