package com.dcsnavlink.app.model

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import com.dcsnavlink.app.geo.CoordFormat
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** App preferences. The shared password is encrypted with a non-exportable Android Keystore key. */
class Prefs(context: Context) {
    private val sp = context.getSharedPreferences("dcsnavlink", Context.MODE_PRIVATE)

    var host: String
        get() = sp.getString("host", "") ?: ""
        set(v) = sp.edit().putString("host", v).apply()
    var port: Int
        get() = sp.getInt("port", 42100)
        set(v) = sp.edit().putInt("port", v).apply()
    var autoConnect: Boolean
        get() = sp.getBoolean("autoConnect", true)
        set(v) = sp.edit().putBoolean("autoConnect", v).apply()
    var coordFormat: CoordFormat
        get() = runCatching { CoordFormat.valueOf(sp.getString("fmt", "DDM3")!!) }.getOrDefault(CoordFormat.DDM3)
        set(v) = sp.edit().putString("fmt", v.name).apply()
    var autoCaptureOnF10: Boolean
        get() = sp.getBoolean("autoF10", true)
        set(v) = sp.edit().putBoolean("autoF10", v).apply()
    var dcsCrosshair: Boolean
        get() = sp.getBoolean("crosshair", true)
        set(v) = sp.edit().putBoolean("crosshair", v).apply()
    var captureHz: Int
        get() = sp.getInt("hz", 5)
        set(v) = sp.edit().putInt("hz", v).apply()
    var extraDelayMs: Int
        get() = sp.getInt("extraDelay", 0)
        set(v) = sp.edit().putInt("extraDelay", v).apply()
    var addCaptureToPlanId: String?
        get() = sp.getString("capturePlan", null)
        set(v) = sp.edit().putString("capturePlan", v).apply()
    var openKneeboardOnFlightStart: Boolean
        get() = sp.getBoolean("kbAutoOpen", true)
        set(v) = sp.edit().putBoolean("kbAutoOpen", v).apply()
    /** Bookmarked kneeboard pages (IndexedPage.key). */
    var kneeboardBookmarks: Set<String>
        get() = sp.getStringSet("kbBookmarks", emptySet())?.toSet() ?: emptySet()
        set(v) = sp.edit().putStringSet("kbBookmarks", v).apply()
    var kneeboardNight: Boolean
        get() = sp.getBoolean("kbNight", false)
        set(v) = sp.edit().putBoolean("kbNight", v).apply()

    var password: String
        get() = sp.getString("pw", null)?.let { runCatching { decrypt(it) }.getOrNull() } ?: ""
        set(v) = sp.edit().putString("pw", if (v.isEmpty()) null else encrypt(v)).apply()

    private fun key(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        val gen = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        gen.init(
            KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .build()
        )
        return gen.generateKey()
    }

    private fun encrypt(s: String): String {
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.ENCRYPT_MODE, key())
        val ct = c.doFinal(s.toByteArray(Charsets.UTF_8))
        return Base64.encodeToString(c.iv + ct, Base64.NO_WRAP)
    }

    private fun decrypt(s: String): String {
        val b = Base64.decode(s, Base64.NO_WRAP)
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, b.copyOfRange(0, 12)))
        return String(c.doFinal(b.copyOfRange(12, b.size)), Charsets.UTF_8)
    }

    private companion object { const val ALIAS = "dcsnavlink_pw" }
}
