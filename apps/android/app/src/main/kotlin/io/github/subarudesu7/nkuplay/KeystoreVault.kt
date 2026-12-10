package io.github.subarudesu7.nkuplay

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import android.util.Log
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import uniffi.nkuplay_ffi.TokenVault

/**
 * Bangumi 的令牌：用 Android Keystore 里的密钥（AES-GCM）加密，密文存在应用自己的 SharedPreferences 里。
 * 引擎在它的线程上调用这几个方法。
 */
class KeystoreVault(context: Context) : TokenVault {
    private val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)

    override fun load(): String? {
        val sealed = prefs.getString(ENTRY, null) ?: return null
        return try {
            val bytes = Base64.decode(sealed, Base64.NO_WRAP)
            val cipher = Cipher.getInstance(TRANSFORMATION)
            cipher.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(TAG_BITS, bytes, 0, IV_SIZE))
            String(cipher.doFinal(bytes, IV_SIZE, bytes.size - IV_SIZE), Charsets.UTF_8)
        } catch (error: Exception) {
            // 密钥没了（例如从备份恢复到了新手机）或者密文坏了：当作没登录。
            Log.w("Nkuplay", "读不出 Bangumi 令牌", error)
            null
        }
    }

    override fun save(text: String) {
        try {
            val cipher = Cipher.getInstance(TRANSFORMATION)
            cipher.init(Cipher.ENCRYPT_MODE, key())
            // 存的是“IV + 密文”，IV 由 Keystore 每次随机生成。
            val sealed = cipher.iv + cipher.doFinal(text.toByteArray(Charsets.UTF_8))
            prefs.edit().putString(ENTRY, Base64.encodeToString(sealed, Base64.NO_WRAP)).apply()
        } catch (error: Exception) {
            Log.w("Nkuplay", "存不了 Bangumi 令牌", error)
        }
    }

    override fun clear() {
        prefs.edit().remove(ENTRY).apply()
    }

    /** Keystore 里的密钥，第一次用时生成；密钥本身取不出来。 */
    private fun key(): SecretKey {
        val store = KeyStore.getInstance(KEYSTORE).apply { load(null) }
        (store.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        val generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, KEYSTORE)
        generator.init(
            KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256)
                .build(),
        )
        return generator.generateKey()
    }

    private companion object {
        const val KEYSTORE = "AndroidKeyStore"
        const val ALIAS = "bangumi-token"
        const val PREFS = "vault"
        const val ENTRY = "bangumi"
        const val TRANSFORMATION = "AES/GCM/NoPadding"
        const val IV_SIZE = 12
        const val TAG_BITS = 128
    }
}
