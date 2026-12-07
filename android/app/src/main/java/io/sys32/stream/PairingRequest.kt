package io.sys32.stream

import java.io.DataOutputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.security.MessageDigest
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509TrustManager

internal class PairingTransferException(val stage: String, val diagnostic: String? = null) : java.io.IOException("Pairing transfer failed at $stage")

internal data class PairingRequest(val host: String, val port: Int, val pin: String, val challenge: String) {
    companion object {
        private val hash = Regex("[0-9a-fA-F]{64}")
        private val nonce = Regex("[0-9a-f]{64}")
        fun parse(raw: String): PairingRequest? {
            if (raw.length > 512) return null
            val lines = raw.split('\n')
            if (lines.size != 4 || lines[0] != "stream-sys32/pair-request/1") return null
            val endpoint = lines[1].split(':')
            if (endpoint.size != 2 || !RelayConfig.privateIpv4(endpoint[0])) return null
            val port = endpoint[1].toIntOrNull() ?: return null
            if (port !in 1024..65535 || port.toString() != endpoint[1]) return null
            if (!hash.matches(lines[2]) || !nonce.matches(lines[3])) return null
            return PairingRequest(endpoint[0], port, lines[2].lowercase(java.util.Locale.ROOT), lines[3])
        }
    }

    /** Local-only TLS: trust exactly the certificate physically scanned from the PC. */
    fun send(pairing: String, socket: Socket) {
        val lines = pairing.split('\n')
        require(lines.size == 3)
        val local = lines[0].removeSuffix(":9443")
        require(RelayConfig.privateIpv4(local) && local != host && lines[0] == "$local:9443")
        require(Regex("[0-9a-fA-F]{64}").matches(lines[1]) && Regex("[A-Za-z0-9_=-]{40,64}").matches(lines[2]))
        val expected = pin.chunked(2).map { it.toInt(16).toByte() }.toByteArray()
        var pinMismatch = false
        var clockMismatch = false
        val trust = object : X509TrustManager {
            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
            override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) =
                throw java.security.cert.CertificateException("Client authentication not supported")
            override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
                if (chain.isEmpty() || !MessageDigest.isEqual(expected, MessageDigest.getInstance("SHA-256").digest(chain[0].encoded)))
                    { pinMismatch = true; throw java.security.cert.CertificateException("Pairing certificate mismatch") }
                try { chain[0].checkValidity() } catch (ex: java.security.cert.CertificateException) { clockMismatch = true; throw ex }
            }
        }
        val tls = SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), null) }
        try { socket.bind(InetSocketAddress(local, 0)) } catch (_: Exception) { throw PairingTransferException("local") }
        try { socket.connect(InetSocketAddress(host, port), 8000) } catch (_: Exception) { throw PairingTransferException("connect") }
        socket.soTimeout = 8000
        (tls.socketFactory.createSocket(socket, host, port, true) as SSLSocket).use { secure ->
            secure.enabledProtocols = RelayIdentity.protocols(secure.supportedProtocols)
            secure.soTimeout = 8000
            try { secure.startHandshake() } catch (ex: Exception) {
                throw PairingTransferException(if (pinMismatch) "pin" else if (clockMismatch) "clock" else "tls", RelayIdentity.describeFailure(ex))
            }
            val bytes = ("stream-sys32/pair-response/1\n$challenge\n$pairing").toByteArray(Charsets.US_ASCII)
            require(bytes.size <= 512)
            val out = DataOutputStream(secure.outputStream)
            try {
                out.writeShort(bytes.size)
                out.write(bytes)
                out.flush()
                val ack = ByteArray(3)
                java.io.DataInputStream(secure.inputStream).readFully(ack)
                if (!ack.contentEquals("OK\n".toByteArray(Charsets.US_ASCII))) throw PairingTransferException("response")
            } catch (_: Exception) { throw PairingTransferException("response") }
            finally { bytes.fill(0) }
        }
    }
}
