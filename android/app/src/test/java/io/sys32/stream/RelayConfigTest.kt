package io.sys32.stream

import org.junit.Assert.*
import org.junit.Test

class RelayConfigTest {
    @Test fun uplinkSelectionIsExplicit() {
        assertEquals(RelayUplink.CELLULAR, RelayUplink.parse(null))
        assertEquals(RelayUplink.CELLULAR, RelayUplink.parse("cellular"))
        assertEquals(RelayUplink.WIFI, RelayUplink.parse("wifi"))
        listOf("", "auto", "vpn", "WIFI", "ethernet").forEach { assertNull(RelayUplink.parse(it)) }
    }

    @Test fun privateIpv4Only() {
        listOf("10.0.0.1", "172.16.0.1", "172.31.255.254", "192.168.43.1").forEach {
            assertTrue(it, RelayConfig.privateIpv4(it))
        }
        listOf("", "8.8.8.8", "127.0.0.1", "169.254.1.2", "172.15.1.1", "172.32.1.1", "192.168.0.256",
            "192.168.043.1", "192.168.1", "192.168.1.1:9443", "::1", "192.168.1.-1").forEach {
            assertFalse(it, RelayConfig.privateIpv4(it))
        }
    }

    @Test fun exactHostnamesOnly() {
        assertEquals(setOf("a.rtmps.youtube.com", "live.twitch.tv"),
            RelayConfig.publishingHosts("A.RTMPS.YOUTUBE.COM\n live.twitch.tv a.rtmps.youtube.com"))
        listOf("", "https://live.twitch.tv", "*.twitch.tv", "live.twitch.tv:443", "live..twitch.tv",
            "-live.twitch.tv", "localhost", "8.8.8.8", "live.twitch.tv invalid/path",
            "a".repeat(64) + ".example.com", "a".repeat(16385)).forEach {
            assertNull(it.take(100), RelayConfig.publishingHosts(it))
        }
    }
}
