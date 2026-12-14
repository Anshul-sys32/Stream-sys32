package io.sys32.stream

import android.Manifest
import android.app.Activity
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.WindowInsets
import android.view.WindowManager
import android.widget.*
import java.net.Inet4Address
import java.net.NetworkInterface
import java.util.Collections
import kotlin.math.max

/**
 * Native relay console. The foreground service owns the network session;
 * navigation and activity recreation never start or stop it.
 */
class MainActivity : Activity() {
    private val handler = Handler(Looper.getMainLooper())
    private val bg by lazy { getColor(R.color.studio_canvas) }
    private val surface by lazy { getColor(R.color.studio_surface) }
    private val field by lazy { getColor(R.color.studio_field) }
    private val border by lazy { getColor(R.color.studio_border) }
    private val ink by lazy { getColor(R.color.studio_ink) }
    private val muted by lazy { getColor(R.color.studio_muted) }
    private val accent by lazy { getColor(R.color.studio_accent) }
    private val warning by lazy { getColor(R.color.studio_warning) }
    private val success by lazy { getColor(R.color.studio_success) }
    private val primary by lazy { getColor(R.color.studio_primary) }
    private val onPrimary by lazy { getColor(R.color.studio_on_primary) }
    private lateinit var statusTitle: TextView
    private lateinit var statusDetail: TextView
    private lateinit var connections: TextView
    private lateinit var uploaded: TextView
    private lateinit var pairingDetails: TextView
    private lateinit var pairingToggle: Button
    private lateinit var copyButton: Button
    private lateinit var scanButton: Button
    private lateinit var manualPairingPanel: LinearLayout
    private lateinit var manualPairingButton: Button
    private var manualPairingExpanded = false
    private var transferSocket: java.net.Socket? = null
    private lateinit var startButton: Button
    private lateinit var stopButton: Button
    private lateinit var addresses: Spinner
    private lateinit var uplinkCell: Button
    private lateinit var uplinkWifi: Button
    private lateinit var uplinkSummary: TextView
    private var chosenUplink = RelayUplink.CELLULAR
    private fun selectUplink(value: RelayUplink) {
        chosenUplink = value
        getPreferences(MODE_PRIVATE).edit().putString("uplink", value.id).apply()
        updateDashboard()
    }
    private fun renderUplink(locked: Boolean) {
        val choice = if (locked && requestedStartAt == 0L) RelayService.uplink() else chosenUplink
        listOf(uplinkCell to RelayUplink.CELLULAR, uplinkWifi to RelayUplink.WIFI).forEach { (view, mode) ->
            val selected = mode == choice
            if (view.isEnabled != !locked || view.isSelected != selected || view.tag != "uplink-rendered") {
                view.isEnabled = !locked
                view.isSelected = selected
                view.background = ripple(if (selected) primary else field, 12, if (selected) accent else border)
                view.setTextColor(if (!locked || selected) { if (selected) onPrimary else ink } else muted)
                view.compoundDrawableTintList = view.textColors
                view.tag = "uplink-rendered"
            }
        }
        val message = "Publishing uplink: ${choice.label}" + if (locked) " · stop relay to change" else " · tap to change"
        if (uplinkSummary.text.toString() != message) uplinkSummary.text = message
    }
    private lateinit var addressHint: TextView
    private lateinit var manual: EditText
    private lateinit var hosts: EditText
    private lateinit var overview: ScrollView
    private lateinit var settings: ScrollView
    private lateinit var addressSettings: ScrollView
    private lateinit var hostsSettings: ScrollView
    private lateinit var aboutSettings: ScrollView
    private lateinit var connectionPage: ScrollView
    private lateinit var pairingPage: ScrollView
    private lateinit var manualPairingPage: ScrollView
    private lateinit var previewPage: ScrollView
    private lateinit var commentsPage: LinearLayout
    private lateinit var logPage: ScrollView
    private lateinit var phoneLogText: TextView
    private lateinit var liveImage: android.view.SurfaceView
    private lateinit var previewStatus: TextView
    private var previewRequested = false
    private lateinit var previewButton: Button
    private lateinit var breakButton: Button
    private lateinit var cameraButton: Button
    private lateinit var endingButton: Button
    private lateinit var customSceneButton: Button
    private lateinit var testMicButton: Button
    private lateinit var testRateButton: Button
    private lateinit var stopTestButton: Button
    private lateinit var testFeedButton: Button
    private lateinit var testAudioButton: Button
    private lateinit var testAudioStatus: TextView
    private var testAudioRequested=false
    private lateinit var liveStatus: TextView
    private lateinit var recoveryHealth: TextView
    private lateinit var chatSelector: Spinner
    private lateinit var chatStatus: TextView
    private lateinit var chatMessages: TextView
    private lateinit var chatScroll: ScrollView
    private lateinit var chatInput: EditText
    private lateinit var chatSend: Button
    private var chatIds=emptyList<String>()
    private var chatLabels=emptyList<String>()
    private var openedChat: String?=null
    private var liveForeground=false
    private var phoneCameraFront=true
    private var phoneCameraShown=0L
    private lateinit var phoneCameraToggle:Button
    private lateinit var phoneCameraLens:Button
    private lateinit var phoneCameraRotate:Button
    private lateinit var phoneCameraRotateLeft:Button
    private lateinit var phoneCameraMirror:Button
    private lateinit var phoneCameraStatus:TextView
    private lateinit var phoneCameraImage:ImageView
    private lateinit var overviewTab: Button
    private lateinit var settingsTab: Button
    private var selectedPage = 0
    private var revealPairing = false
    private var requestedStartAt = 0L
    private var localIps = emptyList<String>()
    private val defaultHosts = "a.rtmp.youtube.com a.rtmps.youtube.com b.rtmp.youtube.com b.rtmps.youtube.com live.twitch.tv ingest.global-contribute.live-video.net stream.kick.com"

    private val refresh = object : Runnable {
        override fun run() {
            updateDashboard()
            handler.postDelayed(this, 500)
        }
    }

    private fun dp(n: Int): Int = (n * resources.displayMetrics.density + .5f).toInt()
    private fun shape(color: Int, radius: Int = 16, stroke: Int? = null) =
        GradientDrawable().apply {
            setColor(color)
            cornerRadius = dp(radius).toFloat()
            stroke?.let { setStroke(dp(1), it) }
        }
    private fun ripple(color: Int, radius: Int = 12, stroke: Int? = null) =
        RippleDrawable(ColorStateList.valueOf(0x26B79AFF), shape(color, radius, stroke), shape(Color.WHITE, radius))
    private fun vertical() = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
    private fun horizontal() = LinearLayout(this).apply {
        orientation = LinearLayout.HORIZONTAL
        gravity = Gravity.CENTER_VERTICAL
    }
    private fun LinearLayout.block(view: View, top: Int = 0) {
        addView(view, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(top) })
    }
    private fun LinearLayout.weighted(view: View, left: Int = 0) {
        addView(view, LinearLayout.LayoutParams(0, -2, 1f).apply { leftMargin = dp(left) })
    }
    private fun text(value: String, size: Float = 14f, color: Int = ink, bold: Boolean = false) =
        TextView(this).apply {
            text = value
            textSize = size
            setTextColor(color)
            if (bold) typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
            setLineSpacing(dp(2).toFloat(), 1f)
        }
    private fun heading(value: String) = text(value, 17f, ink, true)
    private fun caption(value: String) = text(value, 13f, muted)
    private fun card() = vertical().apply {
        background = shape(surface, 16, border)
        setPadding(dp(18), dp(18), dp(18), dp(18))
    }
    private fun iconFor(value: String): Int = when {
        value.startsWith("‹ Back") -> R.drawable.studio_ic_back
        value == "Overview" -> R.drawable.studio_ic_home
        value == "Settings" -> R.drawable.studio_ic_settings
        value.startsWith("Refresh") || value.startsWith("Check for updates") -> R.drawable.studio_ic_refresh
        value.startsWith("Show details") || value.startsWith("Hide details") || value.contains("preview", true) -> R.drawable.studio_ic_eye
        value.startsWith("Copy") -> R.drawable.studio_ic_copy
        value.contains("QR") -> R.drawable.studio_ic_qr
        value == "Cellular" -> R.drawable.studio_ic_phone
        value == "Wi-Fi" || value.startsWith("Change publishing uplink") -> R.drawable.studio_ic_network
        value.startsWith("Phone connection") -> R.drawable.studio_ic_phone
        value.startsWith("Pair") || value.startsWith("Manual pairing") -> R.drawable.studio_ic_link
        value.startsWith("Continue") -> R.drawable.studio_ic_arrow
        value.contains("comments", true) -> R.drawable.studio_ic_chat
        value.startsWith("Manual address") -> R.drawable.studio_ic_network
        value.startsWith("Allowed publishing") -> R.drawable.studio_ic_shield
        value.startsWith("About") -> R.drawable.studio_ic_info
        value.startsWith("Developer") -> R.drawable.studio_ic_external
        value.startsWith("Buy me") -> R.drawable.studio_ic_heart
        value.contains("camera", true) || value.startsWith("Return to desktop") -> R.drawable.studio_ic_camera
        value.startsWith("Show break") -> R.drawable.studio_ic_pause
        value.startsWith("Resume") || value.startsWith("Start relay") -> R.drawable.studio_ic_play
        value.startsWith("Stop relay") -> R.drawable.studio_ic_stop
        value == "Send" -> R.drawable.studio_ic_send
        else -> 0
    }
    private fun updateButtonIcon(button: Button, value: String) {
        val icon = iconFor(value)
        button.setCompoundDrawablesRelativeWithIntrinsicBounds(icon, 0, 0, 0)
        button.compoundDrawablePadding = dp(8)
        button.compoundDrawableTintList = button.textColors
    }
    private fun button(value: String, primary: Boolean = false, action: () -> Unit) = Button(this).apply {
        text = value
        isAllCaps = false
        textSize = 14f
        typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        setTextColor(ColorStateList(
            arrayOf(intArrayOf(-android.R.attr.state_enabled), intArrayOf()),
            intArrayOf(muted, if (primary) onPrimary else ink)
        ))
        minHeight = dp(48)
        minimumHeight = dp(48)
        minWidth = 0
        minimumWidth = 0
        setPadding(dp(12), dp(10), dp(12), dp(10))
        backgroundTintList = null
        stateListAnimator = null
        background = RippleDrawable(
            ColorStateList.valueOf(0x26B79AFF),
            android.graphics.drawable.StateListDrawable().apply {
                addState(intArrayOf(-android.R.attr.state_enabled), shape(field, 12, border))
                addState(intArrayOf(), shape(if (primary) this@MainActivity.primary else field, 12, if (primary) null else border))
            },
            shape(Color.WHITE, 12)
        )
        updateButtonIcon(this, value)
        setOnClickListener { action() }
    }
    private fun navigationCard(value: String, action: () -> Unit) = button(value, action = action).apply {
        gravity = Gravity.CENTER_VERTICAL or Gravity.START
        setPadding(dp(16), dp(12), dp(16), dp(12))
        minimumHeight = dp(54)
        background = ripple(surface, 12, border)
    }
    private fun input(hintText: String, multi: Boolean = false) = EditText(this).apply {
        hint = hintText
        textSize = 15f
        setTextColor(ink)
        setHintTextColor(muted)
        background = shape(field, 12, border)
        setPadding(dp(14), dp(12), dp(14), dp(12))
        minHeight = dp(50)
        if (multi) {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
            minLines = 3
            gravity = Gravity.TOP or Gravity.START
        } else {
            setSingleLine(true)
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
        }
        importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
    }
    private fun scroll(content: LinearLayout) = ScrollView(this).apply {
        isFillViewport = true
        clipToPadding = false
        isVerticalScrollBarEnabled = false
        addView(content, ViewGroup.LayoutParams(-1, -2))
    }
    private fun page() = vertical().apply {
        setPadding(dp(20), dp(12), dp(20), dp(20))
        isFocusableInTouchMode = true
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        PhoneEventLog.init(this)
        chosenUplink = RelayUplink.parse(getPreferences(MODE_PRIVATE).getString("uplink", null)) ?: RelayUplink.CELLULAR
        window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        window.statusBarColor = bg
        window.navigationBarColor = bg
        window.decorView.systemUiVisibility = 0
        if (Build.VERSION.SDK_INT >= 30) window.setDecorFitsSystemWindows(false)
        val root = vertical().apply { setBackgroundColor(bg) }
        if (Build.VERSION.SDK_INT >= 30) {
            root.setOnApplyWindowInsetsListener { v, insets ->
                val bars = insets.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout())
                val ime = insets.getInsets(WindowInsets.Type.ime())
                v.setPadding(bars.left, bars.top, bars.right, max(bars.bottom, ime.bottom))
                insets
            }
        }

        val header = vertical().apply { setPadding(dp(20), dp(14), dp(20), dp(8)) }
        val brand = horizontal()
        val mark = ImageView(this).apply {
            setImageResource(R.mipmap.ic_stream_launcher)
            contentDescription = null
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
        }
        brand.addView(mark, LinearLayout.LayoutParams(dp(48), dp(48)))
        val name = vertical().apply {
            block(text("Stream-sys32", 23f, ink, true))
            block(text("NETWORK RELAY", 11f, accent, true), 2)
        }
        brand.addView(name, LinearLayout.LayoutParams(0, -2, 1f).apply { leftMargin = dp(12) })
        header.block(brand)
        val tabs = horizontal().apply {
            background = shape(surface, 14, border)
            setPadding(dp(4), dp(4), dp(4), dp(4))
        }
        overviewTab = button("Overview") { showPage(0) }
        settingsTab = button("Settings") { showPage(1) }
        tabs.weighted(overviewTab)
        tabs.weighted(settingsTab, 4)
        header.block(tabs, 18)
        root.block(header)

        val home = page()
        val statusCard = card()
        statusCard.block(text("NETWORK RELAY", 11f, accent, true))
        statusTitle = text("Stopped", 24f, ink, true).apply { accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE }
        statusCard.block(statusTitle, 8)
        statusDetail = caption("Choose Cellular or Wi-Fi to publish through your phone.")
        statusCard.block(statusDetail, 5)
        val metrics = horizontal()
        fun metric(label: String, value: TextView): LinearLayout = vertical().apply {
            background = shape(field, 12, border)
            setPadding(dp(12), dp(12), dp(12), dp(12))
            block(caption(label))
            block(value, 5)
        }
        connections = text("0", 23f, ink, true)
        uploaded = text("0 MiB", 23f, ink, true)
        metrics.weighted(metric("Connections", connections))
        metrics.weighted(metric("Media transfer", uploaded), 10)
        statusCard.block(metrics, 16)
        uplinkSummary = caption("Publishing uplink: ${chosenUplink.label}")
        statusCard.block(uplinkSummary, 10)
        statusCard.block(navigationCard("Change publishing uplink  ›") { showPage(7) }, 8)
        home.block(statusCard)
        val network = card()
        network.block(heading("01  ·  Phone connection"))
        network.block(caption("Choose the phone’s internet connection for publishing. The PC connection is configured separately."), 6)
        network.block(text("Publishing uplink", 13f, ink, true), 12)
        val uplinkOptions = horizontal()
        uplinkCell = button("Cellular") { selectUplink(RelayUplink.CELLULAR) }
        uplinkWifi = button("Wi-Fi") { selectUplink(RelayUplink.WIFI) }
        uplinkOptions.weighted(uplinkCell)
        uplinkOptions.weighted(uplinkWifi, 8)
        network.block(uplinkOptions, 8)
        network.block(caption("Wi-Fi: connect both devices to a reachable LAN. Cellular: use mobile data. The relay never falls back automatically. Stop the relay before switching."), 8)
        network.block(text("Local IPv4 address", 13f, ink, true), 12)
        addresses = Spinner(this, Spinner.MODE_DROPDOWN).apply {
            background = shape(field, 12, border)
            setPadding(dp(12), 0, dp(12), 0)
            minimumHeight = dp(50)
            setPopupBackgroundDrawable(shape(surface, 12, border))
            contentDescription = "Phone local IPv4 address"
        }
        network.block(addresses, 8)
        addressHint = caption("")
        network.block(addressHint, 6)
        network.block(button("Refresh addresses") { reloadAddresses() }, 6)

        val pairing = card()
        pairing.block(text("02  ·  Pair your PC", 19f, ink, true))
        pairing.block(caption("Open Setup → Pair with phone QR on your PC."), 6)
        pairingDetails = text("Start the relay to generate credentials.", 13f, muted).apply {
            background = shape(field, 12, border)
            setPadding(dp(12), dp(12), dp(12), dp(12))
            typeface = Typeface.MONOSPACE
            // Disable selection to avoid unmarked clipboard copies of secret tokens.
            setTextIsSelectable(false)
            importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
        }
        val pairActions = horizontal()
        pairingToggle = button("Show details") {
            revealPairing = !revealPairing
            updateDashboard()
        }
        copyButton = button("Copy pairing") { copyPairing() }
        pairActions.weighted(pairingToggle)
        pairActions.weighted(copyButton, 8)
        scanButton = button("Scan desktop QR", true) { scanPairing() }
        pairing.block(scanButton, 14)
        manualPairingPanel = vertical().apply {
            block(pairingDetails, 8)
            block(pairActions, 8)
            visibility = View.GONE
        }
        manualPairingButton = navigationCard("Manual pairing  ›") { showPage(9) }
        pairing.block(manualPairingButton, 8)
        manualPairingPage=scroll(page().apply { block(button("‹ Back") { showPage(8) }); block(heading("Manual pairing"),12); block(manualPairingPanel,12) })
        val setupMenu=card()
        setupMenu.block(heading("Setup"))
        setupMenu.block(navigationCard("Phone connection  ›") { showPage(7) },8)
        setupMenu.block(navigationCard("Pair your PC  ›") { showPage(8) },6)
        home.block(setupMenu,14)
        connectionPage=scroll(page().apply {
            block(button("‹ Back") { showPage(0) })
            block(network,12)
            block(button("Continue to pairing  ›") { showPage(8) },12)
        })
        pairingPage=scroll(page().apply {
            block(button("‹ Back") { showPage(7) })
            block(pairing,12)
            block(caption("Only approved publishing hosts are reachable. Cellular data charges may apply when using mobile data."),14)
        })
        val liveMenu=card()
        liveMenu.block(heading("Live studio"))
        liveMenu.block(caption("Monitor your outgoing stream and control scenes from the paired PC."),6)
        recoveryHealth=caption("Recovery telemetry: waiting for desktop")
        liveMenu.block(recoveryHealth,8)
        liveMenu.block(navigationCard("Preview and scene controls  ›") { showPage(2) },10)
        liveMenu.block(navigationCard("Show comments  ›") { showPage(3) },6)
        home.block(liveMenu,14)
        val cameraCard=card()
        cameraCard.block(heading("Phone camera"))
        cameraCard.block(caption("Enable here before preview or streaming. The paired PC receives camera frames only while this app stays visible. No microphone is captured."),6)
        phoneCameraImage=ImageView(this).apply{scaleType=ImageView.ScaleType.FIT_CENTER;visibility=View.GONE;contentDescription="Local phone camera preview"}
        cameraCard.addView(phoneCameraImage,LinearLayout.LayoutParams(-1,dp(180)))
        phoneCameraStatus=caption("Phone camera off");cameraCard.block(phoneCameraStatus,6)
        phoneCameraToggle=button("Enable phone camera"){
            if(RelayPhoneCamera.enabled)RelayPhoneCamera.stop()
            else startPhoneCamera()
            renderPhoneCamera()
        }
        phoneCameraLens=button("Lens: Front"){
            phoneCameraFront=!phoneCameraFront
            if(RelayPhoneCamera.enabled)startPhoneCamera()
            renderPhoneCamera()
        }
        phoneCameraRotate=button("Rotate right"){RelayPhoneCamera.rotate(90);renderPhoneCamera()}
        phoneCameraRotateLeft=button("Rotate left"){RelayPhoneCamera.rotate(-90);renderPhoneCamera()}
        phoneCameraMirror=button("Mirror camera"){RelayPhoneCamera.toggleMirror();renderPhoneCamera()}
        cameraCard.block(phoneCameraToggle,8);cameraCard.block(phoneCameraLens,6);cameraCard.block(phoneCameraRotate,6);cameraCard.block(phoneCameraRotateLeft,6);cameraCard.block(phoneCameraMirror,6)
        home.block(cameraCard,14)
        overview = scroll(home)

        val preferences = page()
        preferences.block(text("Relay settings", 23f, ink, true))
        preferences.block(caption("Configure the connection before starting a relay."), 4)
        val addressCard = card()
        addressCard.block(heading("Manual address"))
        addressCard.block(caption("Optional. Enter the phone's hotspot IPv4 address if it isn't detected automatically."), 6)
        manual = input("192.168.x.x").apply { contentDescription = "Manual phone IPv4 address" }
        addressCard.block(manual, 12)
        addressSettings=scroll(page().apply { block(button("‹ Back") { showPage(1) }); block(addressCard,12) })
        preferences.block(navigationCard("Manual address  ›") { showPage(4) },16)
        val hostsCard = card()
        hostsCard.block(heading("Allowed publishing hosts"))
        hostsCard.block(caption("Exact hostnames only, separated by spaces. This allowlist limits which servers the relay can reach."), 6)
        hosts = input("Publishing hostnames", true).apply {
            setText(defaultHosts)
            contentDescription = "Allowed publishing hostnames"
        }
        hostsCard.block(hosts, 12)
        hostsSettings=scroll(page().apply { block(button("‹ Back") { showPage(1) }); block(hostsCard,12) })
        preferences.block(navigationCard("Allowed publishing hosts  ›") { showPage(5) },8)
        val about = card()
        about.block(heading("About Stream-sys32"))
        about.block(caption("Developed by Anshul Chauhan"), 5)
        about.block(button("Developer · GitHub") { openLink("https://github.com/Anshul-sys32") }, 12)
        about.block(button("Buy me a coffee") { openLink("https://support.anshulchauhan405405.workers.dev/") }, 8)
        about.block(caption("Installed version · v" + BuildConfig.VERSION_NAME), 12)
        about.block(button("Check for updates") { checkForUpdates() }, 8)
        aboutSettings=scroll(page().apply { block(button("‹ Back") { showPage(1) }); block(about,12) })
        preferences.block(navigationCard("About & updates  ›") { showPage(6) },8)
        preferences.block(navigationCard("Phone diagnostic log  ›") { showPage(10) },8)
        settings = scroll(preferences)
        phoneLogText=text("No events recorded",12f,ink,false).apply { setTextIsSelectable(true);typeface=android.graphics.Typeface.MONOSPACE }
        logPage=scroll(page().apply {
            block(button("‹ Back") { showPage(1) })
            block(heading("Phone diagnostic log"),12)
            block(caption("Separate Android record. Stored locally; pairing secrets and media are not recorded."),6)
            block(button("Copy log") {
                val value=PhoneEventLog.snapshot()
                (getSystemService(CLIPBOARD_SERVICE) as ClipboardManager).setPrimaryClip(ClipData.newPlainText("Stream-sys32 Android diagnostics",value))
                Toast.makeText(this@MainActivity,"Phone log copied",Toast.LENGTH_SHORT).show()
            },8)
            block(button("Clear log") {
                android.app.AlertDialog.Builder(this@MainActivity).setTitle("Clear phone log?").setNegativeButton("Cancel",null).setPositiveButton("Clear") { _,_ -> PhoneEventLog.clear();phoneLogText.text="No events recorded" }.show()
            },6)
            block(phoneLogText,12)
        })

        val live=page()
        live.block(button("‹ Back") { showPage(0) })
        live.block(text("Stream preview",23f,ink,true),12)
        liveStatus=caption("Waiting for paired desktop session.")
        live.block(liveStatus,6)
        liveImage=android.view.SurfaceView(this).apply {
            contentDescription="Outgoing stream hardware preview"
            visibility=View.GONE
            holder.addCallback(object : android.view.SurfaceHolder.Callback {
                override fun surfaceCreated(holder: android.view.SurfaceHolder) {
                    if(previewRequested && selectedPage==2 && liveForeground) RelayPreview.show(holder.surface)
                }
                override fun surfaceChanged(holder: android.view.SurfaceHolder, format: Int, width: Int, height: Int) {}
                override fun surfaceDestroyed(holder: android.view.SurfaceHolder) { RelayPreview.show(null) }
            })
        }
        live.addView(liveImage,LinearLayout.LayoutParams(-1,dp(240)).apply{topMargin=dp(12)})
        previewStatus=caption("Preview paused");live.block(previewStatus,6)
        previewButton=button("Show preview") {
            previewRequested=!previewRequested
            if(!previewRequested) RelayPreview.show(null)
            updateLivePages()
        }
        breakButton=button("Show break screen") {
            val current=LiveControl.snapshot
            if(current?.optBoolean("active")==true&&current.optBoolean("canBreak")) {
                val expected=current.optBoolean("breakActive")
                val requested=!expected
                android.app.AlertDialog.Builder(this)
                    .setTitle(if(requested)"Show break screen?" else "Resume previous scene?")
                    .setMessage("This changes the outgoing stream, not just the phone preview.")
                    .setNegativeButton("Cancel",null)
                    .setPositiveButton(if(requested)"Show break" else "Resume"){_,_->
                        val latest=LiveControl.snapshot
                        // A changed scene or disconnected control channel invalidates the confirmation.
                        if(latest?.optBoolean("active")==true&&latest.optBoolean("canBreak")&&latest.optBoolean("breakActive")==expected) {
                            if(LiveControl.send("break",requested))breakButton.isEnabled=false
                        }
                    }.show()
            }
        }
        cameraButton=button("Full-screen camera") {
            val current=LiveControl.snapshot
            if(LiveControl.send("camera",!(current?.optBoolean("cameraActive")?:false)))cameraButton.isEnabled=false
        }
        endingButton=button("Show ending screen") {
            val current=LiveControl.snapshot
            LiveControl.send("ending",!(current?.optBoolean("endingActive")?:false))
        }
        customSceneButton=button("Switch custom scene") {
            val choices=LiveControl.snapshot?.optJSONArray("scenes")
            val labels=mutableListOf("Return to stream layout")
            val indices=mutableListOf(-1)
            if(choices!=null)for(i in 0 until choices.length()){
                val item=choices.optJSONObject(i)?:continue
                labels.add(item.optString("name"));indices.add(item.optInt("index",-2))
            }
            android.app.AlertDialog.Builder(this).setTitle("Switch scene").setItems(labels.toTypedArray()){_,which->
                LiveControl.send("custom",index=indices[which])
            }.show()
        }
        testMicButton=button("Mute microphone") {
            val snap=LiveControl.snapshot
            if(snap?.optBoolean("localTest")==true){
                if(snap.optBoolean("ptt"))LiveControl.send("ptt-arm",false)
                else LiveControl.send("mic-mute",true)
            }
        }
        testRateButton=button("Test native encoder bitrate") {
            val rates=LiveControl.snapshot?.optJSONArray("rates")
            val labels=mutableListOf("All active groups")
            val indices=mutableListOf(-1)
            if(rates!=null)for(i in 0 until rates.length()){
                val item=rates.optJSONObject(i)?:continue
                labels.add(item.optString("label")+" · "+item.optInt("kbps")+" kbps")
                indices.add(item.optInt("index",-2))
            }
            android.app.AlertDialog.Builder(this).setTitle("Test encoder group").setItems(labels.toTypedArray()){_,which->
                val input=EditText(this).apply{inputType=android.text.InputType.TYPE_CLASS_NUMBER;hint="500–25000 kbps"}
                val dialog=android.app.AlertDialog.Builder(this).setTitle("Request bitrate (kbps)").setView(input).setNegativeButton("Cancel",null)
                    .setPositiveButton("Apply"){_,_->val n=input.text.toString().toIntOrNull();if(n!=null&&n in 500..25000)LiveControl.send("native-rate",index=indices[which],kbps=n)}.create()
                dialog.show()
            }.show()
        }
        stopTestButton=button("Stop local stress test") {
            android.app.AlertDialog.Builder(this).setTitle("Stop local stress test?").setNegativeButton("Cancel",null)
                .setPositiveButton("Stop"){_,_->LiveControl.send("stop-test")}.show()
        }
        testFeedButton=button("Switch received feed") { RelayPreview.nextFeed();updateLivePages() }
        testAudioButton=button("Listen to received audio") {
            if(testAudioRequested){testAudioRequested=false;RelayTestAudio.listen(false);updateLivePages()}
            else android.app.AlertDialog.Builder(this).setTitle("Monitor received audio?")
                .setMessage("Use headphones to avoid microphone feedback. Audio is played only on this phone, never published.")
                .setNegativeButton("Cancel",null).setPositiveButton("Listen"){_,_->
                    if(LiveControl.snapshot?.optBoolean("localTest")==true&&selectedPage==2&&liveForeground){testAudioRequested=true;updateLivePages()}
                }.show()
        }
        testAudioStatus=caption("Audio monitor paused")
        live.block(previewButton,10);live.block(breakButton,8);live.block(cameraButton,8)
        live.block(endingButton,8);live.block(customSceneButton,8);live.block(testFeedButton,8)
        live.block(testAudioButton,8);live.block(testAudioStatus,6);live.block(testMicButton,8);live.block(testRateButton,8);live.block(stopTestButton,8)
        live.block(button("Show comments") { showPage(3) },12)
        live.block(caption("Preview is a local monitor, not confirmation that the platform is receiving the stream."),8)
        previewPage=scroll(live)

        commentsPage=page()
        commentsPage.block(button("‹ Back to overview") { showPage(0) })
        commentsPage.block(text("Comments",23f,ink,true),10)
        chatSelector=Spinner(this,Spinner.MODE_DROPDOWN).apply {
            background=shape(field,12,border);minimumHeight=dp(48)
            setPopupBackgroundDrawable(shape(surface,12,border))
            contentDescription="Choose streaming account"
        }
        commentsPage.block(chatSelector,8)
        chatStatus=caption("Waiting for paired desktop accounts.")
        commentsPage.block(chatStatus,8)
        chatMessages=text("",14f,ink).apply { setPadding(dp(12),dp(12),dp(12),dp(12)) }
        chatScroll=ScrollView(this).apply { background=shape(field,12,border);addView(chatMessages,ViewGroup.LayoutParams(-1,-2)) }
        commentsPage.addView(chatScroll,LinearLayout.LayoutParams(-1,0,1f).apply{topMargin=dp(10);bottomMargin=dp(10)})
        chatInput=input("Write a comment").apply { filters=arrayOf(android.text.InputFilter.LengthFilter(200)) }
        chatSend=button("Send",true) {
            val id=chatIds.getOrNull(chatSelector.selectedItemPosition)
            val value=chatInput.text.toString().trim()
            if(id!=null&&LiveControl.send("chat-send",account=id,text=value)) {
                chatInput.text.clear()
                chatStatus.text="Message queued for desktop authorization…"
            }
        }
        val compose=horizontal()
        compose.weighted(chatInput)
        compose.addView(chatSend,LinearLayout.LayoutParams(-2,-2).apply{leftMargin=dp(8)})
        commentsPage.block(compose)
        chatSelector.onItemSelectedListener=object:android.widget.AdapterView.OnItemSelectedListener {
            override fun onItemSelected(parent:AdapterView<*>?,view:View?,position:Int,id:Long){openedChat=null;updateLivePages()}
            override fun onNothingSelected(parent:AdapterView<*>?){openedChat=null}
        }
        val pages = FrameLayout(this)
        pages.addView(overview, FrameLayout.LayoutParams(-1, -1))
        pages.addView(settings, FrameLayout.LayoutParams(-1, -1))
        pages.addView(previewPage,FrameLayout.LayoutParams(-1,-1))
        pages.addView(commentsPage,FrameLayout.LayoutParams(-1,-1))
        listOf(addressSettings,hostsSettings,aboutSettings,connectionPage,pairingPage,manualPairingPage,logPage).forEach { pages.addView(it,FrameLayout.LayoutParams(-1,-1)) }
        root.addView(pages, LinearLayout.LayoutParams(-1, 0, 1f))
        val footer = vertical().apply {
            setPadding(dp(20), dp(12), dp(20), dp(12))
            setBackgroundColor(bg)
        }
        val actions = horizontal()
        startButton = button("Start relay", true) { startRelay() }
        stopButton = button("Stop relay") {
            revealPairing = false
            runCatching { transferSocket?.close() }; transferSocket = null
            requestedStartAt = 0
            stopService(Intent(this, RelayService::class.java))
            updateDashboard()
        }
        actions.weighted(startButton)
        actions.weighted(stopButton, 10)
        footer.block(actions)
        root.block(footer)
        setContentView(root)
        root.requestApplyInsets()
        manual.setText(savedInstanceState?.getString("manual") ?: getPreferences(MODE_PRIVATE).getString("manualAddress","").orEmpty())
        hosts.setText(savedInstanceState?.getString("hosts") ?: getPreferences(MODE_PRIVATE).getString("publishingHosts",defaultHosts) ?: defaultHosts)
        reloadAddresses(savedInstanceState?.getString("selectedAddress") ?: getPreferences(MODE_PRIVATE).getString("selectedAddress",null))
        showPage(savedInstanceState?.getInt("page", 0) ?: 0)
        updateDashboard()
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != android.content.pm.PackageManager.PERMISSION_GRANTED)
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
    }

    private fun showPage(index: Int) {
        if(selectedPage==2&&index!=2){previewRequested=false;RelayPreview.show(null);testAudioRequested=false;RelayTestAudio.listen(false)}
        if(selectedPage==3&&index!=3){LiveControl.send("chat-close");openedChat=null}
        selectedPage=index.coerceIn(0,10)
        revealPairing = false
        manualPairingExpanded = false
        overview.visibility = if (selectedPage == 0) View.VISIBLE else View.GONE
        settings.visibility = if (selectedPage == 1) View.VISIBLE else View.GONE
        previewPage.visibility=if(selectedPage==2)View.VISIBLE else View.GONE
        commentsPage.visibility=if(selectedPage==3)View.VISIBLE else View.GONE
        listOf(addressSettings,hostsSettings,aboutSettings,connectionPage,pairingPage,manualPairingPage,logPage).forEachIndexed { i, view -> view.visibility=if(selectedPage==i+4) View.VISIBLE else View.GONE }
        listOf(overviewTab, settingsTab).forEachIndexed { i, view ->
            val selected = if(i==1) selectedPage==1 || selectedPage in 4..6 || selectedPage==10 else selectedPage==0 || selectedPage in 2..3 || selectedPage in 7..9
            view.isSelected = selected
            view.background = ripple(if (selected) primary else surface, 10)
            view.setTextColor(if (selected) onPrimary else muted)
            updateButtonIcon(view, view.text.toString())
        }
        currentFocus?.clearFocus()
        (getSystemService(INPUT_METHOD_SERVICE) as android.view.inputmethod.InputMethodManager)
            .hideSoftInputFromWindow(overview.windowToken, 0)
        updateDashboard()
    }

    private fun updateLivePages() {
        if(!::previewPage.isInitialized||!::commentsPage.isInitialized)return
        val snap=LiveControl.snapshot
        val active=LiveControl.connected&&snap?.optBoolean("active")==true
        recoveryHealth.text=if(active)snap?.optString("recoveryHealth","Recovery telemetry unavailable").orEmpty() else "Recovery telemetry: waiting for desktop"
        val preview=active&&previewRequested&&liveForeground&&selectedPage==2
        if(!active) previewRequested=false
        val brk=active&&snap?.optBoolean("breakActive")==true
        val cam=active&&snap?.optBoolean("cameraActive")==true
        val localTest=active&&snap?.optBoolean("localTest")==true
        val ending=active&&snap?.optBoolean("endingActive")==true
        val custom=if(active)snap?.optInt("customActive",-1)?:-1 else -1
        liveStatus.text=if(!active)"Waiting for paired desktop session." else (if(localTest)"LOCAL TEST · " else "")+(if(ending)"Ending screen active" else if(brk)"Break screen active" else if(custom>=0)"Custom scene active" else if(cam)"Full-screen camera active" else "Stream layout active")
        endingButton.text=if(ending)"Resume previous scene" else "Show ending screen"
        endingButton.visibility=if(localTest)View.VISIBLE else View.GONE
        endingButton.isEnabled=localTest&&snap?.optBoolean("canEnding")==true
        customSceneButton.visibility=if(localTest)View.VISIBLE else View.GONE
        customSceneButton.isEnabled=localTest&&snap?.optBoolean("canCustom")==true
        for(view in listOf(testFeedButton,testAudioButton,testAudioStatus,testMicButton,testRateButton,stopTestButton))view.visibility=if(localTest)View.VISIBLE else View.GONE
        testFeedButton.isEnabled=localTest&&RelayPreview.feedCount()>1
        testFeedButton.text="Switch received feed · "+RelayPreview.feedLabel()
        if(!localTest||!liveForeground||selectedPage!=2)testAudioRequested=false
        RelayTestAudio.listen(testAudioRequested&&localTest)
        testAudioButton.text=if(testAudioRequested)"Pause received audio" else "Listen to received audio"
        testAudioButton.isEnabled=localTest
        testAudioStatus.text=RelayTestMediaStats.selected()+"\n"+RelayTestAudio.status
        val ptt=snap?.optBoolean("ptt")==true
        testMicButton.text=if(ptt)"Disable PTT (arm locally on PC)" else "Mute microphone (unmute on PC)"
        testMicButton.isEnabled=localTest&&snap?.optBoolean("canMic")==true&&(if(ptt)snap?.optBoolean("pttArmed")==true else snap?.optBoolean("micMuted",true)==false)
        testRateButton.isEnabled=localTest&&snap?.optBoolean("canRate")==true
        stopTestButton.isEnabled=localTest&&snap?.optBoolean("canStop")==true
        previewButton.text=if(preview)"Hide preview" else "Show preview"
        updateButtonIcon(previewButton, previewButton.text.toString())
        previewButton.isEnabled=active
        breakButton.text=if(brk)"Resume previous scene" else "Show break screen"
        updateButtonIcon(breakButton, breakButton.text.toString())
        breakButton.isEnabled=active&&snap?.optBoolean("canBreak")==true
        cameraButton.text=if(cam)"Return to desktop" else "Full-screen camera"
        updateButtonIcon(cameraButton, cameraButton.text.toString())
        cameraButton.isEnabled=active&&snap?.optBoolean("canCamera")==true
        liveImage.visibility=if(preview)View.VISIBLE else View.GONE
        if(preview && liveImage.holder.surface.isValid) RelayPreview.show(liveImage.holder.surface)
        if(!preview) RelayPreview.show(null)
        previewStatus.text=RelayPreview.status
        val accounts=if(active)snap?.optJSONArray("accounts") else null
        val ids=mutableListOf<String>();val labels=mutableListOf<String>()
        if(accounts!=null)for(i in 0 until accounts.length()){
            val account=accounts.optJSONObject(i)?:continue
            ids.add(account.optString("id"));labels.add(account.optString("label"))
        }
        if(ids!=chatIds||labels!=chatLabels){
            val selected=chatIds.getOrNull(chatSelector.selectedItemPosition)
            chatIds=ids;chatLabels=labels;openedChat=null
            val options=labels.ifEmpty{listOf("No connected accounts")}
            chatSelector.adapter=object:ArrayAdapter<String>(this,android.R.layout.simple_spinner_item,options){
                override fun getView(position:Int,convertView:View?,parent:ViewGroup):View=text(getItem(position).orEmpty()+"  ▾",14f,ink).apply{minHeight=dp(48);gravity=Gravity.CENTER_VERTICAL}
                override fun getDropDownView(position:Int,convertView:View?,parent:ViewGroup):View=text(getItem(position).orEmpty(),14f,ink).apply{setPadding(dp(12),dp(12),dp(12),dp(12));setBackgroundColor(surface)}
            }
            val index=ids.indexOf(selected)
            if(index>=0)chatSelector.setSelection(index)
        }
        val id=chatIds.getOrNull(chatSelector.selectedItemPosition)
        if(liveForeground&&selectedPage==3&&active&&id!=null&&openedChat!=id){
            if(LiveControl.send("chat-open",account=id))openedChat=id
        }
        val chats=snap?.optJSONArray("chats")
        var room:org.json.JSONObject?=null
        if(chats!=null&&id!=null)for(i in 0 until chats.length()){
            val candidate=chats.optJSONObject(i)?:continue
            if(candidate.optString("id")==id){room=candidate;break}
        }
        chatStatus.text=if(!active)"Waiting for paired desktop session." else if(id==null)"Connect streaming accounts on your desktop." else listOf(room?.optString("status")?:"Opening chat…",snap?.optString("result").orEmpty()).filter{it.isNotBlank()}.joinToString("\n")
        val lines=room?.optJSONArray("lines")
        val text=if(lines==null)"" else (0 until lines.length()).joinToString("\n\n"){lines.optString(it)}
        if(chatMessages.text.toString()!=text){chatMessages.text=text;chatScroll.post{chatScroll.fullScroll(View.FOCUS_DOWN)}}
        chatSend.isEnabled=active&&room?.optBoolean("canSend")==true
        chatInput.isEnabled=chatSend.isEnabled
        if(!active)openedChat=null
    }

    @Deprecated("Activity result API")
    override fun onBackPressed() {
        when(selectedPage) { in 4..6, 10 -> showPage(1); 9 -> showPage(8); 8 -> showPage(7); 0 -> super.onBackPressed(); else -> showPage(0) }
    }

    private fun reloadAddresses(preferred: String? = addresses.selectedItem?.toString()) {
        localIps = runCatching {
            Collections.list(NetworkInterface.getNetworkInterfaces()).flatMap { nic ->
                if (!nic.isUp || nic.isLoopback) emptyList() else Collections.list(nic.inetAddresses)
                    .filterIsInstance<Inet4Address>().filter { it.isSiteLocalAddress }
                    .mapNotNull { it.hostAddress }
            }.distinct()
        }.getOrDefault(emptyList())
        val values = localIps.ifEmpty { listOf("No local address detected") }
        addresses.adapter = object : ArrayAdapter<String>(this, android.R.layout.simple_spinner_item, values) {
            override fun getView(position: Int, convertView: View?, parent: ViewGroup): View =
                text(getItem(position).orEmpty() + "  ▾", 15f, ink).apply {
                    gravity = Gravity.CENTER_VERTICAL
                    minHeight = dp(48)
                }
            override fun getDropDownView(position: Int, convertView: View?, parent: ViewGroup): View =
                text(getItem(position).orEmpty(), 15f, ink).apply {
                    setPadding(dp(16), dp(12), dp(16), dp(12))
                    minHeight = dp(48)
                    gravity = Gravity.CENTER_VERTICAL
                    setBackgroundColor(surface)
                }
        }
        addresses.isEnabled = localIps.isNotEmpty()
        preferred?.let { localIps.indexOf(it) }?.takeIf { it >= 0 }?.let { addresses.setSelection(it) }
        addressHint.text = if (localIps.isEmpty()) "No address found. Connect Wi-Fi or enable your hotspot, or enter a manual address in Settings."
            else "Select the address your PC can reach. Manual address in Settings takes priority."
    }

    private fun startRelay() {
        if (updater.blocksRelay()) { Toast.makeText(this,"Finish or cancel the update before starting the relay.",Toast.LENGTH_LONG).show(); return }
        val ip = manual.text.toString().trim().ifBlank {
            addresses.selectedItem?.toString()?.takeIf { it in localIps }.orEmpty()
        }
        if (!RelayConfig.privateIpv4(ip)) {
            Toast.makeText(this, "Select a private local IPv4 address or enter it in Settings.", Toast.LENGTH_LONG).show()
            return
        }
        val allowed = RelayConfig.publishingHosts(hosts.text.toString())
        if (allowed == null) {
            showPage(1)
            hosts.error = "Enter valid exact hostnames separated by spaces, without URLs, wildcards or ports."
            return
        }
        try {
            startForegroundService(Intent(this, RelayService::class.java)
                .putExtra("address", ip).putExtra("hosts", allowed.joinToString(" ")).putExtra("uplink", chosenUplink.id))
            requestedStartAt = android.os.SystemClock.elapsedRealtime()
            showPage(0)
        } catch (_: Exception) {
            requestedStartAt = 0
            Toast.makeText(this, "Could not start relay. Check your settings.", Toast.LENGTH_LONG).show()
        }
        updateDashboard()
    }

    private fun startPhoneCamera(){
        if(!liveForeground||RelayService.pairing().isBlank())return
        if(checkSelfPermission(Manifest.permission.CAMERA)!=android.content.pm.PackageManager.PERMISSION_GRANTED){
            requestPermissions(arrayOf(Manifest.permission.CAMERA),43);return
        }
        @Suppress("DEPRECATION")
        val rotation=windowManager.defaultDisplay.rotation
        RelayPhoneCamera.start(this,phoneCameraFront,rotation)
    }
    private fun renderPhoneCamera(){
        if(!::phoneCameraToggle.isInitialized)return
        val enabled=RelayPhoneCamera.enabled
        phoneCameraToggle.text=if(enabled)"Disable phone camera" else "Enable phone camera"
        phoneCameraToggle.isEnabled=enabled||RelayService.pairing().isNotBlank()
        phoneCameraLens.text=if(phoneCameraFront)"Lens: Front" else "Lens: Rear"
        phoneCameraRotate.text="Rotate right · "+RelayPhoneCamera.rotationOffset()+"°"
        phoneCameraMirror.text=if(RelayPhoneCamera.mirrored())"Mirror: on" else "Mirror: off"
        phoneCameraStatus.text=RelayPhoneCamera.status
        val frame=if(liveForeground&&selectedPage==0)RelayPhoneCamera.frame() else null
        if(frame==null){phoneCameraImage.setImageDrawable(null);phoneCameraImage.visibility=View.GONE;phoneCameraShown=0}
        else{
            phoneCameraImage.visibility=View.VISIBLE
            if(phoneCameraShown!=frame.serial){
                val bitmap=android.graphics.BitmapFactory.decodeByteArray(frame.jpeg,0,frame.jpeg.size)
                if(bitmap!=null){val rotated=if(frame.rotation==0)bitmap else android.graphics.Bitmap.createBitmap(bitmap,0,0,bitmap.width,bitmap.height,android.graphics.Matrix().apply{postRotate(frame.rotation.toFloat())},true);if(rotated!==bitmap)bitmap.recycle();phoneCameraImage.setImageBitmap(rotated);phoneCameraImage.scaleX=if(frame.mirrored)-1f else 1f;phoneCameraShown=frame.serial}
            }
        }
    }
    private fun updateDashboard() {
        renderPhoneCamera()
        if(selectedPage==10&&::phoneLogText.isInitialized) {
            val value=PhoneEventLog.snapshot().ifBlank { "No events recorded" }
            if(phoneLogText.text.toString()!=value)phoneLogText.text=value
        }
        val lines = RelayService.snapshot().lines()
        val state = lines.firstOrNull().orEmpty()
        val active = state.startsWith("Starting") || state.startsWith("Listening") ||
            state.startsWith("Ready") || state.startsWith("Waiting")
        if (active) requestedStartAt = 0
        val starting = requestedStartAt != 0L && android.os.SystemClock.elapsedRealtime() - requestedStartAt < 3000
        if (!starting) requestedStartAt = 0
        val ready = state.startsWith("Ready")
        val waiting = state.startsWith("Waiting") || state.contains("waiting for", true)
        val problem = state.contains("failed", true) || state.startsWith("Could not") || state.startsWith("Stopped:")
        val title = when {
            starting || state.startsWith("Starting") -> "Starting relay"
            state.contains("local stress test") -> "Local stress test"
            ready -> "Relay ready"
            waiting -> "Waiting for ${RelayService.uplink().label}"
            active -> "Relay active"
            problem -> "Relay stopped"
            else -> "Relay offline"
        }
        if (statusTitle.text.toString() != title) statusTitle.text = title
        statusTitle.setTextColor(if (ready) success else if (waiting || problem) warning else ink)
        fun updateText(view: TextView, value: String) {
            if (view.text.toString() != value) view.text = value
        }
        updateText(statusDetail, if (state == "Stopped" && !starting) "Start the relay to route streaming traffic through your phone." else listOf(state, lines.getOrNull(3).orEmpty(), lines.getOrNull(4).orEmpty()).filter { it.isNotBlank() }.joinToString("\n"))
        updateText(connections, lines.getOrNull(1)?.substringAfter(": ") ?: "0")
        updateText(uploaded, lines.getOrNull(2)?.let { if(it.startsWith("Discarded:"))it else it.substringAfter(": ") } ?: "0 MiB")
        startButton.isEnabled = !active && !starting && !updater.blocksRelay()
        stopButton.isEnabled = active || starting
        startButton.visibility = if (!active && !starting && selectedPage in listOf(0,7,8)) View.VISIBLE else View.GONE
        stopButton.visibility = if (active || starting) View.VISIBLE else View.GONE
        renderUplink(active || starting)
        manual.isEnabled = !active && !starting
        hosts.isEnabled = !active && !starting
        addresses.isEnabled = !active && !starting && localIps.isNotEmpty()
        val pair = RelayService.pairing()
        if (pair.isBlank()) { revealPairing = false; manualPairingExpanded = false }
        manualPairingPanel.visibility = if (selectedPage==9) View.VISIBLE else View.GONE
        updateText(manualPairingButton, "Manual pairing  ›")
        manualPairingButton.isEnabled = pair.isNotBlank()
        // Allow normal dashboard screenshots, but protect revealed pairing secrets.
        if (revealPairing) window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        updateText(pairingDetails, when {
            pair.isBlank() -> "Start the relay to generate credentials."
            revealPairing -> pair
            else -> "Credentials hidden • ready to scan"
        })
        if (!revealPairing && window.attributes.flags and WindowManager.LayoutParams.FLAG_SECURE != 0)
            window.clearFlags(WindowManager.LayoutParams.FLAG_SECURE)
        updateText(pairingToggle, if (revealPairing) "Hide details" else "Show details")
        pairingToggle.isEnabled = pair.isNotBlank()
        copyButton.isEnabled = pair.isNotBlank()
        scanButton.isEnabled = pair.isNotBlank() && transferSocket == null
        updateLivePages()
    }

    private fun scanPairing() {
        if (RelayService.pairing().isBlank() || transferSocket != null) return
        revealPairing = false
        updateDashboard()
        @Suppress("DEPRECATION")
        startActivityForResult(Intent(this, QrScannerActivity::class.java), 32)
    }

    @Deprecated("Activity result API")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode == AndroidUpdateState.PERMISSION_REQUEST) { updater.permissionReturned(); return }
        if (requestCode != 32 || resultCode != RESULT_OK || transferSocket != null) return
        val request = PairingRequest.parse(data?.getStringExtra("qr").orEmpty()) ?: return
        if (RelayService.pairing().isBlank()) {
            Toast.makeText(this, "Start the relay before pairing.", Toast.LENGTH_LONG).show()
            return
        }
        android.app.AlertDialog.Builder(this).setTitle("Pair with this PC?")
            .setMessage("Send your relay credentials securely to " + request.host + "? Only approve a computer you trust and whose QR you just scanned.")
            .setNegativeButton("Cancel", null)
            .setPositiveButton("Pair") { _, _ -> sendPairing(request) }.show()
    }

    private fun sendPairing(request: PairingRequest) {
        val pair = RelayService.pairing()
        if (pair.isBlank() || transferSocket != null) return
        val socket = java.net.Socket()
        transferSocket = socket
        updateDashboard()
        Thread {
            val transfer = runCatching {
                socket.use {
                    check(RelayService.pairing() == pair)
                    request.send(pair, it)
                }
            }
            runOnUiThread {
                if (transferSocket !== socket) return@runOnUiThread
                transferSocket = null
                if (!isFinishing && !isDestroyed) {
                    updateDashboard()
                    Toast.makeText(this, if (transfer.isSuccess && RelayService.pairing() == pair)
                        "Pairing details sent. Check the PC connection test."
                        else when ((transfer.exceptionOrNull() as? PairingTransferException)?.stage) {
                            "local" -> "Phone relay address unavailable. Restart relay with the hotspot IPv4 address."
                            "connect" -> "Cannot reach PC at ${request.host}:${request.port}. Check the PC Wi-Fi adapter and Windows private-network firewall, or use manual pairing."
                            "pin" -> "PC certificate fingerprint mismatch. Close the PC QR and scan a new one. Do not bypass verification."
                            "clock" -> "PC pairing certificate is outside its validity period. Enable automatic date and time on both devices, then scan again."
                            "tls" -> "PC TLS negotiation failed: " + ((transfer.exceptionOrNull() as? PairingTransferException)?.diagnostic ?: "unknown TLS error") + ". Try a fresh QR or manual pairing."
                            "response" -> "PC rejected or did not acknowledge pairing. Open a fresh QR; verify both apps use the same hotspot."
                            else -> "Pairing stopped or expired. Start the relay and scan a fresh QR."
                        },
                        Toast.LENGTH_LONG).show()
                }
            }
        }.start()
    }

    private fun copyPairing() {
        val value = RelayService.pairing()
        if (value.isBlank()) return
        val clip = ClipData.newPlainText("Stream-sys32 pairing (secret)", value)
        if (Build.VERSION.SDK_INT >= 33)
            clip.description.extras = android.os.PersistableBundle().apply { putBoolean("android.content.extra.IS_SENSITIVE", true) }
        (getSystemService(CLIPBOARD_SERVICE) as ClipboardManager).setPrimaryClip(clip)
        if (Build.VERSION.SDK_INT < 33) Toast.makeText(this, "Pairing details copied", Toast.LENGTH_SHORT).show()
    }

    private val updater by lazy { AndroidUpdater(this) {
        requestedStartAt != 0L || RelayService.updateBlocked()
    } }
    private fun checkForUpdates() = updater.check()
    override fun onResume() {
        super.onResume()
        AndroidUpdateState.attach(this)
        AndroidUpdateState.reconcile(this)
        AndroidUpdateState.prefs(this).getString("result", null)?.let {
            AndroidUpdateState.prefs(this).edit().remove("result").apply()
            Toast.makeText(this,it,Toast.LENGTH_LONG).show()
        }
    }
    override fun onPause() {
        AndroidUpdateState.detach(this)
        getPreferences(MODE_PRIVATE).edit()
            .putString("manualAddress",manual.text.toString())
            .putString("publishingHosts",hosts.text.toString())
            .putString("selectedAddress",addresses.selectedItem?.toString()).commit()
        super.onPause()
    }
    override fun onDestroy() {
        updater.destroy()
        AndroidUpdateState.detach(this)
        super.onDestroy()
    }

    private fun openLink(url: String) {
        try { startActivity(Intent(Intent.ACTION_VIEW, android.net.Uri.parse(url))) }
        catch (_: android.content.ActivityNotFoundException) { Toast.makeText(this, url, Toast.LENGTH_LONG).show() }
    }
    override fun onSaveInstanceState(outState: Bundle) {
        outState.putInt("page", selectedPage)
        outState.putString("manual", manual.text.toString())
        outState.putString("hosts", hosts.text.toString())
        outState.putString("selectedAddress", addresses.selectedItem?.toString())
        super.onSaveInstanceState(outState)
    }
    override fun onStart() {
        super.onStart()
        liveForeground=true
        handler.removeCallbacks(refresh)
        handler.post(refresh)
    }
    override fun onStop() {
        liveForeground=false
        RelayPhoneCamera.stop()
        runCatching { transferSocket?.close() }; transferSocket = null
        handler.removeCallbacks(refresh)
        previewRequested=false;RelayPreview.show(null);testAudioRequested=false;RelayTestAudio.listen(false)
        LiveControl.send("preview",false)
        LiveControl.send("chat-close");openedChat=null
        revealPairing = false
        manualPairingExpanded = false
        updateDashboard()
        super.onStop()
    }
}
