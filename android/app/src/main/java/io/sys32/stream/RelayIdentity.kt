package io.sys32.stream

import java.math.BigInteger
import java.net.InetAddress
import java.net.InetSocketAddress
import java.security.KeyPairGenerator
import java.security.Principal
import java.security.PrivateKey
import java.net.Socket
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
            // Avoid OEM-dependent PKCS12 import and KeyManagerFactory alias selection.
            // This key is used only by the local relay server and never persisted.
            val manager = RelayServerKeyManager(keys.private, cert)
            return RelayIdentity(SSLContext.getInstance("TLS").apply {
                init(arrayOf<KeyManager>(manager), null, random)
            }, cert)
        }

        fun protocols(supported: Array<String>): Array<String> =
            supported.filter { it == "TLSv1.3" || it == "TLSv1.2" }.toTypedArray().also {
                require(it.isNotEmpty()) { "TLS 1.2 or 1.3 required" }
            }

        fun configureServer(listener: SSLServerSocket) {
            listener.useClientMode = false
            listener.needClientAuth = false
            listener.enabledProtocols = protocols(listener.supportedProtocols)
        }

        fun describeFailure(ex: Throwable): String {
            // Never log free-form exception messages (may contain peer data or credentials).
            val causes = generateSequence(ex) { it.cause }.take(5).toList()
            val kind = when {
                causes.any { it is java.net.SocketTimeoutException } -> "timeout"
                causes.any { it is java.security.cert.CertificateExpiredException || it is java.security.cert.CertificateNotYetValidException } -> "certificate clock"
                causes.any { it is java.security.cert.CertificateException } -> "certificate rejected"
                causes.any { it is SSLProtocolException } -> "TLS protocol negotiation"
                causes.any { it is SSLHandshakeException } -> "TLS negotiation or peer rejection"
                causes.any { it is java.io.EOFException || it is java.net.SocketException } -> "connection closed"
                else -> "local TLS error"
            }
            return "$kind (" + causes.joinToString(" / ") { it.javaClass.simpleName } + ")"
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
    fun verifyLocalTls(pin: ByteArray = digest(certificate), protocol: String? = null) {
        val loopback = InetAddress.getByName("127.0.0.1")
        val clientContext = pinnedClient(pin)
        (context.serverSocketFactory.createServerSocket() as SSLServerSocket).use { listener ->
            configureServer(listener)
            if (protocol != null) listener.enabledProtocols = arrayOf(protocol)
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
                    client.enabledProtocols = protocol?.let { arrayOf(it) } ?: protocols(client.supportedProtocols)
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

// A single in-memory RSA server identity, independent of the device key-store provider.
// TLS authenticates the server certificate; clients still prove the relay token.
internal class RelayServerKeyManager(private val key: PrivateKey, private val cert: X509Certificate) : X509ExtendedKeyManager() {
    private val alias = "relay"
    private fun supports(keyType: String?) = keyType == "RSA" || keyType?.startsWith("RSA_") == true
    override fun getServerAliases(keyType: String?, issuers: Array<out Principal>?): Array<String>? =
        if (supports(keyType)) arrayOf(alias) else null
    override fun chooseServerAlias(keyType: String?, issuers: Array<out Principal>?, socket: Socket?): String? =
        if (supports(keyType)) alias else null
    override fun chooseEngineServerAlias(keyType: String?, issuers: Array<out Principal>?, engine: SSLEngine?): String? =
        if (supports(keyType)) alias else null
    override fun getCertificateChain(alias: String?): Array<X509Certificate>? = if (alias == this.alias) arrayOf(cert) else null
    override fun getPrivateKey(alias: String?): PrivateKey? = if (alias == this.alias) key else null
    override fun getClientAliases(keyType: String?, issuers: Array<out Principal>?): Array<String>? = null
    override fun chooseClientAlias(keyType: Array<out String>?, issuers: Array<out Principal>?, socket: Socket?): String? = null
    override fun chooseEngineClientAlias(keyType: Array<out String>?, issuers: Array<out Principal>?, engine: SSLEngine?): String? = null
}
