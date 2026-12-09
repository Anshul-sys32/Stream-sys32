package io.sys32.stream

import java.io.File
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.security.MessageDigest
import org.json.JSONObject

internal object UpdateIntegrity {
    const val APK = "Stream-sys32-Android.apk"
    const val MAX_APK = 512L * 1024 * 1024
    private const val BASE = "https://github.com/Anshul-sys32/Stream-sys32/releases/download/"
    private val hosts = setOf("github.com", "api.github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com")
    data class Release(val version: ReleaseVersion, val size: Long)

    fun checksum(text: String): String {
        require(text.length <= 65536)
        val matches = text.lineSequence().mapNotNull {
            val line = it.trimEnd('\r')
            val match = Regex("([0-9a-fA-F]{64}) [ *]Stream-sys32-Android\\.apk").matchEntire(line)
            match?.groupValues?.get(1)?.lowercase()
        }.toList()
        require(matches.size == 1) { "Missing or duplicate APK checksum" }
        return matches.single()
    }

    fun allowed(uri: URI): Boolean = uri.scheme == "https" && uri.host in hosts &&
        (uri.port == -1 || uri.port == 443) && uri.userInfo == null

    private fun <T> get(address: String, cancelled: () -> Boolean, read: (HttpURLConnection) -> T): T {
        var uri = URI(address)
        repeat(6) {
            check(!cancelled())
            require(allowed(uri))
            val connection = URL(uri.toString()).openConnection() as HttpURLConnection
            try {
                connection.connectTimeout = 15000
                connection.readTimeout = 15000
                connection.instanceFollowRedirects = false
                connection.setRequestProperty("User-Agent", "Stream-sys32 Android updater")
                connection.setRequestProperty("Accept-Encoding", "identity")
                val status = connection.responseCode
                if (status in setOf(301, 302, 303, 307, 308)) {
                    uri = uri.resolve(connection.getHeaderField("Location") ?: error("Missing redirect"))
                } else return read(connection)
            } finally { connection.disconnect() }
        }
        error("Too many redirects")
    }
    private fun text(input: InputStream, limit: Int, cancelled: () -> Boolean): String {
        val output = java.io.ByteArrayOutputStream()
        val buffer = ByteArray(8192)
        while (true) {
            check(!cancelled())
            val n = input.read(buffer)
            if (n < 0) break
            require(output.size() + n <= limit)
            output.write(buffer, 0, n)
        }
        return output.toString("UTF-8")
    }
    fun find(current: ReleaseVersion, cancelled: () -> Boolean): Release? =
        get("https://api.github.com/repos/Anshul-sys32/Stream-sys32/releases/latest", cancelled) { connection ->
            if (connection.responseCode == 404) return@get null
            require(connection.responseCode == 200)
            val json = connection.inputStream.use { JSONObject(text(it, 1024 * 1024, cancelled)) }
            require(!json.getBoolean("draft") && !json.getBoolean("prerelease"))
            val version = ReleaseVersion.parseTag(json.getString("tag_name")) ?: error("Invalid release")
            if (version <= current) return@get null
            val assets = json.getJSONArray("assets")
            val entries = (0 until assets.length()).map { assets.getJSONObject(it) }
            val apk = entries.single { it.getString("name") == APK }
            entries.single { it.getString("name") == "SHA256SUMS.txt" }
            val size = apk.getLong("size")
            require(size in 1..MAX_APK)
            Release(version, size)
        }
    fun download(release: Release, file: File, cancelled: () -> Boolean, progress: (Long) -> Unit): String {
        val prefix = BASE + "v" + release.version + "/"
        val hash = get(prefix + "SHA256SUMS.txt", cancelled) {
            require(it.responseCode == 200)
            it.inputStream.use { input -> checksum(text(input, 65536, cancelled)) }
        }
        val part = File(file.parentFile, file.name + ".part")
        try {
            get(prefix + APK, cancelled) { connection ->
                require(connection.responseCode == 200)
                require(connection.contentLengthLong < 0 || connection.contentLengthLong == release.size)
                val digest = MessageDigest.getInstance("SHA-256")
                connection.inputStream.use { input ->
                    part.outputStream().use { output ->
                        val buffer = ByteArray(65536)
                        var count = 0L
                        var reported = 0L
                        while (true) {
                            check(!cancelled())
                            val n = input.read(buffer)
                            if (n < 0) break
                            count += n
                            require(count <= release.size)
                            output.write(buffer, 0, n)
                            digest.update(buffer, 0, n)
                            if (count - reported >= 262144 || count == release.size) { reported = count; progress(count) }
                        }
                        require(count == release.size)
                        require(digest.digest().hex() == hash)
                    }
                }
            }
            check(!cancelled())
            require(part.renameTo(file))
            return hash
        } finally { part.delete() }
    }
    fun verify(file: File, hash: String, size: Long) {
        require(size in 1..MAX_APK && file.length() == size && hash.matches(Regex("[0-9a-f]{64}")))
        val digest = MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input ->
            val buffer = ByteArray(65536)
            while (true) { val n = input.read(buffer); if (n < 0) break; digest.update(buffer, 0, n) }
        }
        require(digest.digest().hex() == hash)
    }
    private fun ByteArray.hex() = joinToString("") { "%02x".format(it.toInt() and 255) }
}
