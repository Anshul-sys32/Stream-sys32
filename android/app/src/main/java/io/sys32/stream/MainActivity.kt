package io.sys32.stream

import android.Manifest
import android.app.Activity
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.ViewGroup
import android.widget.*
import android.graphics.Color
import android.content.ClipData
import android.content.ClipboardManager
import java.net.NetworkInterface
import java.net.Inet4Address
import java.util.Collections

class MainActivity : Activity() {
    private val handler = Handler(Looper.getMainLooper())
    private lateinit var status: TextView
    private lateinit var addresses: Spinner
    private lateinit var hosts: EditText
    private lateinit var pairingDetails: TextView
    private var revealPairing = false
    private val refresh = object : Runnable {
        override fun run() {
            status.text = RelayService.snapshot()
            pairingDetails.text = if (revealPairing) RelayService.pairing() else "Pairing credentials hidden"
            handler.postDelayed(this, 1000)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != android.content.pm.PackageManager.PERMISSION_GRANTED)
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
        val page = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(48, 64, 48, 40)
            setBackgroundColor(Color.rgb(20, 25, 34))
        }
        fun label(text: String, size: Float = 15f) = TextView(this).apply {
            this.text = text; textSize = size; setTextColor(Color.WHITE); setPadding(0, 12, 0, 12)
        }.also { page.addView(it) }
        fun button(text: String, action: () -> Unit) = Button(this).apply {
            this.text = text; setOnClickListener { action() }
        }.also { page.addView(it) }
        label("Stream-sys32", 30f)
        label("Cellular relay", 21f)
        label("Connect your PC to this phone's hotspot or local Wi-Fi. Keep Ethernet for gaming. Select the phone's local IPv4 address below.")
        addresses = Spinner(this)
        page.addView(addresses, ViewGroup.LayoutParams(-1, -2))
        fun reload() {
            val ips = runCatching {
                Collections.list(NetworkInterface.getNetworkInterfaces()).flatMap { nic ->
                    if (!nic.isUp || nic.isLoopback) emptyList() else Collections.list(nic.inetAddresses)
                        .filterIsInstance<Inet4Address>().filter { it.isSiteLocalAddress }
                        .map { it.hostAddress!! }
                }.distinct()
            }.getOrDefault(emptyList())
            addresses.adapter = ArrayAdapter(this, android.R.layout.simple_spinner_dropdown_item, ips)
        }
        button("Refresh local addresses") { reload() }
        reload()
        label("Manual phone IPv4 address (optional, if hotspot address is not listed)")
        val manual = EditText(this).apply {
            setSingleLine(true); hint = "192.168.x.x"; setTextColor(Color.WHITE); setHintTextColor(Color.LTGRAY)
            inputType = android.text.InputType.TYPE_CLASS_PHONE
        }
        page.addView(manual, ViewGroup.LayoutParams(-1,-2))
        label("Allowed publishing hosts (exact hostnames, separated by spaces)")
        hosts = EditText(this).apply {
            setText("a.rtmp.youtube.com a.rtmps.youtube.com b.rtmp.youtube.com b.rtmps.youtube.com live.twitch.tv")
            setSingleLine(false); setTextColor(Color.WHITE); textSize = 14f
        }
        page.addView(hosts, ViewGroup.LayoutParams(-1, -2))
        button("Start relay") {
            val ip = manual.text.toString().trim().ifBlank { addresses.selectedItem?.toString().orEmpty() }
                .takeIf { it.matches(Regex("[0-9.]{7,15}")) }
            if (ip == null || hosts.text.isBlank()) {
                Toast.makeText(this, "Select a local address and allowed hosts.", Toast.LENGTH_LONG).show()
            } else {
                startForegroundService(Intent(this, RelayService::class.java).putExtra("address", ip).putExtra("hosts", hosts.text.toString()))
            }
        }
        button("Stop relay") { stopService(Intent(this, RelayService::class.java)) }
        status = label(RelayService.snapshot(), 14f).apply { setTextIsSelectable(true) }
        pairingDetails = label("Pairing credentials hidden", 14f).apply { setTextIsSelectable(true) }
        button("Show / hide pairing details") {
            revealPairing = !revealPairing
            pairingDetails.text = if (revealPairing) RelayService.pairing() else "Pairing credentials hidden"
        }
        button("Copy pairing details") {
            val value = RelayService.pairing()
            if (value.isBlank()) Toast.makeText(this, "Start relay first", Toast.LENGTH_SHORT).show()
            else {
                val clip = ClipData.newPlainText("Stream-sys32 pairing (secret)", value)
                if (Build.VERSION.SDK_INT >= 33) clip.description.extras = android.os.PersistableBundle().apply { putBoolean("android.content.extra.IS_SENSITIVE", true) }
                (getSystemService(CLIPBOARD_SERVICE) as ClipboardManager).setPrimaryClip(clip)
            }
        }
        label("Pairing credentials authorize streaming through this phone. Share them only with your PC. Cellular data charges may apply.")
        label("About · Developed by Anshul Chauhan", 14f)
        button("GitHub · Anshul-sys32") { try { startActivity(Intent(Intent.ACTION_VIEW, android.net.Uri.parse("https://github.com/Anshul-sys32"))) }
                catch (_: android.content.ActivityNotFoundException) { Toast.makeText(this, "GitHub: https://github.com/Anshul-sys32", Toast.LENGTH_LONG).show() } }
        button("Buy me a coffee") { try { startActivity(Intent(Intent.ACTION_VIEW, android.net.Uri.parse("https://support.anshulchauhan405405.workers.dev/"))) }
                catch (_: android.content.ActivityNotFoundException) { Toast.makeText(this, "Support: https://support.anshulchauhan405405.workers.dev/", Toast.LENGTH_LONG).show() } }
        setContentView(ScrollView(this).apply { addView(page) })
    }
    override fun onStart() { super.onStart(); handler.post(refresh) }
    override fun onStop() { handler.removeCallbacks(refresh); super.onStop() }
}
