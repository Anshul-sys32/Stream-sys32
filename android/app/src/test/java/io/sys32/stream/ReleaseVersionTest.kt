package io.sys32.stream

import org.junit.Assert.*
import org.junit.Test

class ReleaseVersionTest {
    @Test fun numericOrdering() {
        assertTrue(ReleaseVersion.parse("1.10.0")!! > ReleaseVersion.parse("1.9.9")!!)
        assertEquals(ReleaseVersion(0,1,0), ReleaseVersion.parseTag("v0.1.0"))
        assertEquals("1.10.0", ReleaseVersion.parse("1.10.0").toString())
    }
    @Test fun rejectsInvalidVersions() {
        listOf("", "v1.0.0", "01.0.0", "1.2", "1.2.3.4", "1.2.3-beta", "1.1000.0", "-1.0.0").forEach {
            assertNull(it, ReleaseVersion.parse(it))
        }
        assertNull(ReleaseVersion.parseTag("1.0.0"))
        assertNull(ReleaseVersion.parseTag("v1.0.0-rc1"))
    }
}
