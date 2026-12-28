package io.github.riseitg.mudi

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import java.security.GeneralSecurityException
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** Address and login. The password is encrypted with a key that never leaves the phone's key store. */
class Settings(context: Context) {
    private val prefs = context.getSharedPreferences("settings", Context.MODE_PRIVATE)

    val host: String get() = prefs.getString("host", null) ?: "192.168.8.1"
    val user: String get() = prefs.getString("user", null) ?: "root"

    /** Empty if none is saved. */
    val password: String
        get() {
            val saved = prefs.getString("password", null) ?: return ""
            return try {
                val data = Base64.decode(saved, Base64.NO_WRAP)
                val cipher = Cipher.getInstance(CIPHER)
                cipher.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, data, 0, IV_SIZE))
                cipher.doFinal(data, IV_SIZE, data.size - IV_SIZE).decodeToString()
            } catch (_: GeneralSecurityException) {
                ""   // the key is gone; ask again
            }
        }

    /** An empty password keeps the saved one. */
    fun save(host: String, user: String, password: String) {
        val edit = prefs.edit().putString("host", host).putString("user", user)
        if (password.isNotEmpty()) {
            val cipher = Cipher.getInstance(CIPHER)
            cipher.init(Cipher.ENCRYPT_MODE, key())
            edit.putString("password", Base64.encodeToString(cipher.iv + cipher.doFinal(password.toByteArray()), Base64.NO_WRAP))
        }
        edit.apply()
    }

    private fun key(): SecretKey {
        val store = KeyStore.getInstance(STORE).apply { load(null) }
        (store.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        val spec = KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .build()
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, STORE).apply { init(spec) }.generateKey()
    }

    private companion object {
        const val STORE = "AndroidKeyStore"
        const val ALIAS = "password"
        const val CIPHER = "AES/GCM/NoPadding"
        const val IV_SIZE = 12
    }
}
