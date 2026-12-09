package io.sys32.stream

import android.app.AlertDialog
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.provider.Settings
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.TextView
import android.widget.Toast
import java.io.File
import java.lang.ref.WeakReference
import java.util.concurrent.atomic.AtomicBoolean

internal object AndroidUpdateState {
    const val PERMISSION_REQUEST = 91
    const val ACTION_STATUS = "io.sys32.stream.UPDATE_STATUS"
    private const val CHANNEL = "app_updates"
    private const val NOTICE = 9241
    private var foreground: WeakReference<MainActivity>? = null
    private var waitingConfirmation: Intent? = null
    val workerActive = AtomicBoolean(false)
    fun attach(activity: MainActivity) { foreground = WeakReference(activity) }
    fun detach(activity: MainActivity) { if (foreground?.get() === activity) foreground = null }
    fun prefs(context: Context) = context.getSharedPreferences("app_update", Context.MODE_PRIVATE)
    fun apk(context: Context) = File(context.filesDir, "updates/" + UpdateIntegrity.APK)
    fun pending(context: Context) = prefs(context).getInt("session", -1) >= 0
    fun cleanup(context: Context) { apk(context).delete(); File(apk(context).path + ".part").delete() }
    fun ready(context: Context): UpdateIntegrity.Release? {
        val p = prefs(context)
        val version = ReleaseVersion.parse(p.getString("version", null)) ?: return null
        val current = ReleaseVersion.parse(BuildConfig.VERSION_NAME) ?: return null
        val size = p.getLong("size", 0)
        return if (version > current && size in 1..UpdateIntegrity.MAX_APK && apk(context).length() == size &&
            !p.getString("hash", null).isNullOrBlank()) UpdateIntegrity.Release(version, size) else null
    }
    fun notify(context: Context, title: String, message: String, action: Intent? = null) {
        val manager = context.getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(NotificationChannel(CHANNEL, "App updates", NotificationManager.IMPORTANCE_DEFAULT))
        val open = action ?: Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP)
        val pending = PendingIntent.getActivity(context, NOTICE, open, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
        runCatching { manager.notify(NOTICE, Notification.Builder(context, CHANNEL)
            .setSmallIcon(android.R.drawable.stat_sys_download_done).setContentTitle(title).setContentText(message)
            .setStyle(Notification.BigTextStyle().bigText(message)).setContentIntent(pending).setAutoCancel(true).build()) }
    }
    fun confirmation(context: Context, intent: Intent) {
        val activity = foreground?.get()
        if (activity != null && !activity.isFinishing && !activity.isDestroyed) {
            if (runCatching { activity.startActivity(intent) }.isSuccess) return
        }
        waitingConfirmation = intent
        notify(context, "Confirm Stream-sys32 update", "Tap to open Android's package installer.", intent)
    }
    fun failed(context: Context, message: String) {
        waitingConfirmation = null
        prefs(context).edit().remove("session").remove("installRequested").putString("result", message).commit()
        val activity = foreground?.get()
        if (activity != null && !activity.isFinishing && !activity.isDestroyed) Toast.makeText(activity, message, Toast.LENGTH_LONG).show()
        else notify(context, "Update not installed", message)
    }
    fun installed(context: Context) {
        val p = prefs(context)
        val requested = ReleaseVersion.parse(p.getString("installRequested", null)) ?: return
        val current = ReleaseVersion.parse(BuildConfig.VERSION_NAME) ?: return
        if (current < requested) return
        cleanup(context)
        p.edit().clear().putString("result", "Updated to v$current.").commit()
        // Android 10+ restricts foreground launches from package-replaced broadcasts.
        notify(context, "Stream-sys32 updated", "Version $current is ready. Tap to open.")
        // Best-effort relaunch after an explicitly requested install; the OS may refuse it.
        runCatching {
            context.startActivity(Intent(context, MainActivity::class.java)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP))
        }
    }
    fun resumeConfirmation(activity: MainActivity): Boolean {
        val intent = waitingConfirmation ?: return false
        if (!runCatching { activity.startActivity(intent) }.isSuccess) return false
        waitingConfirmation = null
        return true
    }
    fun reconcile(context: Context) {
        installed(context)
        val id = prefs(context).getInt("session", -1)
        if (id >= 0 && context.packageManager.packageInstaller.getSessionInfo(id) == null)
            failed(context, "Installation did not finish. Check for updates to retry.")
    }
}

class UpdateResultReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action == Intent.ACTION_MY_PACKAGE_REPLACED) {
            AndroidUpdateState.installed(context)
            return
        }
        if (intent.action != AndroidUpdateState.ACTION_STATUS) return
        val id = intent.getIntExtra(PackageInstaller.EXTRA_SESSION_ID, -1)
        if (id < 0 || id != AndroidUpdateState.prefs(context).getInt("session", -1)) return
        when (intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)) {
            PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                @Suppress("DEPRECATION")
                val confirm = intent.getParcelableExtra<Intent>(Intent.EXTRA_INTENT)
                if (confirm != null) AndroidUpdateState.confirmation(context, confirm)
                else AndroidUpdateState.failed(context, "Android installer confirmation unavailable.")
            }
            PackageInstaller.STATUS_SUCCESS -> AndroidUpdateState.installed(context)
            else -> AndroidUpdateState.failed(context, "Android did not install the update. It may have been cancelled or rejected. Retry from Settings.")
        }
    }
}

internal class AndroidUpdater(private val activity: MainActivity, private val relayBusy: () -> Boolean) {
    private var working = false
    private var cancel: AtomicBoolean? = null
    private val context = activity.applicationContext
    private val prefs get() = AndroidUpdateState.prefs(context)
    private val apk get() = AndroidUpdateState.apk(context)
    private fun alive() = !activity.isFinishing && !activity.isDestroyed
    fun blocksRelay() = AndroidUpdateState.workerActive.get() || AndroidUpdateState.pending(context)
    fun destroy() { cancel?.set(true) }
    private fun toast(text: String) { if (alive()) Toast.makeText(activity, text, Toast.LENGTH_LONG).show() }
    private fun idle() = !relayBusy() && !AndroidUpdateState.pending(context)
    private fun <T> run(title: String, operation: (() -> Boolean, (String, Int?) -> Unit) -> T, abandoned: (T) -> Unit = {}, complete: (Result<T>) -> Unit) {
        if (working || !AndroidUpdateState.workerActive.compareAndSet(false,true)) return
        working = true
        val cancelled = AtomicBoolean(false)
        cancel = cancelled
        val density = activity.resources.displayMetrics.density
        val panel = LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            val p = (24 * density).toInt(); setPadding(p,p,p,p)
        }
        val status = TextView(activity).apply { text = title }
        val bar = ProgressBar(activity, null, android.R.attr.progressBarStyleHorizontal).apply {
            max = 100; isIndeterminate = true
        }
        panel.addView(status); panel.addView(bar)
        val dialog = AlertDialog.Builder(activity).setTitle("Software update").setView(panel)
            .setCancelable(false).setNegativeButton("Cancel", null).create()
        dialog.show()
        dialog.getButton(AlertDialog.BUTTON_NEGATIVE).setOnClickListener {
            cancelled.set(true); status.text = "Cancelling…"; it.isEnabled = false
        }
        Thread {
            val result = runCatching { operation({ cancelled.get() }) { text, progress ->
                activity.runOnUiThread {
                    if (alive() && !cancelled.get()) { status.text = text; bar.isIndeterminate = progress == null; progress?.let { bar.progress = it } }
                }
            } }
            activity.runOnUiThread {
                working = false; cancel = null; AndroidUpdateState.workerActive.set(false)
                if (!alive()) { result.onSuccess(abandoned); return@runOnUiThread }
                dialog.dismiss()
                if (cancelled.get() && result.isFailure) toast("Update cancelled.")
                else complete(result)
            }
        }.start()
    }
    fun check() {
        if (working) return
        AndroidUpdateState.reconcile(context)
        if (AndroidUpdateState.pending(context)) {
            AlertDialog.Builder(activity).setTitle("Installation pending")
                .setMessage("Finish the Android package installer, or cancel the pending installation to retry.")
                .setNegativeButton("Close",null).setNeutralButton("Cancel installation") { _, _ ->
                    val id = prefs.getInt("session",-1)
                    if (runCatching { context.packageManager.packageInstaller.abandonSession(id) }.isSuccess)
                        AndroidUpdateState.failed(context,"Installation cancelled. Check for updates to retry.")
                    else toast("Android is processing the install. Finish it in the system installer.")
                }.setPositiveButton("Continue") { _, _ ->
                    if (!AndroidUpdateState.resumeConfirmation(activity)) toast("Use Android’s installer or the update notification.")
                }.show()
            return
        }
        if (!idle() || AndroidUpdateState.workerActive.get()) { toast("Stop the relay or finish the existing update before updating."); return }
        val current = ReleaseVersion.parse(BuildConfig.VERSION_NAME) ?: return
        AndroidUpdateState.ready(context)?.let { showReady(it); return }
        run("Checking for updates…", { cancelled, _ -> UpdateIntegrity.find(current, cancelled) }) { result ->
            if (result.isFailure) toast("Could not check for updates. Try again.")
            else {
                val release = result.getOrNull()
                if (release == null) AlertDialog.Builder(activity).setTitle("Updates").setMessage("No newer stable update is available (v$current).").setPositiveButton("OK",null).show()
                else AlertDialog.Builder(activity).setTitle("Update available")
                    .setMessage("Installed: v$current\nAvailable: v" + release.version + "\nDownload: " + "%.1f".format(release.size / 1048576.0) + " MB")
                    .setNegativeButton("Later", null).setPositiveButton("Download update") { _, _ -> download(release) }.show()
            }
        }
    }
    private fun download(release: UpdateIntegrity.Release) {
        if (!idle()) { toast("Stop the relay before updating."); return }
        run("Downloading update…", { cancelled, progress ->
            AndroidUpdateState.cleanup(context)
            prefs.edit().clear().commit()
            check(apk.parentFile!!.mkdirs() || apk.parentFile!!.isDirectory)
            val hash = UpdateIntegrity.download(release, apk, cancelled) { count ->
                val percent = (count * 100 / release.size).toInt()
                progress("Downloading… $percent% · " + "%.1f".format(count / 1048576.0) + " MB", percent)
            }
            try {
                progress("Verifying APK and signing certificate…", null)
                verifyApk(release, hash)
                check(!cancelled())
                check(prefs.edit().putString("version",release.version.toString()).putLong("size",release.size).putString("hash",hash).commit())
            } catch (e: Exception) { AndroidUpdateState.cleanup(context); throw e }
        }) { result ->
            if (result.isSuccess) showReady(release)
            else toast("Download or verification failed. No update was installed.")
        }
    }
    private fun verifyApk(release: UpdateIntegrity.Release, hash: String) {
        UpdateIntegrity.verify(apk, hash, release.size)
        val pm = context.packageManager
        @Suppress("DEPRECATION")
        val flags = if (Build.VERSION.SDK_INT >= 28) PackageManager.GET_SIGNING_CERTIFICATES else PackageManager.GET_SIGNATURES
        @Suppress("DEPRECATION")
        val candidate = pm.getPackageArchiveInfo(apk.path, flags) ?: error("Invalid APK")
        @Suppress("DEPRECATION")
        val installed = pm.getPackageInfo(context.packageName, flags)
        @Suppress("DEPRECATION")
        fun code(p: android.content.pm.PackageInfo): Long = if (Build.VERSION.SDK_INT >= 28) p.longVersionCode else p.versionCode.toLong()
        @Suppress("DEPRECATION")
        fun signatures(p: android.content.pm.PackageInfo): Set<String> =
            (if (Build.VERSION.SDK_INT >= 28) p.signingInfo?.apkContentsSigners else p.signatures)
                ?.map { it.toCharsString() }?.toSet() ?: emptySet()
        val expected = release.version.major * 1_000_000L + release.version.minor * 1000L + release.version.patch + 1
        require(candidate.packageName == context.packageName && candidate.versionName == release.version.toString())
        require(code(candidate) == expected && code(candidate) > code(installed))
        val signers = signatures(installed)
        require(signers.isNotEmpty() && signers == signatures(candidate))
    }
    private fun showReady(release: UpdateIntegrity.Release) {
        if (!alive()) return
        AlertDialog.Builder(activity).setTitle("Download complete")
            .setMessage("Stream-sys32 v" + release.version + " is ready. Android will ask you to approve installation. Your settings will be retained.")
            .setNegativeButton("Later",null)
            .setNeutralButton("Discard") { _, _ -> AndroidUpdateState.cleanup(context); prefs.edit().clear().commit() }
            .setPositiveButton("Update & restart") { _, _ -> requestInstall(release) }.show()
    }
    private fun requestInstall(release: UpdateIntegrity.Release) {
        if (!idle()) { toast("Stop the relay before updating."); return }
        if (!context.packageManager.canRequestPackageInstalls()) {
            AlertDialog.Builder(activity).setTitle("Allow app installation")
                .setMessage("Enable Allow from this source for Stream-sys32. Return here to install the verified APK.")
                .setNegativeButton("Cancel",null)
                .setPositiveButton("Open settings") { _, _ ->
                    runCatching { activity.startActivityForResult(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + context.packageName)), AndroidUpdateState.PERMISSION_REQUEST) }
                        .onFailure { toast("Open system settings and allow installation from this source.") }
                }.show()
            return
        }
        val hash = prefs.getString("hash",null) ?: return
        run("Preparing Android installer…", { cancelled, _ ->
            verifyApk(release, hash)
            check(!cancelled())
            val installer = context.packageManager.packageInstaller
            val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
                setAppPackageName(context.packageName); setSize(release.size)
                if (Build.VERSION.SDK_INT >= 31) setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_REQUIRED)
            }
            val id = installer.createSession(params)
            try {
                installer.openSession(id).use { session ->
                    session.openWrite("base.apk",0,release.size).use { output ->
                        apk.inputStream().use { input ->
                            val buffer = ByteArray(65536); var count = 0L
                            while (true) {
                                check(!cancelled())
                                val n = input.read(buffer); if (n < 0) break
                                output.write(buffer,0,n); count += n
                            }
                            require(count == release.size)
                        }
                        session.fsync(output)
                    }
                }
                check(!cancelled())
                id
            } catch (e: Exception) { runCatching { installer.abandonSession(id) }; throw e }
        }, abandoned = { id -> runCatching { context.packageManager.packageInstaller.abandonSession(id) } }) { result ->
            val id = result.getOrNull()
            if (id == null) { toast("Could not prepare Android installer. Retry."); return@run }
            val installer = context.packageManager.packageInstaller
            if (!idle()) { runCatching { installer.abandonSession(id) }; toast("Stop relay before updating."); return@run }
            try {
                check(prefs.edit().putInt("session",id).putString("installRequested",release.version.toString()).commit())
                val callback = Intent(context,UpdateResultReceiver::class.java).setAction(AndroidUpdateState.ACTION_STATUS)
                val flags = PendingIntent.FLAG_UPDATE_CURRENT or (if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0)
                val pending = PendingIntent.getBroadcast(context,id,callback,flags)
                installer.openSession(id).use { it.commit(pending.intentSender) }
            } catch (e: Exception) {
                runCatching { installer.abandonSession(id) }; AndroidUpdateState.failed(context,"Could not open Android installer. Retry.")
            }
        }
    }
    fun permissionReturned() {
        if (!context.packageManager.canRequestPackageInstalls()) { toast("Installation permission was not granted."); return }
        AndroidUpdateState.ready(context)?.let { showReady(it) }
    }
}
