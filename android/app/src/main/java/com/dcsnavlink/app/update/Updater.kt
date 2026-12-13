package com.dcsnavlink.app.update

import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.os.Build
import android.util.Log
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

/** A newer release on GitHub and where its APK and checksum list are. */
data class Release(val version: String, val apkUrl: String, val sumsUrl: String)

/**
 * Self-update from this project's public GitHub releases: the APK is only installed when its hash is listed in the
 * release's SHA256SUMS.txt, and Android additionally refuses an APK signed with a different key.
 */
object Updater {
    private const val LATEST = "https://api.github.com/repos/FellerBuncher/DCSNavLink/releases/latest"
    private const val DOWNLOADS = "https://github.com/FellerBuncher/DCSNavLink/releases/download/"
    private const val APK = "DCSNavLink.apk"
    private const val SUMS = "SHA256SUMS.txt"

    /** True when tag (v1.2.3) is a higher version than current (1.2.3); false for anything unreadable. */
    fun isNewer(tag: String, current: String): Boolean {
        fun parts(v: String): List<Int>? = v.trimStart('v', 'V').split('.').map { it.toIntOrNull() }
            .let { p -> if (p.any { it == null }) null else p.filterNotNull() }
        val t = parts(tag) ?: return false
        val c = parts(current) ?: return false
        for (i in 0 until maxOf(t.size, c.size)) {
            val d = t.getOrElse(i) { 0 } - c.getOrElse(i) { 0 }
            if (d != 0) return d > 0
        }
        return false
    }

    /** The release in a "latest release" API answer, if it is newer than current and complete. */
    fun parse(json: String, current: String): Release? {
        val o = JSONObject(json)
        val tag = o.getString("tag_name")
        if (!isNewer(tag, current)) return null
        val assets = o.getJSONArray("assets")
        fun url(name: String) = (0 until assets.length()).map { assets.getJSONObject(it) }
            .firstOrNull { it.getString("name") == name }?.getString("browser_download_url")?.takeIf { it.startsWith(DOWNLOADS) }
        return Release(tag.trimStart('v', 'V'), url(APK) ?: return null, url(SUMS) ?: return null)
    }

    /** The hash listed for a file in SHA256SUMS.txt ("hash  name" per line). */
    fun checksumFor(sums: String, name: String): String? = sums.lineSequence()
        .map { it.trim().split(Regex("\\s+"), limit = 2) }
        .firstOrNull { it.size == 2 && it[1].trimStart('*') == name && it[0].length == 64 }
        ?.get(0)?.lowercase()

    private fun get(url: String): ByteArray {
        val c = URL(url).openConnection() as HttpURLConnection
        c.connectTimeout = 8000
        c.readTimeout = 30000
        c.setRequestProperty("User-Agent", "DCSNavLink") // GitHub requires one
        try {
            check(c.responseCode == 200) { "HTTP ${c.responseCode}" }
            return c.inputStream.use { it.readBytes() }
        } finally {
            c.disconnect()
        }
    }

    /** Checks, downloads, verifies and hands a newer APK to Android. Blocking; returns the version, or null. */
    fun updateIfNewer(context: Context, current: String): String? {
        val release = parse(String(get(LATEST)), current) ?: return null
        val expected = checkNotNull(checksumFor(String(get(release.sumsUrl)), APK)) { "$SUMS does not list $APK" }
        val apk = get(release.apkUrl)
        val actual = MessageDigest.getInstance("SHA-256").digest(apk).joinToString("") { "%02x".format(it) }
        check(actual == expected) { "the downloaded app does not match its checksum" }
        install(context, apk)
        return release.version
    }

    private fun install(context: Context, apk: ByteArray) {
        val installer = context.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL)
        params.setAppPackageName(context.packageName)
        // once the app has installed itself, Android 12+ may apply later updates without asking again
        if (Build.VERSION.SDK_INT >= 31) params.setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
        val id = installer.createSession(params)
        installer.openSession(id).use { session ->
            session.openWrite(APK, 0, apk.size.toLong()).use { out ->
                out.write(apk)
                session.fsync(out)
            }
            val flags = PendingIntent.FLAG_UPDATE_CURRENT or if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0
            val status = PendingIntent.getBroadcast(context, id, Intent(context, InstallReceiver::class.java), flags)
            session.commit(status.intentSender)
        }
    }
}

/** Android reports the install here; when it wants the user's OK, show its dialog. */
class InstallReceiver : BroadcastReceiver() {
    @Suppress("DEPRECATION")
    override fun onReceive(context: Context, intent: Intent) {
        when (val status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)) {
            PackageInstaller.STATUS_PENDING_USER_ACTION ->
                intent.getParcelableExtra<Intent>(Intent.EXTRA_INTENT)?.let { context.startActivity(it.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
            PackageInstaller.STATUS_SUCCESS -> Unit
            else -> Log.w("DCSNavLink", "update not installed ($status): ${intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE)}")
        }
    }
}
