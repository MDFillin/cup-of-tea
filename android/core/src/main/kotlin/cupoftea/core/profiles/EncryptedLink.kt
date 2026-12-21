package cupoftea.core.profiles

import cupoftea.core.Js
import cupoftea.core.str
import java.security.GeneralSecurityException
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/** Расшифрованная ссылка подписки формата crypt1 (обфускация адреса от сканеров и ботов). */
data class DecryptedSubscriptionLink(val url: String, val name: String?)

/**
 * Декодер зашифрованных ссылок подписки вида <схема>://crypt1/<base64url(iv[12] || ciphertext || tag[16])>.
 * Внутри AES-256-GCM (без AAD) и компактный UTF-8 JSON {"url":"https://…","v":1,"n":"Название"}.
 */
object EncryptedSubscriptionLink {
    private const val IV_LENGTH = 12
    private const val TAG_BITS = 128
    private const val TAG_BYTES = 16
    private const val MAX_NAME_LENGTH = 128

    internal val KEY_V1: ByteArray = Base64.getDecoder().decode("9tQOoMioiZ18aC0Jug1BZd/is91F5rs+JcsjPPAMJGI=")

    private val crypt1Regex = Regex("^[a-z][a-z0-9+.-]*://crypt1/([^\\s]+)$", RegexOption.IGNORE_CASE)

    fun isEncrypted(text: String?): Boolean = text != null && crypt1Regex.matches(text.trim())

    fun decrypt(text: String): DecryptedSubscriptionLink {
        val m = crypt1Regex.matchEntire(text.trim())
            ?: throw SubscriptionException("Неверный формат зашифрованной ссылки подписки")

        val payload = m.groupValues[1].trimEnd('/')
        val wire = decodeBase64Url(payload)
        if (payload.isEmpty() || wire == null || wire.size < IV_LENGTH + TAG_BYTES + 1)
            throw SubscriptionException("Не удалось расшифровать ссылку подписки: неверный формат или повреждённые данные")

        val plaintext = try {
            val cipher = Cipher.getInstance("AES/GCM/NoPadding")
            cipher.init(Cipher.DECRYPT_MODE, SecretKeySpec(KEY_V1, "AES"), GCMParameterSpec(TAG_BITS, wire, 0, IV_LENGTH))
            cipher.doFinal(wire, IV_LENGTH, wire.size - IV_LENGTH)
        } catch (e: GeneralSecurityException) {
            throw SubscriptionException("Не удалось расшифровать ссылку подписки: неверный формат или повреждённые данные")
        }

        val obj = Js.parseObj(String(plaintext, Charsets.UTF_8))
            ?: throw SubscriptionException("Не удалось расшифровать ссылку подписки: повреждённые данные")

        val rawUrl = obj.str("url")
        if (rawUrl.isNullOrBlank())
            throw SubscriptionException("В зашифрованной ссылке отсутствует адрес подписки")

        val validatedUrl = SubscriptionClient.validateUrl(rawUrl)
        val name = obj.str("n")?.trim()?.takeIf { it.isNotEmpty() }?.let {
            if (it.length > MAX_NAME_LENGTH) it.substring(0, MAX_NAME_LENGTH) else it
        }
        return DecryptedSubscriptionLink(validatedUrl, name)
    }

    private fun decodeBase64Url(input: String): ByteArray? {
        if (input.any(Char::isWhitespace)) return null
        val normalized = input.replace('-', '+').replace('_', '/')
        val mod = normalized.length % 4
        if (mod == 1) return null
        val padded = if (mod > 0) normalized.padEnd(normalized.length + (4 - mod), '=') else normalized
        return try {
            Base64.getDecoder().decode(padded)
        } catch (e: IllegalArgumentException) {
            null
        }
    }
}
