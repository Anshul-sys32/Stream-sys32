package io.sys32.stream

import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaFormat
import java.io.DataInputStream
import java.io.InputStream
import java.io.OutputStream
import kotlin.math.abs

internal object RawPhoneAudio {
    fun serve(input: InputStream, output: OutputStream, received: (Long)->Unit) {
        val codec=MediaCodec.createEncoderByType("audio/mp4a-latm")
        try {
            val format=MediaFormat.createAudioFormat("audio/mp4a-latm",48000,2).apply {
                setInteger(MediaFormat.KEY_AAC_PROFILE,MediaCodecInfo.CodecProfileLevel.AACObjectLC)
                setInteger(MediaFormat.KEY_BIT_RATE,160000)
                setInteger(MediaFormat.KEY_MAX_INPUT_SIZE,4096)
            }
            codec.configure(format,null,null,MediaCodec.CONFIGURE_FLAG_ENCODE);codec.start()
            PhoneEventLog.add("AAC encoder started: "+codec.name+" · 48 kHz stereo · 160 kbps")
            output.write("OK\n".toByteArray(Charsets.US_ASCII));output.flush()
            val source=DataInputStream(input);val block=ByteArray(4096);val info=MediaCodec.BufferInfo()
            var samples=0L;var encoded=0L;var peak=0;var last=System.nanoTime();var lastLog=last
            fun drain(wait:Long=0) {
                var delay=wait
                while(true) {
                    val index=codec.dequeueOutputBuffer(info,delay);delay=0
                    if(index==MediaCodec.INFO_OUTPUT_FORMAT_CHANGED)continue
                    if(index<0)return
                    if(info.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG==0)encoded+=info.size
                    codec.releaseOutputBuffer(index,false)
                }
            }
            while(true) {
                source.readFully(block);if(samples==0L)PhoneEventLog.add("First complete raw PCM block received");received(block.size.toLong())
                for(i in block.indices step 2) {
                    val sample=((block[i].toInt() and 255) or (block[i+1].toInt() shl 8)).toShort().toInt()
                    peak=maxOf(peak,abs(sample))
                }
                val deadline=System.nanoTime()+2_000_000_000L
                var index=codec.dequeueInputBuffer(0)
                while(index<0) {
                    drain(1000);check(System.nanoTime()<deadline){"AAC encoder stalled"}
                    index=codec.dequeueInputBuffer(1000)
                }
                checkNotNull(codec.getInputBuffer(index)).apply{clear();put(block)}
                codec.queueInputBuffer(index,0,block.size,samples*1_000_000L/48000,0)
                samples+=1024;drain()
                val now=System.nanoTime()
                if(now-last>=1_000_000_000L) {
                    val kbps=encoded*8/((now-last)/1_000_000L)
                    output.write("A $kbps $peak\n".toByteArray(Charsets.US_ASCII));output.flush()
                    if(now-lastLog>=5_000_000_000L) {
                        PhoneEventLog.add("AAC: $kbps kbps · PCM peak $peak");lastLog=now
                    }
                    encoded=0;peak=0;last=now
                }
            }
        } finally {
            runCatching{codec.stop()};runCatching{codec.release()}
            PhoneEventLog.add("AAC encoder released")
        }
    }
}
