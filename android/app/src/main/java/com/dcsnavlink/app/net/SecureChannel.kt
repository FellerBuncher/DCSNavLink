package com.dcsnavlink.app.net

import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.IOException
import java.nio.ByteBuffer
import java.security.MessageDigest
import java.security.SecureRandom
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.SecretKeyFactory
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.PBEKeySpec
import javax.crypto.spec.SecretKeySpec

class AuthException(msg: String) : IOException(msg)

/**
 * Client half of the DCSNavLink secure channel. Must stay byte-compatible with
 * pc/DCSNavLink.Core/Protocol/SecureChannel.cs (see docs/PROTOCOL.md).
 */
class SecureChannel private constructor(
    private val input: DataInputStream,
    private val output: DataOutputStream,
    txKey: ByteArray,
    rxKey: ByteArray,
) {
    private val tx = SecretKeySpec(txKey, "AES")
    private val rx = SecretKeySpec(rxKey, "AES")
    private var txCtr = 0L
    private var rxCtr = 0L
    private val sendLock = Any()

    fun send(json: String) = synchronized(sendLock) {
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.ENCRYPT_MODE, tx, GCMParameterSpec(128, nonce(txCtr++)))
        writeFrame(output, c.doFinal(json.toByteArray(Charsets.UTF_8)))
    }

    /** Blocks until a frame arrives. Throws on tamper/replay (AEADBadTagException) or disconnect. */
    fun receive(): String {
        val frame = readFrame(input)
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.DECRYPT_MODE, rx, GCMParameterSpec(128, nonce(rxCtr++)))
        return String(c.doFinal(frame), Charsets.UTF_8)
    }

    companion object {
        const val ITERATIONS = 120_000
        private const val MAX_FRAME = 4 * 1024 * 1024
        private val MAGIC = "NL1".toByteArray(Charsets.US_ASCII)
        private val rng = SecureRandom()
        // PBKDF2 is deliberately slow; cache per (password, salt)
        private var cache: Triple<String, String, ByteArray>? = null

        fun deriveKey(password: String, salt: ByteArray): ByteArray {
            val saltHex = salt.joinToString("") { "%02x".format(it) }
            cache?.let { if (it.first == password && it.second == saltHex) return it.third }
            val spec = PBEKeySpec(password.toCharArray(), salt, ITERATIONS, 256)
            val key = SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256").generateSecret(spec).encoded
            cache = Triple(password, saltHex, key)
            return key
        }

        fun mac(key: ByteArray, label: String, sn: ByteArray, cn: ByteArray): ByteArray {
            val m = Mac.getInstance("HmacSHA256")
            m.init(SecretKeySpec(key, "HmacSHA256"))
            m.update(label.toByteArray(Charsets.US_ASCII))
            m.update(sn)
            m.update(cn)
            return m.doFinal()
        }

        private fun nonce(ctr: Long): ByteArray = ByteBuffer.allocate(12).putInt(0).putLong(ctr).array()

        fun writeFrame(out: DataOutputStream, payload: ByteArray) {
            out.writeInt(payload.size) // big-endian
            out.write(payload)
            out.flush()
        }

        fun readFrame(inp: DataInputStream): ByteArray {
            val n = inp.readInt()
            if (n < 0 || n > MAX_FRAME) throw IOException("frame too large")
            val b = ByteArray(n)
            inp.readFully(b)
            return b
        }

        /** Runs the client handshake on an open socket stream pair. */
        fun clientHandshake(inp: DataInputStream, out: DataOutputStream, password: String): SecureChannel {
            val hello = readFrame(inp)
            if (hello.size != 35 || !hello.copyOfRange(0, 3).contentEquals(MAGIC)) throw IOException("Not a DCSNavLink PC")
            val salt = hello.copyOfRange(3, 19)
            val sn = hello.copyOfRange(19, 35)
            val key = deriveKey(password, salt)
            val cn = ByteArray(16).also { rng.nextBytes(it) }
            writeFrame(out, cn + mac(key, "C", sn, cn))
            val proof = try { readFrame(inp) } catch (e: IOException) { throw AuthException("Wrong password") }
            if (!MessageDigest.isEqual(proof, mac(key, "S", sn, cn))) throw AuthException("PC failed to prove the password")
            return SecureChannel(inp, out, mac(key, "c2s", sn, cn), mac(key, "s2c", sn, cn))
        }
    }
}
