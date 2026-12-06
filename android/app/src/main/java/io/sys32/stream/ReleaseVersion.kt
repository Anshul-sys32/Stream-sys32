package io.sys32.stream

/** Numeric stable release versions shared with the Windows release convention. */
data class ReleaseVersion(val major: Int, val minor: Int, val patch: Int) : Comparable<ReleaseVersion> {
    override fun compareTo(other: ReleaseVersion): Int =
        compareValuesBy(this, other, { it.major }, { it.minor }, { it.patch })
    override fun toString() = "$major.$minor.$patch"

    companion object {
        private val pattern = Regex("(0|[1-9][0-9]{0,2})\\.(0|[1-9][0-9]{0,2})\\.(0|[1-9][0-9]{0,2})")
        fun parse(value: String?): ReleaseVersion? {
            val match = value?.let { pattern.matchEntire(it) } ?: return null
            val (a, b, c) = match.destructured
            return ReleaseVersion(a.toInt(), b.toInt(), c.toInt())
        }
        fun parseTag(tag: String?): ReleaseVersion? =
            if (tag?.startsWith("v") == true) parse(tag.substring(1)) else null
    }
}
