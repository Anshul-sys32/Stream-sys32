package io.sys32.stream

import ai.onnxruntime.OnnxTensor
import ai.onnxruntime.OrtEnvironment
import ai.onnxruntime.OrtSession
import ai.onnxruntime.TensorInfo
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import java.io.*
import java.nio.FloatBuffer
import java.security.MessageDigest
import kotlin.math.roundToInt

/** One request/response at a time. No frame persistence or outbound network calls. */
internal object CameraAi {
    const val WIDTH = 640
    const val HEIGHT = 360
    const val SIZE = 192
    const val MAX_FRAME = 256 * 1024
    const val MAX_MODEL = 8_000_000
    const val HASH = "552d8a984054e59b5d773d24b9b12022b22046ceb2bbc4c9aaeaceb36a9ddf24"

    fun packet(input: DataInputStream, minimum: Int, maximum: Int): ByteArray {
        val n = input.readInt()
        require(n in minimum..maximum) { "Invalid AI packet length" }
        return ByteArray(n).also { input.readFully(it) }
    }
    fun verifyModel(model: ByteArray) {
        require(model.size in 1_000_000..MAX_MODEL)
        val hash = MessageDigest.getInstance("SHA-256").digest(model)
            .joinToString("") { "%02x".format(it.toInt() and 255) }
        require(hash == HASH) { "Unrecognized model" }
    }

    fun serve(input: InputStream, output: OutputStream, effect: String, strength: Int, ready: () -> Unit) {
        require(effect == "blur" || effect == "remove")
        require(strength in 1..5)
        val source = DataInputStream(BufferedInputStream(input, 65536))
        val sink = DataOutputStream(BufferedOutputStream(output, 65536))
        val model = packet(source, 1_000_000, MAX_MODEL)
        verifyModel(model)
        val env = OrtEnvironment.getEnvironment()
        OrtSession.SessionOptions().use { options ->
            options.setIntraOpNumThreads(2)
            options.setInterOpNumThreads(1)
            env.createSession(model, options).use { session ->
                val entry = session.inputInfo.entries.single()
                require((entry.value.info as TensorInfo).shape.contentEquals(longArrayOf(1,3,SIZE.toLong(),SIZE.toLong())))
                val processor = Processor(env, session, entry.key, effect, strength)
                // Actual inference validates the model before acknowledging readiness.
                processor.mask(IntArray(WIDTH*HEIGHT))
                sink.write("OK\n".toByteArray(Charsets.US_ASCII)); sink.flush()
                ready()
                while (true) {
                    val jpeg = packet(source, 4, MAX_FRAME)
                    val processed = processor.process(jpeg)
                    require(processed.size in 4..MAX_FRAME)
                    sink.writeInt(processed.size)
                    sink.write(processed)
                    sink.flush()
                }
            }
        }
    }

    private class Processor(
        val env: OrtEnvironment, val session: OrtSession, val name: String,
        val effect: String, val radius: Int
    ) {
        private val n = SIZE*SIZE
        private val features = FloatArray(3*n)
        private val alpha = FloatArray(n)
        private val pixels = IntArray(WIDTH*HEIGHT)
        private val bw = WIDTH/8
        private val bh = HEIGHT/8
        private val blur = FloatArray(bw*bh*3)
        private val temp = FloatArray(blur.size)

        fun mask(rgb: IntArray) {
            for (y in 0 until SIZE) for (x in 0 until SIZE) {
                val p=rgb[(y*HEIGHT/SIZE)*WIDTH+x*WIDTH/SIZE]
                val i=y*SIZE+x
                features[i]=((p ushr 16) and 255)/127.5f-1f
                features[n+i]=((p ushr 8) and 255)/127.5f-1f
                features[2*n+i]=(p and 255)/127.5f-1f
            }
            OnnxTensor.createTensor(env,FloatBuffer.wrap(features),longArrayOf(1,3,SIZE.toLong(),SIZE.toLong())).use { tensor ->
                session.run(mapOf(name to tensor)).use { result ->
                    require(result.size()==1)
                    val output=result[0] as OnnxTensor
                    require((output.info as TensorInfo).shape.contentEquals(longArrayOf(1,2,SIZE.toLong(),SIZE.toLong())))
                    val values=output.floatBuffer
                    require(values.remaining()==2*n)
                    for (i in 0 until n) alpha[i]=if(values.get(n+i)>values.get(i))1f else 0f
                }
            }
        }
        private fun sample(a:FloatArray,w:Int,h:Int,channels:Int,c:Int,xx:Float,yy:Float):Float {
            val x=xx.coerceIn(0f,(w-1).toFloat());val y=yy.coerceIn(0f,(h-1).toFloat())
            val x0=x.toInt();val y0=y.toInt();val x1=(x0+1).coerceAtMost(w-1);val y1=(y0+1).coerceAtMost(h-1)
            val top=a[(y0*w+x0)*channels+c]*(1-x+x0)+a[(y0*w+x1)*channels+c]*(x-x0)
            val bottom=a[(y1*w+x0)*channels+c]*(1-x+x0)+a[(y1*w+x1)*channels+c]*(x-x0)
            return top*(1-y+y0)+bottom*(y-y0)
        }
        private fun buildBlur() {
            for(y in 0 until bh)for(x in 0 until bw)for(c in 0..2){
                var sum=0
                for(dy in 0..7)for(dx in 0..7)sum+=(pixels[(y*8+dy)*WIDTH+x*8+dx] ushr (16-c*8)) and 255
                blur[(y*bw+x)*3+c]=sum/64f
            }
            repeat(3){
                for(y in 0 until bh)for(x in 0 until bw)for(c in 0..2){
                    var sum=0f
                    for(d in -radius..radius)sum+=blur[(y*bw+(x+d).coerceIn(0,bw-1))*3+c]
                    temp[(y*bw+x)*3+c]=sum/(2*radius+1)
                }
                for(y in 0 until bh)for(x in 0 until bw)for(c in 0..2){
                    var sum=0f
                    for(d in -radius..radius)sum+=temp[((y+d).coerceIn(0,bh-1)*bw+x)*3+c]
                    blur[(y*bw+x)*3+c]=sum/(2*radius+1)
                }
            }
        }
        fun process(jpeg:ByteArray):ByteArray {
            val bounds=BitmapFactory.Options().apply { inJustDecodeBounds=true }
            BitmapFactory.decodeByteArray(jpeg,0,jpeg.size,bounds)
            require(bounds.outWidth==WIDTH && bounds.outHeight==HEIGHT && bounds.outMimeType=="image/jpeg")
            val bitmap=BitmapFactory.decodeByteArray(jpeg,0,jpeg.size,BitmapFactory.Options().apply { inPreferredConfig=Bitmap.Config.ARGB_8888 })
                ?: throw IOException("Invalid camera image")
            try { bitmap.getPixels(pixels,0,WIDTH,0,0,WIDTH,HEIGHT) } finally { bitmap.recycle() }
            mask(pixels)
            if(effect=="blur")buildBlur()
            for(y in 0 until HEIGHT)for(x in 0 until WIDTH){
                val a=sample(alpha,SIZE,SIZE,1,0,(x+.5f)*SIZE/WIDTH-.5f,(y+.5f)*SIZE/HEIGHT-.5f)
                val i=y*WIDTH+x
                val original=pixels[i]
                var color=0xff000000.toInt()
                for(c in 0..2){
                    val foreground=(original ushr (16-c*8)) and 255
                    val background=if(effect=="blur")sample(blur,bw,bh,3,c,(x+.5f)/8-.5f,(y+.5f)/8-.5f)
                        else when(c){0->13f;1->20f;else->30f}
                    color=color or ((background+(foreground-background)*a).roundToInt().coerceIn(0,255) shl (16-c*8))
                }
                pixels[i]=color
            }
            val result=Bitmap.createBitmap(pixels,WIDTH,HEIGHT,Bitmap.Config.ARGB_8888)
            try {
                val bytes=ByteArrayOutputStream()
                check(result.compress(Bitmap.CompressFormat.JPEG,80,bytes))
                return bytes.toByteArray()
            } finally {result.recycle()}
        }
    }
}
