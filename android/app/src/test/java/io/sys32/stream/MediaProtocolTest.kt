package io.sys32.stream

import org.junit.Test
import org.junit.Assert.*
import org.junit.Assume.assumeTrue
import java.io.*
import java.net.*
import java.nio.file.Files
import java.util.concurrent.TimeUnit

class MediaProtocolTest {
    @Test fun flvTagBoundsAndCodec() {
        val data = ByteArrayOutputStream()
        DataOutputStream(data).use { out ->
            out.write(byteArrayOf(70,76,86,1,5,0,0,0,9))
            out.writeInt(0)
            out.writeByte(9); out.write(byteArrayOf(0,0,5)); out.write(byteArrayOf(0,0,1,0))
            out.write(byteArrayOf(0,0,0)); out.write(byteArrayOf(0x17,0,0,0,0)); out.writeInt(16)
        }
        val reader = FlvReader(ByteArrayInputStream(data.toByteArray()))
        val tag = reader.next()!!
        assertEquals(9,tag.type); assertEquals(1L,tag.timestamp); assertEquals(5,tag.data.size)
        assertNull(reader.next())
        assertThrows(IllegalArgumentException::class.java) {
            FlvReader(ByteArrayInputStream(data.toByteArray().also { it[it.lastIndex]=0 })).next()
        }
    }

    @Test fun publishesToLocalFfmpeg() {
        // Host-side integration test. No cellular, live accounts or external network are used.
        val available = runCatching { ProcessBuilder("ffmpeg","-version").redirectErrorStream(true).start().also {
            it.inputStream.readBytes(); it.waitFor()
        }.exitValue()==0 }.getOrDefault(false)
        assumeTrue("FFmpeg required for integration test",available)
        val dir = Files.createTempDirectory("ss32-rtmp-test").toFile()
        var receiver: Process? = null
        try {
            val source = File(dir,"source.flv")
            val output = File(dir,"received.flv")
            val generator = ProcessBuilder("ffmpeg","-hide_banner","-loglevel","error","-f","lavfi","-i","testsrc2=size=160x90:rate=10",
                "-f","lavfi","-i","sine=frequency=440:sample_rate=48000","-t","2","-c:v","libx264","-pix_fmt","yuv420p","-g","10",
                "-c:a","aac","-f","flv",source.absolutePath).redirectErrorStream(true).start()
            val generated = generator.inputStream.readBytes().toString(Charsets.UTF_8)
            assertTrue(generator.waitFor(30,TimeUnit.SECONDS)); assertEquals(generated,0,generator.exitValue())
            val port = ServerSocket(0).use { it.localPort }
            receiver = ProcessBuilder("ffmpeg","-hide_banner","-loglevel","error","-rtmp_listen","1","-i","rtmp://127.0.0.1:$port/live/test",
                "-c","copy","-f","flv",output.absolutePath).redirectErrorStream(true).redirectOutput(File(dir,"receiver.log")).start()
            var client: Socket? = null
            repeat(50) {
                if (client == null) {
                    val candidate = Socket()
                    try { candidate.connect(InetSocketAddress("127.0.0.1",port),200); client=candidate }
                    catch (_: IOException) { candidate.close(); Thread.sleep(100) }
                }
            }
            RtmpPublisher(requireNotNull(client),RtmpTarget(false,"127.0.0.1",port,"live","test")).use { publisher ->
                publisher.connect()
                source.inputStream().use { stream ->
                    val reader = FlvReader(stream)
                    while (true) publisher.publish(reader.next() ?: break)
                }
            }
            assertTrue("Receiver did not finish",receiver.waitFor(20,TimeUnit.SECONDS))
            assertTrue("No received media; "+File(dir,"receiver.log").readText(),output.exists() && output.length()>1024)
        } finally { receiver?.destroyForcibly(); dir.deleteRecursively() }
    }
}
