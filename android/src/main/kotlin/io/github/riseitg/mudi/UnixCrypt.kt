package io.github.riseitg.mudi

import java.security.MessageDigest

/** Unix crypt(3) variants used by GL.iNet's login challenge (1 = md5-crypt, 5 = sha256-crypt, 6 = sha512-crypt). */
object UnixCrypt {
    private const val ITOA64 = "./0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz"

    private val order256 = intArrayOf(
        0, 10, 20, 21, 1, 11, 12, 22, 2, 3, 13, 23, 24, 4, 14, 15, 25, 5, 6, 16, 26, 27, 7, 17, 18, 28, 8, 9, 19, 29,
    )

    private val order512 = intArrayOf(
        0, 21, 42, 22, 43, 1, 44, 2, 23, 3, 24, 45, 25, 46, 4, 47, 5, 26, 6, 27, 48, 28, 49, 7, 50, 8, 29, 9, 30, 51,
        31, 52, 10, 53, 11, 32, 12, 33, 54, 34, 55, 13, 56, 14, 35, 15, 36, 57, 37, 58, 16, 59, 17, 38, 18, 39, 60,
        40, 61, 19, 62, 20, 41,
    )

    /** Null for an unknown algorithm. */
    fun crypt(password: String, salt: String, alg: Int): String? = when (alg) {
        1 -> md5(password.toByteArray(), truncated(salt, 8))
        5 -> sha(password.toByteArray(), truncated(salt, 16), 256)
        6 -> sha(password.toByteArray(), truncated(salt, 16), 512)
        else -> null
    }

    fun hexHash(text: String, method: String): String {
        val name = when (method.lowercase()) {
            "sha256" -> "SHA-256"
            "sha512" -> "SHA-512"
            else -> "MD5"
        }
        return MessageDigest.getInstance(name).digest(text.toByteArray()).joinToString("") { "%02x".format(it) }
    }

    private fun truncated(salt: String, max: Int) = salt.toByteArray().let { it.copyOf(minOf(it.size, max)) }

    private fun StringBuilder.b64(b2: Byte, b1: Byte, b0: Byte, n: Int) {
        var w = (b2.toInt() and 0xff shl 16) or (b1.toInt() and 0xff shl 8) or (b0.toInt() and 0xff)
        repeat(n) {
            append(ITOA64[w and 0x3f])
            w = w shr 6
        }
    }

    private fun repeated(d: ByteArray, length: Int) = ByteArray(length) { d[it % d.size] }

    private fun md5(pw: ByteArray, salt: ByteArray): String {
        val h = MessageDigest.getInstance("MD5")
        h.update(pw); h.update(salt); h.update(pw)
        val alt = h.digest()

        h.update(pw); h.update("$1$".toByteArray()); h.update(salt)
        h.update(repeated(alt, pw.size))
        var i = pw.size
        while (i > 0) {
            h.update(if (i and 1 != 0) 0.toByte() else pw[0])
            i = i shr 1
        }
        var f = h.digest()

        for (r in 0 until 1000) {
            h.update(if (r and 1 != 0) pw else f)
            if (r % 3 != 0) h.update(salt)
            if (r % 7 != 0) h.update(pw)
            h.update(if (r and 1 != 0) f else pw)
            f = h.digest()
        }

        return buildString {
            append("$1$").append(String(salt)).append('$')
            b64(f[0], f[6], f[12], 4)
            b64(f[1], f[7], f[13], 4)
            b64(f[2], f[8], f[14], 4)
            b64(f[3], f[9], f[15], 4)
            b64(f[4], f[10], f[5], 4)
            b64(0, 0, f[11], 2)
        }
    }

    private fun sha(p: ByteArray, s: ByteArray, bits: Int): String {
        val h = MessageDigest.getInstance("SHA-$bits")
        h.update(p); h.update(s); h.update(p)
        val b = h.digest()

        h.update(p); h.update(s); h.update(repeated(b, p.size))
        var n = p.size
        while (n > 0) {
            h.update(if (n and 1 != 0) b else p)
            n = n shr 1
        }
        val a = h.digest()

        repeat(p.size) { h.update(p) }
        val pBytes = repeated(h.digest(), p.size)
        repeat(16 + (a[0].toInt() and 0xff)) { h.update(s) }
        val sBytes = repeated(h.digest(), s.size)

        var c = a
        for (i in 0 until 5000) {
            h.update(if (i and 1 != 0) pBytes else c)
            if (i % 3 != 0) h.update(sBytes)
            if (i % 7 != 0) h.update(pBytes)
            h.update(if (i and 1 != 0) c else pBytes)
            c = h.digest()
        }

        return buildString {
            append(if (bits == 256) "$5$" else "$6$").append(String(s)).append('$')
            val order = if (bits == 256) order256 else order512
            for (i in order.indices step 3) b64(c[order[i]], c[order[i + 1]], c[order[i + 2]], 4)
            if (bits == 256) b64(0, c[31], c[30], 3) else b64(0, 0, c[63], 2)
        }
    }
}
