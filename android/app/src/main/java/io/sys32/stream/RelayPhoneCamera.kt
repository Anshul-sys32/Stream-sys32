package io.sys32.stream

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.ImageFormat
import android.hardware.camera2.*
import android.media.ImageReader
import android.os.Handler
import android.os.HandlerThread
import android.os.SystemClock
import android.view.Surface
import java.io.*
import kotlin.math.abs

/** Camera is activated only by the visible phone UI. The relay can read, never start it. */
internal object RelayPhoneCamera {
    data class Frame(val jpeg:ByteArray,val capturedNs:Long,val rotation:Int,val serial:Long,val mirrored:Boolean=false)
    private val lock=Any()
    private val handler by lazy { Handler(HandlerThread("Relay phone camera").apply{start()}.looper) }
    private var generation=0L
    private var serial=0L
    private var device:CameraDevice?=null
    private var session:CameraCaptureSession?=null
    private var reader:ImageReader?=null
    private var latest:Frame?=null
    private var lastPublish=0L
    private var manualRotation=0
    private var mirror=false
    fun mirrored():Boolean=synchronized(lock){mirror}
    fun toggleMirror(){synchronized(lock){mirror=!mirror;latest=latest?.copy(mirrored=mirror,serial=++serial)}}
    fun rotationOffset():Int=synchronized(lock){manualRotation}
    fun rotate(delta:Int){require(delta==90||delta==-90);synchronized(lock){manualRotation=(manualRotation+delta+360)%360;latest=latest?.let{it.copy(rotation=(it.rotation+delta+360)%360,serial=++serial)}}}
    @Volatile var enabled=false
        private set
    @Volatile var status="Phone camera off"
        private set

    fun frame():Frame?=synchronized(lock){
        latest?.takeIf{enabled && SystemClock.elapsedRealtimeNanos()-it.capturedNs in 0..250_000_000L}
    }

    fun stop()=synchronized(lock){
        generation++;enabled=false;latest=null;lastPublish=0
        runCatching{session?.close()};session=null
        runCatching{device?.close()};device=null
        runCatching{reader?.close()};reader=null
        status="Phone camera off"
    }
    private fun fail(epoch:Long,message:String)=synchronized(lock){
        if(generation==epoch){stop();status=message;PhoneEventLog.add(message)}
    }

    @SuppressLint("MissingPermission")
    fun start(context:Context,front:Boolean,displayRotation:Int){
        synchronized(lock){
            stop()
            if(RelayService.pairing().isBlank()){status="Start the relay before enabling camera";return}
            val epoch=generation
            try{
                val manager=context.getSystemService(Context.CAMERA_SERVICE) as CameraManager
                val facing=if(front)CameraCharacteristics.LENS_FACING_FRONT else CameraCharacteristics.LENS_FACING_BACK
                val id=manager.cameraIdList.firstOrNull{manager.getCameraCharacteristics(it).get(CameraCharacteristics.LENS_FACING)==facing}
                    ?:throw IOException("Lens unavailable")
                val caps=manager.getCameraCharacteristics(id)
                val map=caps.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP)?:throw IOException()
                val size=map.getOutputSizes(ImageFormat.JPEG).filter{it.width in 160..1280&&it.height in 120..720}
                    .minByOrNull{abs(it.width-640)+abs(it.height-480)}?:throw IOException("No bounded JPEG mode")
                val sensor=caps.get(CameraCharacteristics.SENSOR_ORIENTATION)?:0
                val degrees=when(displayRotation){Surface.ROTATION_90->90;Surface.ROTATION_180->180;Surface.ROTATION_270->270;else->0}
                val rotation=(sensor+(if(front)degrees else -degrees)+360)%360
                val realtime=caps.get(CameraCharacteristics.SENSOR_INFO_TIMESTAMP_SOURCE)==CameraCharacteristics.SENSOR_INFO_TIMESTAMP_SOURCE_REALTIME
                val images=ImageReader.newInstance(size.width,size.height,ImageFormat.JPEG,2)
                reader=images;enabled=true;status="Opening phone camera"
                images.setOnImageAvailableListener({ source->
                    runCatching{
                        source.acquireLatestImage()?.use{ image->
                            val now=SystemClock.elapsedRealtimeNanos()
                            synchronized(lock){
                                if(!enabled||generation!=epoch||now-lastPublish<66_000_000L)return@synchronized
                                val buffer=image.planes[0].buffer
                                if(buffer.remaining() !in 4..512*1024)return@synchronized
                                val capture=if(realtime&&image.timestamp in (now-250_000_000L)..now)image.timestamp else if(realtime)return@synchronized else now
                                val jpeg=ByteArray(buffer.remaining());buffer.get(jpeg)
                                latest=Frame(jpeg,capture,(rotation+manualRotation)%360,++serial,mirror);lastPublish=now
                                status="Phone camera ready · "+size.width+"×"+size.height
                            }
                        }
                    }
                },handler)
                manager.openCamera(id,object:CameraDevice.StateCallback(){
                    override fun onOpened(camera:CameraDevice):Unit=synchronized(lock){
                        if(!enabled||generation!=epoch){camera.close();return@synchronized}
                        device=camera
                        try{
                            camera.createCaptureSession(listOf(images.surface),object:CameraCaptureSession.StateCallback(){
                                override fun onConfigured(value:CameraCaptureSession):Unit=synchronized(lock){
                                    if(!enabled||generation!=epoch){value.close();return@synchronized}
                                    session=value
                                    try{
                                        val request=camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW).apply{
                                            addTarget(images.surface)
                                            set(CaptureRequest.JPEG_QUALITY,75.toByte())
                                            set(CaptureRequest.JPEG_ORIENTATION,0)
                                            set(CaptureRequest.CONTROL_AE_MODE,CaptureRequest.CONTROL_AE_MODE_ON)
                                        }.build()
                                        value.setRepeatingRequest(request,null,handler)
                                        Unit
                                    }catch(e:Exception){fail(epoch,"Phone camera capture failed: "+e.javaClass.simpleName)}
                                }
                                override fun onConfigureFailed(value:CameraCaptureSession){value.close();fail(epoch,"Phone camera configuration unavailable")}
                            },handler)
                        }catch(e:Exception){fail(epoch,"Phone camera session failed: "+e.javaClass.simpleName)}
                    }
                    override fun onDisconnected(camera:CameraDevice){camera.close();fail(epoch,"Phone camera disconnected")}
                    override fun onError(camera:CameraDevice,error:Int){camera.close();fail(epoch,"Phone camera error "+error)}
                },handler)
            }catch(e:Exception){fail(epoch,"Phone camera unavailable: "+e.javaClass.simpleName)}
        }
    }

    // One outstanding pull at a time, no frame queue. Existing pinned TLS + token
    // authenticate the receiver. -1 means disabled; zero means no new fresh image.
    fun serve(input:InputStream,output:OutputStream){
        val source=DataInputStream(input);val sink=DataOutputStream(output)
        sink.write("OK\n".toByteArray(Charsets.US_ASCII));sink.flush()
        var sent=0L
        while(true){
            if(source.readUnsignedByte()!=1)throw IOException("Invalid camera request")
            if(!enabled){sink.writeInt(-1);sink.flush();continue}
            val value=frame()
            val age=value?.let{(SystemClock.elapsedRealtimeNanos()-it.capturedNs)/1_000_000}?:Long.MAX_VALUE
            if(value==null||value.serial==sent||age !in 0L..250L){sink.writeInt(0);sink.flush();continue}
            sink.writeInt(value.jpeg.size);sink.writeInt(age.toInt());sink.writeInt(value.rotation+if(value.mirrored)360 else 0);sink.write(value.jpeg);sink.flush()
            sent=value.serial
        }
    }
}
