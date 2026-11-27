package com.dcsnavlink.app.model

import android.content.Context
import android.util.Base64
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import org.json.JSONObject
import java.io.File

/** One page from the PC. kind: briefing | route | radios | image. Images are fetched separately by hash. */
data class KbPage(
    val id: String, val kind: String, val title: String, val source: String,
    val data: JSONObject?, val hash: String?, val mime: String?, val size: Long,
) {
    companion object {
        fun fromJson(o: JSONObject) = KbPage(
            o.getString("id"), o.getString("kind"), o.optString("title"), o.optString("source"),
            o.optJSONObject("data"), o.optStringOrNull("hash"), o.optStringOrNull("mime"), o.optLong("size"),
        )
    }
}

data class KbManifest(
    val key: String, val mission: String, val aircraft: String, val unit: String,
    val warnings: List<String>, val pages: List<KbPage>, val receivedAt: Long,
) {
    companion object {
        fun fromJson(o: JSONObject): KbManifest {
            val pages = o.optJSONArray("pages")
            val warn = o.optJSONArray("warnings")
            return KbManifest(
                o.optString("key"), o.optString("mission"), o.optString("aircraft"), o.optString("unit"),
                if (warn == null) emptyList() else List(warn.length()) { warn.getString(it) },
                if (pages == null) emptyList() else List(pages.length()) { KbPage.fromJson(pages.getJSONObject(it)) },
                o.optLong("receivedAt", System.currentTimeMillis()),
            )
        }
    }
}

/**
 * The last synced kneeboard, kept on the tablet so it stays readable without the PC (and after an app restart).
 * Images are stored once per content hash; images no longer referenced are deleted on the next sync.
 */
class KneeboardStore(context: Context) {
    private val dir = File(context.filesDir, "kneeboard").apply { mkdirs() }
    private val imgDir = File(dir, "img").apply { mkdirs() }
    private val manifestFile = File(dir, "manifest.json")
    private val partial = HashMap<String, Array<String?>>()

    private val _manifest = MutableStateFlow<KbManifest?>(null)
    val manifest: StateFlow<KbManifest?> = _manifest.asStateFlow()
    /** Bumped whenever an image finishes downloading, so screens refresh. */
    private val _imagesVersion = MutableStateFlow(0)
    val imagesVersion: StateFlow<Int> = _imagesVersion.asStateFlow()

    init {
        runCatching { if (manifestFile.exists()) _manifest.value = KbManifest.fromJson(JSONObject(manifestFile.readText())) }
    }

    fun imageFile(hash: String) = File(imgDir, hash)
    fun hasImage(hash: String) = imageFile(hash).exists()

    /** Saves a new manifest; returns the image hashes that still need downloading. */
    fun save(json: JSONObject): List<String> {
        json.put("receivedAt", System.currentTimeMillis())
        val tmp = File(dir, "manifest.tmp")
        tmp.writeText(json.toString())
        tmp.renameTo(manifestFile)
        val m = KbManifest.fromJson(json)
        _manifest.value = m
        val wanted = m.pages.mapNotNull { it.hash }.toSet()
        imgDir.listFiles()?.filter { it.name !in wanted }?.forEach { it.delete() }
        return wanted.filterNot(::hasImage)
    }

    /** Collects one base64 chunk; writes the image when all parts arrived. */
    fun addChunk(o: JSONObject) {
        val hash = o.getString("hash")
        val parts = o.getInt("parts")
        val arr = partial.getOrPut(hash) { arrayOfNulls(parts) }
        arr[o.getInt("part")] = o.getString("data")
        if (arr.all { it != null }) {
            partial.remove(hash)
            val tmp = File(imgDir, "$hash.part")
            tmp.outputStream().use { out -> arr.forEach { out.write(Base64.decode(it, Base64.DEFAULT)) } }
            tmp.renameTo(imageFile(hash))
            _imagesVersion.value++
        }
    }
}
