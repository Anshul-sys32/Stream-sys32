package io.sys32.stream

import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.media.MediaFormat
import android.os.Build
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.InputStream
import java.io.OutputStream

/** Local-only experimental raw I420 -> Android H.264 encoder. No publishing or PC fallback. */
internal object RawPhoneEncoder {
    private const val MIME = "video/avc"

    internal fun frameBytes(width: Int, height: Int): Int {
        require((width == 1280 && height == 720) || (width == 1920 && height == 1080))
        return width * height * 3 / 2
    }

    // Android AVC output normally uses Annex B. Accept a single unprefixed NAL too.
    internal fun nalUnits(bytes: ByteArray): List<ByteArray> {
        fun prefix(i: Int): Int {
            if (i+3 < bytes.size && bytes[i]==0.toByte() && bytes[i+1]==0.toByte() &&
                bytes[i+2]==0.toByte() && bytes[i+3]==1.toByte()) return 4
            if (i+2 < bytes.size && bytes[i]==0.toByte() && bytes[i+1]==0.toByte() && bytes[i+2]==1.toByte()) return 3
            return 0
        }
        val first = prefix(0)
        if (first == 0) {
            // Some encoders return length-prefixed access units.
            var p=0
            val units=mutableListOf<ByteArray>()
            while(p+4<=bytes.size) {
                val n=((bytes[p].toLong() and 255) shl 24) or ((bytes[p+1].toLong() and 255) shl 16) or
                    ((bytes[p+2].toLong() and 255) shl 8) or (bytes[p+3].toLong() and 255)
                p+=4
                if(n<=0 || n>bytes.size-p) break
                units.add(bytes.copyOfRange(p,p+n.toInt()));p+=n.toInt()
                if(p==bytes.size)return units
            }
            require(bytes.isNotEmpty() && (bytes[0].toInt() and 31) in 1..23)
            return listOf(bytes)
        }
        val result=mutableListOf<ByteArray>()
        var start=first;var p=start
        while(p<bytes.size) {
            val size=prefix(p)
            if(size>0) {
                if(p>start)result.add(bytes.copyOfRange(start,p))
                start=p+size;p=start
            } else p++
        }
        if(start<bytes.size)result.add(bytes.copyOfRange(start,bytes.size))
        require(result.isNotEmpty())
        return result
    }
    internal fun configTag(sps: ByteArray,pps: ByteArray): FlvTag {
        require(sps.size in 4..65535 && pps.size in 1..65535)
        val bytes=ByteArrayOutputStream()
        DataOutputStream(bytes).use { out ->
            out.write(byteArrayOf(0x17,0,0,0,0,1,sps[1],sps[2],sps[3],0xff.toByte(),0xe1.toByte()))
            out.writeShort(sps.size);out.write(sps)
            out.writeByte(1);out.writeShort(pps.size);out.write(pps)
        }
        return FlvTag(9,0,bytes.toByteArray())
    }
    internal fun videoTag(units: List<ByteArray>,timestamp: Long,key: Boolean): FlvTag {
        val bytes=ByteArrayOutputStream()
        DataOutputStream(bytes).use { out ->
            out.write(byteArrayOf((if(key)0x17 else 0x27).toByte(),1,0,0,0))
            units.forEach { out.writeInt(it.size);out.write(it) }
        }
        return FlvTag(9,timestamp,bytes.toByteArray())
    }

    private fun encoder(width: Int,height: Int,fps: Int,kbps: Int): MediaCodec {
        require(Build.VERSION.SDK_INT>=29) { "Android 10 or later required" }
        val format=MediaFormat.createVideoFormat(MIME,width,height).apply {
            setInteger(MediaFormat.KEY_COLOR_FORMAT,MediaCodecInfo.CodecCapabilities.COLOR_FormatYUV420Flexible)
            setInteger(MediaFormat.KEY_BIT_RATE,kbps*1000)
            setInteger(MediaFormat.KEY_FRAME_RATE,fps)
            setInteger(MediaFormat.KEY_I_FRAME_INTERVAL,2)
            setInteger(MediaFormat.KEY_MAX_B_FRAMES,0)
        }
        for(info in MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos) {
            if(!info.isEncoder || !info.isHardwareAccelerated || info.supportedTypes.none { it.equals(MIME,true) })continue
            val caps=runCatching { info.getCapabilitiesForType(MIME) }.getOrNull()?:continue
            if(!caps.colorFormats.contains(MediaCodecInfo.CodecCapabilities.COLOR_FormatYUV420Flexible))continue
            if(!caps.videoCapabilities.areSizeAndRateSupported(width,height,fps.toDouble()) ||
                !caps.videoCapabilities.bitrateRange.contains(kbps*1000))continue
            val codec=runCatching { MediaCodec.createByCodecName(info.name) }.getOrNull()?:continue
            try { codec.configure(format,null,null,MediaCodec.CONFIGURE_FLAG_ENCODE);codec.start();return codec }
            catch(_: Exception) { runCatching { codec.release() } }
        }
        error("No compatible hardware AVC encoder")
    }
    private fun fill(codec: MediaCodec,index: Int,frame: ByteArray,w: Int,h: Int) {
        // Use Android's actual plane strides rather than assuming a vendor NV12 layout.
        val image=checkNotNull(codec.getInputImage(index))
        try {
            require(image.planes.size==3)
            var offset=0
            for(i in 0..2) {
                val plane=image.planes[i]
                val pw=if(i==0)w else w/2
                val ph=if(i==0)h else h/2
                val buffer=plane.buffer
                val base=buffer.position()
                require(plane.rowStride>0&&plane.pixelStride>0)
                require(base.toLong()+(ph-1L)*plane.rowStride+(pw-1L)*plane.pixelStride<buffer.limit())
                for(y in 0 until ph) {
                    val row=base+y*plane.rowStride
                    if(plane.pixelStride==1) {
                        val dest=buffer.duplicate();dest.position(row);dest.put(frame,offset+y*pw,pw)
                    } else {
                        for(x in 0 until pw)buffer.put(row+x*plane.pixelStride,frame[offset+y*pw+x])
                    }
                }
                offset+=pw*ph
            }
        } finally {
            // MediaCodec owns the Image; it is invalidated when the input buffer is queued.
        }
    }
    fun serve(input: InputStream,output: OutputStream,width: Int,height: Int,fps: Int,kbps: Int,received: (Long)->Unit) {
        val size=frameBytes(width,height)
        require(fps in 15..60 && kbps in 500..25000)
        val codec=encoder(width,height,fps,kbps)
        PhoneEventLog.add("H.264 hardware encoder started: "+codec.name)
        val previewId=RelayPreview.open()
        try {
            output.write("OK\n".toByteArray(Charsets.US_ASCII));output.flush()
            val source=DataInputStream(input)
            val frame=ByteArray(size)
            val info=MediaCodec.BufferInfo()
            var sps: ByteArray?=null;var pps: ByteArray?=null
            var configured=false
            var encoded=0L;var frames=0;var raw=0L
            var last=System.nanoTime();var lastLog=last
            fun acceptConfig(units: List<ByteArray>) {
                var changed=false
                for(n in units) {
                    if(n.isEmpty())continue
                    when(n[0].toInt() and 31) {
                        7 -> if(sps?.contentEquals(n)!=true){sps=n;changed=true}
                        8 -> if(pps?.contentEquals(n)!=true){pps=n;changed=true}
                    }
                }
                if((changed||!configured)&&sps!=null&&pps!=null) {
                    RelayPreview.offer(previewId,configTag(checkNotNull(sps),checkNotNull(pps)));configured=true
                }
            }
            fun drain(wait: Long=0) {
                var delay=wait
                while(true) {
                    val index=codec.dequeueOutputBuffer(info,delay);delay=0
                    if(index==MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                        val format=codec.outputFormat
                        for(key in listOf("csd-0","csd-1")) {
                            val b=format.getByteBuffer(key)?.duplicate()?:continue
                            val data=ByteArray(b.remaining());b.get(data)
                            if(data.size>=7&&data[0]==1.toByte()&&(data[4].toInt() and 0xfc)==0xfc) {
                                val avc=RelayPreview.configuration(byteArrayOf(0x17,0,0,0,0)+data)
                                acceptConfig(nalUnits(avc.sps)+nalUnits(avc.pps))
                            } else acceptConfig(nalUnits(data))
                        }
                        continue
                    }
                    if(index<0)return
                    try {
                        if(info.size<=0)continue
                        val b=checkNotNull(codec.getOutputBuffer(index)).duplicate()
                        b.position(info.offset);b.limit(info.offset+info.size)
                        val data=ByteArray(info.size);b.get(data)
                        val units=nalUnits(data);acceptConfig(units)
                        if(info.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG==0) {
                            val media=units.filter { (it[0].toInt() and 31) !in 7..8 }
                            if(configured&&media.isNotEmpty()) {
                                val key=info.flags and MediaCodec.BUFFER_FLAG_KEY_FRAME!=0
                                RelayPreview.offer(previewId,videoTag(media,info.presentationTimeUs/1000,key))
                            }
                            encoded+=info.size;frames++
                        }
                    } finally { codec.releaseOutputBuffer(index,false) }
                }
            }
            var sequence=0L
            while(true) {
                source.readFully(frame)
                if(sequence==0L)PhoneEventLog.add("First complete raw I420 frame received")
                raw+=size;received(size.toLong())
                val deadline=System.nanoTime()+2_000_000_000L
                var index=codec.dequeueInputBuffer(0)
                while(index<0) {
                    drain(1000)
                    check(System.nanoTime()<deadline) { "Hardware encoder stalled" }
                    index=codec.dequeueInputBuffer(1000)
                }
                fill(codec,index,frame,width,height)
                codec.queueInputBuffer(index,0,size,sequence++*1_000_000L/fps,0)
                drain()
                val now=System.nanoTime()
                if(now-last>=1_000_000_000L) {
                    val ms=(now-last)/1_000_000
                    val report="R ${raw*8/ms} ${encoded*8/ms} ${frames*1000L/ms}\n"
                    output.write(report.toByteArray(Charsets.US_ASCII));output.flush()
                    if(now-lastLog>=5_000_000_000L) {
                        PhoneEventLog.add("H.264: "+frames*1000L/ms+" FPS · raw "+raw*8/ms+" kbps · encoded "+encoded*8/ms+" kbps");lastLog=now
                    }
                    raw=0;encoded=0;frames=0;last=now
                }
            }
        } finally {
            RelayPreview.close(previewId)
            runCatching { codec.stop() };runCatching { codec.release() }
            PhoneEventLog.add("H.264 encoder released")
        }
    }
}
