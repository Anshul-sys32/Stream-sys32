package io.sys32.stream

import java.math.BigInteger
import java.net.InetAddress
import java.net.InetSocketAddress
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.Date
import java.util.concurrent.FutureTask
import java.util.concurrent.TimeUnit
import javax.net.ssl.*
import org.bouncycastle.asn1.x500.X500Name
import org.bouncycastle.asn1.x509.*
import org.bouncycastle.cert.jcajce.JcaX509v3CertificateBuilder
import org.bouncycastle.cert.jcajce.JcaX509CertificateConverter
import org.bouncycastle.operator.jcajce.JcaContentSignerBuilder

/** A fresh, software-backed identity for a single relay session. No private key is written to disk. */
internal class RelayIdentity private constructor(
    val context: SSLContext,
    val certificate: X509Certificate
) {
    val fingerprint = digest(certificate).joinToString("") { "%02x".format(it.toInt() and 255) }

    companion object {
        private fun digest(cert: X509Certificate) = MessageDigest.getInstance("SHA-256").digest(cert.encoded)

        fun create(address: InetAddress): RelayIdentity {
            val random = SecureRandom()
            val keys = KeyPairGenerator.getInstance("RSA").apply { initialize(2048, random) }.generateKeyPair()
            val now = System.currentTimeMillis()
            val name = X500Name("CN=Stream-sys32 Relay")
            val builder = JcaX509v3CertificateBuilder(name, BigInteger(159, random).setBit(158),
                Date(now - 86400000L), Date(now + 30L * 86400000L), name, keys.public)
            builder.addExtension(Extension.basicConstraints, true, BasicConstraints(false))
            builder.addExtension(Extension.keyUsage, true, KeyUsage(KeyUsage.digitalSignature or KeyUsage.keyEncipherment))
            builder.addExtension(Extension.extendedKeyUsage, false, ExtendedKeyUsage(KeyPurposeId.id_kp_serverAuth))
            builder.addExtension(Extension.subjectAlternativeName, false, GeneralNames(GeneralName(GeneralName.iPAddress,address.hostAddress)))
            val cert = JcaX509CertificateConverter().getCertificate(
                builder.build(JcaContentSignerBuilder("SHA256withRSA").build(keys.private)))
            cert.verify(keys.public)
            val password = CharArray(32) { ('a'.code + random.nextInt(26)).toChar() }
            try {
                val store = KeyStore.getInstance("PKCS12").apply {
                    load(null, null)
                    setKeyEntry("relay", keys.private, password, arrayOf(cert))
                }
                val manager = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm()).apply {
                    init(store, password)
                }
                return RelayIdentity(SSLContext.getInstance("TLS").apply {
                    init(manager.keyManagers, null, random)
                }, cert)
            } finally { password.fill('\u0000') }
        }

        fun pinnedClient(pin: ByteArray): SSLContext {
            require(pin.size == 32)
            val expected = pin.copyOf()
            val trust = object : X509TrustManager {
                override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
                override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) =
                    throw CertificateException("Client authentication not supported")
                override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
                    val cert = chain.firstOrNull() ?: throw CertificateException("Missing certificate")
                    if (!MessageDigest.isEqual(expected, digest(cert))) throw CertificateException("Certificate pin mismatch")
                }
            }
            return SSLContext.getInstance("TLS").apply { init(null, arrayOf<TrustManager>(trust), SecureRandom()) }
        }
    }

    /** Uses the production TLS identity, not a mock or a permissive trust manager. */
    fun verifyLocalTls(pin: ByteArray = digest(certificate)) {
        val loopback = InetAddress.getByName("127.0.0.1")
        val clientContext = pinnedClient(pin)
        (context.serverSocketFactory.createServerSocket() as SSLServerSocket).use { listener ->
            listener.enabledProtocols = arrayOf("TLSv1.2")
            listener.soTimeout = 5000
            listener.bind(InetSocketAddress(loopback, 0))
            val server = FutureTask {
                (listener.accept() as SSLSocket).use { peer ->
                    peer.soTimeout = 5000
                    peer.startHandshake()
                    peer.outputStream.write(42)
                    peer.outputStream.flush()
                }
            }
            val thread = Thread(server, "Relay TLS self-test").apply { isDaemon = true; start() }
            try {
                (clientContext.socketFactory.createSocket() as SSLSocket).use { client ->
                    client.enabledProtocols = arrayOf("TLSv1.2")
                    client.soTimeout = 5000
                    client.connect(InetSocketAddress(loopback, listener.localPort), 5000)
                    client.startHandshake()
                    check(client.inputStream.read() == 42)
                }
                server.get(5, TimeUnit.SECONDS)
            } finally {
                listener.close()
                server.cancel(true)
                thread.join(1000)
            }
        }
    }
}
