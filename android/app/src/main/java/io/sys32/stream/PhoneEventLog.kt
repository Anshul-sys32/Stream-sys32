package io.sys32.stream

import android.content.Context
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** App-private, bounded diagnostic record. Callers supply only non-sensitive events. */
internal object PhoneEventLog {
    private const val LIMIT=128*1024
    private var file:File?=null
    @Synchronized fun init(context:Context) {
        if(file==null)file=File(context.applicationContext.filesDir,"phone-events.log")
    }
    @Synchronized fun add(event:String) {
        val target=file?:return
        runCatching {
            val line=SimpleDateFormat("yyyy-MM-dd HH:mm:ss.SSS",Locale.US).format(Date())+"  "+event.replace('\n',' ').replace('\r',' ').take(300)+"\n"
            if(target.exists()&&target.length()+line.length*4>LIMIT) {
                val old=target.readText().takeLast(LIMIT/2)
                target.writeText(old.substringAfter('\n',""))
            }
            target.appendText(line)
        }
    }
    @Synchronized fun snapshot():String=runCatching{file?.takeIf{it.exists()}?.readText().orEmpty()}.getOrDefault("")
    @Synchronized fun clear(){runCatching{file?.delete()}}
}
