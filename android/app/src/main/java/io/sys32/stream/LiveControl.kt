package io.sys32.stream

import org.json.JSONObject
import java.io.*
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.atomic.AtomicBoolean

/** Ephemeral paired studio state. No keys, tokens, or chat content are persisted. */
internal object LiveControl {
    private val commands=ArrayBlockingQueue<JSONObject>(16)
    private val lock=Any()
    @Volatile var snapshot:JSONObject?=null
        private set
    @Volatile var connected=false
        private set

    fun send(action:String,enabled:Boolean=false,account:String?=null,text:String?=null,index:Int?=null,kbps:Int?=null):Boolean {
        if(action !in setOf("preview","break","camera","ending","custom","mic-mute","ptt-arm","native-rate","stop-test","chat-open","chat-close","chat-send"))return false
        if(account!=null&&account.length>256)return false
        if(text!=null&&(text.isBlank()||text.length>200||text.any{it.isISOControl()}))return false
        val cmd=JSONObject().put("action",action).put("enabled",enabled)
        if(account!=null)cmd.put("account",account)
        if(text!=null)cmd.put("text",text)
        if(index!=null)cmd.put("index",index)
        if(kbps!=null)cmd.put("kbps",kbps)
        synchronized(lock){return connected&&commands.offer(cmd)}
    }
    fun clear()=synchronized(lock){connected=false;snapshot=null;commands.clear()}
    fun serve(input:InputStream,output:OutputStream) {
        val source=DataInputStream(BufferedInputStream(input,65536))
        val sink=DataOutputStream(BufferedOutputStream(output,65536))
        synchronized(lock){commands.clear();snapshot=null;connected=true}
        try {
            sink.write("OK\n".toByteArray(Charsets.US_ASCII));sink.flush()
            while(true) {
                val size=source.readInt()
                require(size in 1..2*1024*1024)
                val bytes=ByteArray(size);source.readFully(bytes)
                val state=JSONObject(String(bytes,Charsets.UTF_8))
                require(state.optJSONArray("accounts")?.length()?.let{it<=17}==true)
                require(state.optJSONArray("chats")?.length()?.let{it<=32}==true)
                require((state.optJSONArray("scenes")?.length()?:0)<=4)
                require((state.optJSONArray("rates")?.length()?:0)<=16)
                val cmd=synchronized(lock) {
                    if(!connected)throw EOFException()
                    snapshot=state
                    commands.poll()?:JSONObject().put("action","none")
                }
                val reply=cmd.toString().toByteArray(Charsets.UTF_8)
                require(reply.size<=8192)
                sink.writeInt(reply.size);sink.write(reply);sink.flush()
            }
        } finally {clear()}
    }
}
