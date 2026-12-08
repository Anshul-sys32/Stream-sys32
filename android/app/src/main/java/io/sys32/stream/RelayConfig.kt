package io.sys32.stream

import java.util.Locale

/** Shared validation for the UI and service boundary; no DNS or network access. */
enum class RelayUplink(val id: String, val label: String) {
    CELLULAR("cellular", "Cellular"),
    WIFI("wifi", "Wi-Fi");

    companion object {
        // Missing extra is backwards-compatible; malformed explicit values are rejected.
        fun parse(value: String?): RelayUplink? = if (value == null) CELLULAR else entries.firstOrNull { it.id == value }
    }
}

object RelayConfig {
    fun privateIpv4(value: String): Boolean {
        val fields = value.split('.')
        if (fields.size != 4 || fields.any { it.isEmpty() || it.length > 3 ||
                it.any { c -> c !in '0'..'9' } || (it.length > 1 && it[0] == '0') ||
                (it.toIntOrNull() ?: -1) !in 0..255 }) return false
        val a = fields[0].toInt()
        val b = fields[1].toInt()
        return a == 10 || (a == 172 && b in 16..31) || (a == 192 && b == 168)
    }

    fun publishingHosts(value: String): Set<String>? {
        if (value.length > 16384 || value.isBlank()) return null
        val hosts = value.trim().split(Regex("\\s+")).map { it.lowercase(Locale.ROOT) }
        if (hosts.size > 128 || hosts.any { host ->
                host.length !in 3..253 || !host.contains('.') ||
                host.split('.').any { label -> label.length !in 1..63 ||
                    !label.first().isLetterOrDigit() || !label.last().isLetterOrDigit() ||
                    label.any { it !in 'a'..'z' && it !in '0'..'9' && it != '-' } } ||
                host.last() in '0'..'9'
            }) return null
        return hosts.toSet()
    }
}
