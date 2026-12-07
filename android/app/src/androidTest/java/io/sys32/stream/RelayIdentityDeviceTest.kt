package io.sys32.stream

import java.net.InetAddress
import java.security.MessageDigest
import javax.net.ssl.SSLException
import org.junit.Assert.*
import org.junit.Test

class RelayIdentityDeviceTest {
    @Test fun exactPinCompletesRealTlsHandshake() {
        val identity = RelayIdentity.create(InetAddress.getByName("192.168.43.1"))
        assertEquals(64, identity.fingerprint.length)
        identity.verifyLocalTls()
        identity.verifyLocalTls(protocol = "TLSv1.2")
        if ("TLSv1.3" in identity.context.supportedSSLParameters.protocols) identity.verifyLocalTls(protocol = "TLSv1.3")
    }

    @Test fun freshIdentityAndWrongPinRejected() {
        val first = RelayIdentity.create(InetAddress.getByName("192.168.43.1"))
        val second = RelayIdentity.create(InetAddress.getByName("192.168.43.1"))
        assertNotEquals(first.fingerprint, second.fingerprint)
        val wrongPin = MessageDigest.getInstance("SHA-256").digest(second.certificate.encoded)
        try {
            first.verifyLocalTls(wrongPin)
            fail("Wrong pin accepted")
        } catch (_: SSLException) { }
    }
}
