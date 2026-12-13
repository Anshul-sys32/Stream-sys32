package io.sys32.stream

import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import android.media.MediaCodec
import android.media.MediaFormat
import java.nio.ByteBuffer
import java.util.ArrayDeque

/** Local stress-test AAC tap. No microphone capture, uplink or recording.
 * Codec and AudioTrack work never runs on the relay's receive thread. */
internal object RelayTestAudio {
    private data class Packet(val data:ByteArray,val pts:Long,val generation:Long)
    private data class State(val enabled:Boolean,val config:ByteArray?,val generation:Long)
    private val lock=Any()
    private val configs=LinkedHashMap<Any,ByteArray?>()
    private val queue=ArrayDeque<Packet>()
    private var bytes=0
    private var selected:Any?=null
    private var enabled=false
    private var generation=0L
    @Volatile var status="Audio monitor paused"
        private set
    private val worker by lazy { Thread(::decode,"Local relay AAC monitor").apply{isDaemon=true;start()} }

    private fun reset(){generation++;queue.clear();bytes=0}
    fun open(id:Any)=synchronized(lock){configs[id]=null}
    fun close(id:Any)=synchronized(lock){
        configs.remove(id)
        if(selected===id){selected=null;reset();status=if(enabled)"Waiting for selected audio feed" else "Audio monitor paused"}
    }
    fun listen(requested:Boolean){
        val id=if(requested)RelayPreview.selectedSource() else null
        synchronized(lock){
            val valid=id!=null&&configs.containsKey(id)
            val next=if(valid)id else null
            if(enabled!=requested||selected!==next){
                enabled=requested;selected=next;reset()
                status=if(!requested)"Audio monitor paused" else "Waiting for AAC audio"
            }
        }
        if(requested)worker
    }
    fun offer(id:Any,tag:FlvTag){
        if(tag.type!=8||tag.data.size<3||(tag.data[0].toInt() and 0xf0)!=0xa0)return
        synchronized(lock){
            if(!configs.containsKey(id))return
            when(tag.data[1].toInt()){
                0->{
                    if(tag.data.size>66)return
                    val config=tag.data.copyOfRange(2,tag.data.size)
                    if(configs[id]?.contentEquals(config)!=true){
                        configs[id]=config
                        if(selected===id)reset()
                    }
                }
                1->{
                    if(!enabled||selected!==id||configs[id]==null||tag.data.size>65538)return
                    if(queue.size>=32||bytes+tag.data.size-2>512*1024){reset();status="Audio monitor resynchronizing"}
                    val data=tag.data.copyOfRange(2,tag.data.size)
                    queue.addLast(Packet(data,tag.timestamp*1000,generation));bytes+=data.size
                }
            }
        }
    }
    private fun state()=synchronized(lock){State(enabled,configs[selected],generation)}
    private fun take():Packet?=synchronized(lock){queue.pollFirst()?.also{bytes-=it.data.size}}
    private fun report(epoch:Long,message:String)=synchronized(lock){if(generation==epoch)status=message}
    private fun decode(){
        var codec:MediaCodec?=null
        var track:AudioTrack?=null
        var pending:Packet?=null
        var pendingPcm:ByteBuffer?=null
        var primedFrames=0L
        var playing=false
        var underrunBase=0
        var epoch=-1L
        var failed=-1L
        var decoded=0L
        var peak=0
        var channels=2
        var rate=48000
        var last=System.nanoTime()
        fun release(){
            track?.let{t->runCatching{t.pause()};runCatching{t.flush()};runCatching{t.release()}}
            track=null;pendingPcm=null;primedFrames=0;playing=false;underrunBase=0
            codec?.let{c->runCatching{c.stop()};runCatching{c.release()}}
            codec=null;pending=null
        }
        while(true){
            val s=state()
            if(s.generation!=epoch){release();epoch=s.generation;decoded=0;peak=0;last=System.nanoTime()}
            val config=s.config
            if(!s.enabled||config==null||epoch==failed){Thread.sleep(25);continue}
            try{
                if(codec==null){
                    // Native and FFmpeg relay outputs use AAC-LC. The decoder
                    // reports the actual decoded channel count and sample rate.
                    val format=MediaFormat.createAudioFormat("audio/mp4a-latm",48000,2).apply{
                        setByteBuffer("csd-0",ByteBuffer.wrap(config))
                        setInteger(MediaFormat.KEY_MAX_INPUT_SIZE,65536)
                    }
                    val c=MediaCodec.createDecoderByType("audio/mp4a-latm")
                    codec=c;c.configure(format,null,null,0);c.start()
                }
                val c=checkNotNull(codec)
                if(pending==null)pending=take()
                pending?.let{p->
                    if(p.generation!=epoch)pending=null
                    else{
                        val i=c.dequeueInputBuffer(0)
                        if(i>=0){
                            val b=checkNotNull(c.getInputBuffer(i));b.clear();require(b.remaining()>=p.data.size);b.put(p.data)
                            c.queueInputBuffer(i,0,p.data.size,p.pts,0);pending=null
                        }
                    }
                }
                fun drainPcm():Boolean {
                    val pcm=pendingPcm?:return true
                    val t=track?:error("PCM without playback track")
                    if(state().generation!=epoch){pendingPcm=null;return false}
                    val written=t.write(pcm,pcm.remaining(),AudioTrack.WRITE_NON_BLOCKING)
                    if(written<0)error("Audio playback failed")
                    primedFrames+=written/(channels*2)
                    if(!playing&&primedFrames>=rate*80L/1000){t.play();playing=true;underrunBase=t.underrunCount}
                    if(!pcm.hasRemaining()){pendingPcm=null;return true}
                    return false
                }
                val info=MediaCodec.BufferInfo()
                for(attempt in 0 until 8){
                    if(!drainPcm())break
                    when(val index=c.dequeueOutputBuffer(info,0)){
                        MediaCodec.INFO_OUTPUT_FORMAT_CHANGED->{
                            val f=c.outputFormat
                            rate=f.getInteger(MediaFormat.KEY_SAMPLE_RATE);channels=f.getInteger(MediaFormat.KEY_CHANNEL_COUNT)
                            require(rate in 8000..96000&&channels in 1..2)
                            require(!f.containsKey(MediaFormat.KEY_PCM_ENCODING)||f.getInteger(MediaFormat.KEY_PCM_ENCODING)==AudioFormat.ENCODING_PCM_16BIT)
                            track?.let{t->runCatching{t.pause()};runCatching{t.flush()};runCatching{t.release()}};track=null
                            val mask=if(channels==1)AudioFormat.CHANNEL_OUT_MONO else AudioFormat.CHANNEL_OUT_STEREO
                            val min=AudioTrack.getMinBufferSize(rate,mask,AudioFormat.ENCODING_PCM_16BIT);require(min>0)
                            val t=AudioTrack.Builder().setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build())
                                .setAudioFormat(AudioFormat.Builder().setSampleRate(rate).setChannelMask(mask).setEncoding(AudioFormat.ENCODING_PCM_16BIT).build())
                                .setBufferSizeInBytes(maxOf(min,rate*channels*2/5)).setTransferMode(AudioTrack.MODE_STREAM).build()
                            track=t;require(t.state==AudioTrack.STATE_INITIALIZED);pendingPcm=null;primedFrames=0;playing=false;underrunBase=0
                        }
                        else->if(index>=0){
                            try{
                                if(info.size>0&&state().generation==epoch){
                                    val pcm=checkNotNull(c.getOutputBuffer(index));pcm.position(info.offset);pcm.limit(info.offset+info.size)
                                    val samples=pcm.duplicate().order(java.nio.ByteOrder.LITTLE_ENDIAN).asShortBuffer()
                                    while(samples.hasRemaining())peak=maxOf(peak,kotlin.math.abs(samples.get().toInt()))
                                    decoded+=info.size/(channels*2)
                                    require(info.size<=256*1024&&info.size%(channels*2)==0)
                                    // Preserve an unwritten tail until AudioTrack accepts it. Do not dequeue another decoded block meanwhile.
                                    val copy=ByteBuffer.allocateDirect(info.size);copy.put(pcm);copy.flip();pendingPcm=copy
                                }
                            }finally{c.releaseOutputBuffer(index,false)}
                        }
                    }
                }
                val now=System.nanoTime()
                if(now-last>=1_000_000_000L){
                    val frames=decoded*1_000_000_000L/(now-last)
                    val underruns=if(playing)maxOf(0,(track?.underrunCount?:0)-underrunBase) else 0
                    report(epoch,"Received AAC · "+rate+" Hz · "+channels+" ch · "+frames+" PCM frames/s · peak "+(peak*100/32768)+"% · underruns "+underruns+" · "+(if(playing)"playing" else "buffering"))
                    decoded=0;dropped=0;peak=0;last=now
                }
                Thread.sleep(3)
            }catch(e:Exception){
                release();failed=epoch;report(epoch,"Received audio monitor unavailable · relay unaffected")
                PhoneEventLog.add("Local AAC monitor failed: "+e.javaClass.simpleName)
            }
        }
    }
}
