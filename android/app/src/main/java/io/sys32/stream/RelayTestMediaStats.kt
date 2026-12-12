package io.sys32.stream

/** Numeric receipt telemetry for discard sessions, independent of preview and playback. */
internal object RelayTestMediaStats {
    private val lock=Any()
    private val samples=LinkedHashMap<Any,String>()
    fun open(id:Any)=synchronized(lock){samples[id]="Waiting for encoded media"}
    fun close(id:Any)=synchronized(lock){samples.remove(id)}
    fun sample(id:Any,kbps:Long,video:Long,audio:Long,keyframes:Long,elapsedMs:Long){
        val elapsed=elapsedMs.coerceAtLeast(1)
        synchronized(lock){
            if(samples.containsKey(id))samples[id]=
                "Received: "+kbps+" kbps · "+String.format(java.util.Locale.ROOT,"%.1f",video*1000.0/elapsed)+" video frames/s · "+
                String.format(java.util.Locale.ROOT,"%.1f",audio*1000.0/elapsed)+" AAC packets/s · "+keyframes+" keyframes"
        }
    }
    fun selected():String{
        val id=RelayPreview.selectedSource()
        return synchronized(lock){samples[id]?:"Waiting for local test feed"}
    }
}
